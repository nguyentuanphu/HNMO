// <copyright file="CustomInvasionAndWeatherTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using HNMO.GameLogic.CustomModules;
using NUnit.Framework;

/// <summary>
/// Verifies row 111 custom boss invasion runtime and festival weather scheduler
/// reading exclusively through <see cref="CustomModulesPackStore"/>.
/// </summary>
[TestFixture]
public sealed class CustomInvasionAndWeatherTests
{
    private static CustomModulesPackStore CreateStoreWithPack(string realmKey, SignedCustomPackPayload payload)
    {
        var store = new CustomModulesPackStore();
        var field = typeof(CustomModulesPackStore).GetField("_packsByRealm", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var dict = (Dictionary<string, SignedCustomPackPayload>)field.GetValue(store)!;
        dict[realmKey] = payload;
        return store;
    }

    /// <summary>Both runtimes fail closed when no pack is active or switches are OFF.</summary>
    [Test]
    public void InvasionsAndWeather_DefaultOff_FailClosed()
    {
        var store = new CustomModulesPackStore();
        var invasions = new CustomInvasionRuntime(store);
        var weather = new FestivalWeatherRuntime(store);
        var now = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

        Assert.That(invasions.EvaluateDueInvasions("s6", now), Is.Empty);
        Assert.That(invasions.TryHandleBossDefeated("s6", 275, 0).Granted, Is.False);

        var msg = weather.ResolveActiveWeather("s6", 0, now);
        Assert.Multiple(() =>
        {
            Assert.That(msg.Enabled, Is.False);
            Assert.That(msg.Mode, Is.EqualTo("clear"));
        });
    }

    /// <summary>Boss invasion respects timetable cooldown, builds EN/VI announcements, clamps counts, and triggers drop reward.</summary>
    [Test]
    public void CustomInvasion_TimetableRespawnAnnouncementAndDropWork()
    {
        var payload = new SignedCustomPackPayload
        {
            RealmKey = "s6",
            Switches = new Dictionary<string, bool> { ["invasions"] = true },
            InvasionsConfig =
            [
                new SignedInvasionDefinition
                {
                    MonsterId = 275,
                    MapId = 0,
                    X = 130,
                    Y = 128,
                    Radius = 10,
                    SpawnCount = 50, // clamped to 30
                    Scale = 1.5,
                    HpMultiplier = 3.0,
                    DamageMultiplier = 1.5,
                    AnnounceNotice = new LocalizedLabel
                    {
                        En = "Golden Kundun arrived in Lorencia!",
                        Vi = "Kundun Vàng đã xuất hiện tại Lorencia!",
                    },
                },
            ],
        };

        var store = CreateStoreWithPack("s6", payload);
        var runtime = new CustomInvasionRuntime(store);
        var t0 = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

        // First tick spawns once with clamped count and EN/VI announcement.
        var wave1 = runtime.EvaluateDueInvasions("s6", t0, TimeSpan.FromMinutes(30));
        Assert.That(wave1, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(wave1[0].SpawnCount, Is.EqualTo(CustomInvasionRuntime.MaxSpawnCountPerWave));
            Assert.That(wave1[0].AnnouncementEn, Does.Contain("Golden Kundun"));
            Assert.That(wave1[0].AnnouncementVi, Does.Contain("Kundun Vàng"));
        });

        // Within cooldown: nothing respawns.
        Assert.That(runtime.EvaluateDueInvasions("s6", t0.AddMinutes(10), TimeSpan.FromMinutes(30)), Is.Empty);

        // After cooldown: respawns again.
        var wave2 = runtime.EvaluateDueInvasions("s6", t0.AddMinutes(31), TimeSpan.FromMinutes(30));
        Assert.That(wave2, Has.Count.EqualTo(1));

        // Drop reward fires only for matching active boss+map.
        var dropped = false;
        var okDrop = runtime.TryHandleBossDefeated("s6", 275, 0, _ => dropped = true);
        Assert.That(okDrop.Granted, Is.True);
        Assert.That(dropped, Is.True);
        Assert.That(runtime.TryHandleBossDefeated("s6", 999, 0).Granted, Is.False);
    }

    /// <summary>Festival weather maps modes to web client keys, clamps intensity, and obeys active windows.</summary>
    [Test]
    public void FestivalWeather_MapsClientModesClampsIntensityAndObeysWindow()
    {
        var payload = new SignedCustomPackPayload
        {
            RealmKey = "s9",
            Switches = new Dictionary<string, bool> { ["weather"] = true },
            WeatherConfig =
            [
                new SignedWeatherEntry { MapId = 0, WeatherMode = "festival_lanterns", Intensity = 2.5 },
                new SignedWeatherEntry { MapId = 2, WeatherMode = "snow", Intensity = 0.6 },
                new SignedWeatherEntry { MapId = 3, WeatherMode = "none", Intensity = 0.5 },
            ],
        };

        var store = CreateStoreWithPack("s9", payload);
        var weather = new FestivalWeatherRuntime(store);
        var t0 = new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero);
        weather.SetActiveWindow("s9", 0, new FestivalWeatherRuntime.WeatherWindow(t0, t0.AddHours(2)));

        // Before window -> clear.
        Assert.That(weather.ResolveActiveWeather("s9", 0, t0.AddMinutes(-1)).Enabled, Is.False);

        // Inside window -> festival-lanterns with clamped intensity 1.0.
        var active = weather.ResolveActiveWeather("s9", 0, t0.AddMinutes(30));
        Assert.Multiple(() =>
        {
            Assert.That(active.Enabled, Is.True);
            Assert.That(active.Mode, Is.EqualTo("festival-lanterns"));
            Assert.That(active.Intensity, Is.EqualTo(1.0).Within(0.001));
            Assert.That(active.LabelEn, Is.EqualTo("Festival Lanterns"));
            Assert.That(active.LabelVi, Is.EqualTo("Đèn lồng lễ hội"));
        });

        // After window -> clear.
        Assert.That(weather.ResolveActiveWeather("s9", 0, t0.AddHours(3)).Enabled, Is.False);

        // Map 2 snow always active (no window set); Map 3 none -> clear.
        Assert.That(weather.ResolveActiveWeather("s9", 2, t0).Mode, Is.EqualTo("snow"));
        Assert.That(weather.ResolveActiveWeather("s9", 3, t0).Enabled, Is.False);
    }

    /// <summary>Both runtimes work identically across all four realms (s6, s9, arena, classic) with switch ON and OFF.</summary>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void InvasionsAndWeather_AllFourRealms_SwitchOnAndOff(string realmKey)
    {
        var now = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

        // Switch OFF -> fail-closed
        var offStore = CreateStoreWithPack(realmKey, new SignedCustomPackPayload
        {
            RealmKey = realmKey,
            Switches = new Dictionary<string, bool> { ["invasions"] = false, ["weather"] = false },
            InvasionsConfig = [new SignedInvasionDefinition { MonsterId = 275, MapId = 0, SpawnCount = 2 }],
            WeatherConfig = [new SignedWeatherEntry { MapId = 0, WeatherMode = "snow", Intensity = 0.7 }],
        });
        Assert.That(new CustomInvasionRuntime(offStore).EvaluateDueInvasions(realmKey, now), Is.Empty);
        Assert.That(new FestivalWeatherRuntime(offStore).ResolveActiveWeather(realmKey, 0, now).Enabled, Is.False);

        // Switch ON -> active
        var onStore = CreateStoreWithPack(realmKey, new SignedCustomPackPayload
        {
            RealmKey = realmKey,
            Switches = new Dictionary<string, bool> { ["invasions"] = true, ["weather"] = true },
            InvasionsConfig = [new SignedInvasionDefinition { MonsterId = 275, MapId = 0, SpawnCount = 2 }],
            WeatherConfig = [new SignedWeatherEntry { MapId = 0, WeatherMode = "snow", Intensity = 0.7 }],
        });
        Assert.That(new CustomInvasionRuntime(onStore).EvaluateDueInvasions(realmKey, now), Has.Count.EqualTo(1));
        var activeWeather = new FestivalWeatherRuntime(onStore).ResolveActiveWeather(realmKey, 0, now);
        Assert.Multiple(() =>
        {
            Assert.That(activeWeather.Enabled, Is.True);
            Assert.That(activeWeather.Mode, Is.EqualTo("snow"));
        });
    }
}
