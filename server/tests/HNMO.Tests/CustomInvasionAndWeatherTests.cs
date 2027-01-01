// <copyright file="CustomInvasionAndWeatherTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.CustomModules;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;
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

    /// <summary>
    /// End-to-end plug-in test on a real GameMap/GameContext across all four seasons:
    /// spawns real Monster with HP/damage multipliers, skips duplicate living waves, persists cooldown across restart,
    /// and despawns after lifetime.
    /// </summary>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task PlugIn_RealMap_SpawnMultipliers_RestartSafe_AndDespawnAsync(string realmKey)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var gameContext = (GameContext)player.GameContext;
        gameContext.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var map = player.CurrentMap!;
        var mapNumber = map.Definition.Number;

        var monsterDef = new MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 275,
            Designation = "Custom Golden Boss",
            ObjectKind = NpcObjectKind.Monster,
        };
        monsterDef.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000f });
        monsterDef.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MinimumPhysBaseDmg, Value = 50f });
        monsterDef.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumPhysBaseDmg, Value = 80f });
        gameContext.Configuration.Monsters.Add(monsterDef);

        var store = CreateStoreWithPack(realmKey, new SignedCustomPackPayload
        {
            RealmKey = realmKey,
            Switches = new Dictionary<string, bool> { ["invasions"] = true, ["weather"] = true },
            InvasionsConfig =
            [
                new SignedInvasionDefinition
                {
                    MonsterId = 275,
                    MapId = mapNumber,
                    X = player.Position.X,
                    Y = player.Position.Y,
                    SpawnCount = 1,
                    Scale = 1.5,
                    HpMultiplier = 3.0,
                    DamageMultiplier = 2.0,
                    AnnounceNotice = new LocalizedLabel { En = "Boss!", Vi = "Boss!" },
                },
            ],
            WeatherConfig =
            [
                new SignedWeatherEntry { MapId = mapNumber, WeatherMode = "snow", Intensity = 0.8 },
            ],
        });

        var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-row111-test-{realmKey}-{Guid.NewGuid():N}.json");
        try
        {
            var t0 = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
            var plugIn = new CustomInvasionAndWeatherPlugIn(store, stateFile, () => t0, () => realmKey, TimeSpan.FromMinutes(10));

            var spawned = await plugIn.RunTickAsync(gameContext, realmKey, t0).ConfigureAwait(false);
            Assert.That(spawned, Is.EqualTo(1));
            Assert.That(plugIn.GetLivingBossCount(gameContext), Is.EqualTo(1));

            var boss = map.GetAttackablesInRange(player.Position, 30).OfType<Monster>().FirstOrDefault(m => m.Definition.Number == 275);
            Assert.That(boss, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(boss!.Attributes[Stats.MaximumHealth], Is.EqualTo(3000f).Within(1f));
                Assert.That(boss.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(100f).Within(1f));
                Assert.That(boss.Attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(160f).Within(1f));
            });

            // Second tick while boss is still alive -> no second wave.
            Assert.That(await plugIn.RunTickAsync(gameContext, realmKey, t0.AddMinutes(2)).ConfigureAwait(false), Is.EqualTo(0));

            // Restart simulation: new plug-in instance reads persisted last-spawn timestamp -> no immediate respawn.
            var restarted = new CustomInvasionAndWeatherPlugIn(store, stateFile, () => t0.AddMinutes(5), () => realmKey, TimeSpan.FromMinutes(10));
            Assert.That(await restarted.RunTickAsync(gameContext, realmKey, t0.AddMinutes(5)).ConfigureAwait(false), Is.EqualTo(0));

            // After boss lifetime -> expired boss is removed from the map.
            await plugIn.RunTickAsync(gameContext, realmKey, t0.AddMinutes(11)).ConfigureAwait(false);
            Assert.That(plugIn.GetLivingBossCount(gameContext), Is.EqualTo(0));
            Assert.That(map.GetAttackablesInRange(player.Position, 30).OfType<Monster>().Any(m => ReferenceEquals(m, boss)), Is.False);
        }
        finally
        {
            if (File.Exists(stateFile))
            {
                File.Delete(stateFile);
            }
        }
    }

    /// <summary>Built-in reward grants Zen strictly once for the exact spawned boss object, never for a normal monster of the same type.</summary>
    [Test]
    public async Task PlugIn_RewardOnlyOnExactSpawnedBossObject_OnceAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var gameContext = (GameContext)player.GameContext;
        gameContext.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var map = player.CurrentMap!;
        var mapNumber = map.Definition.Number;

        var monsterDef = new MonsterDefinition { Id = Guid.NewGuid(), Number = 275, Designation = "Golden Kundun", ObjectKind = NpcObjectKind.Monster };
        monsterDef.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 500f });
        gameContext.Configuration.Monsters.Add(monsterDef);

        var store = CreateStoreWithPack("s6", new SignedCustomPackPayload
        {
            RealmKey = "s6",
            Switches = new Dictionary<string, bool> { ["invasions"] = true },
            InvasionsConfig =
            [
                new SignedInvasionDefinition
                {
                    MonsterId = 275,
                    MapId = mapNumber,
                    X = player.Position.X,
                    Y = player.Position.Y,
                    SpawnCount = 1,
                    HpMultiplier = 2.0,
                },
            ],
        });

        var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-row111-reward-{Guid.NewGuid():N}.json");
        try
        {
            var t0 = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
            // No OnBossReward test hook — exercises the built-in real reward path as the server creates it.
            var plugIn = new CustomInvasionAndWeatherPlugIn(store, stateFile, () => t0, () => "s6", TimeSpan.FromMinutes(10));
            var moneyBefore = player.Money;

            Assert.That(await plugIn.RunTickAsync(gameContext, "s6", t0).ConfigureAwait(false), Is.EqualTo(1));
            var spawnedBoss = map.GetAttackablesInRange(player.Position, 30).OfType<Monster>().Single(m => m.Definition.Number == 275);

            // A normal monster with the exact same monsterId on the exact same map must NOT trigger the reward.
            var normalArea = new MonsterSpawnArea { GameMap = map.Definition, MonsterDefinition = monsterDef, Quantity = 1, X1 = player.Position.X, X2 = player.Position.X, Y1 = player.Position.Y, Y2 = player.Position.Y };
            var normalMonster = new Monster(normalArea, monsterDef, map, gameContext.DropGenerator, new BasicMonsterIntelligence(), gameContext.PlugInManager, gameContext.PathFinderPool);
            normalMonster.Initialize();
            await plugIn.AttackableGotKilledAsync(normalMonster, player).ConfigureAwait(false);
            Assert.That(player.Money, Is.EqualTo(moneyBefore));

            // Calling kill twice for the spawned boss grants the built-in Zen reward strictly once.
            await plugIn.AttackableGotKilledAsync(spawnedBoss, player).ConfigureAwait(false);
            await plugIn.AttackableGotKilledAsync(spawnedBoss, player).ConfigureAwait(false);
            Assert.That(player.Money, Is.EqualTo(moneyBefore + 200_000));
        }
        finally
        {
            if (File.Exists(stateFile))
            {
                File.Delete(stateFile);
            }
        }
    }

    /// <summary>Two separate game servers sharing one plug-in instance each spawn their own independent wave.</summary>
    [Test]
    public async Task PlugIn_TwoGameServersInOneProcess_EachSpawnsOwnWaveAsync()
    {
        var player1 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var player2 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var ctx1 = (GameContext)player1.GameContext;
        var ctx2 = (GameContext)player2.GameContext;
        var mapNumber = player1.CurrentMap!.Definition.Number;

        var monsterDef = new MonsterDefinition { Id = Guid.NewGuid(), Number = 275, Designation = "Golden Kundun", ObjectKind = NpcObjectKind.Monster };
        monsterDef.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 500f });
        ctx1.Configuration.Monsters.Add(monsterDef);
        ctx2.Configuration.Monsters.Add(monsterDef);

        var store = CreateStoreWithPack("s6", new SignedCustomPackPayload
        {
            RealmKey = "s6",
            Switches = new Dictionary<string, bool> { ["invasions"] = true },
            InvasionsConfig =
            [
                new SignedInvasionDefinition
                {
                    MonsterId = 275,
                    MapId = mapNumber,
                    X = player1.Position.X,
                    Y = player1.Position.Y,
                    SpawnCount = 1,
                },
            ],
        });

        var t0 = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var saveDir = Path.Combine(AppContext.BaseDirectory, "save");
        var ctx1File = Path.Combine(saveDir, $"custom-invasion-state-s6-ctx-{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ctx1)}.json");
        var ctx2File = Path.Combine(saveDir, $"custom-invasion-state-s6-ctx-{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ctx2)}.json");
        try
        {
            if (File.Exists(ctx1File))
            {
                File.Delete(ctx1File);
            }

            if (File.Exists(ctx2File))
            {
                File.Delete(ctx2File);
            }

            var sharedPlugIn = new CustomInvasionAndWeatherPlugIn(store, null, () => t0, () => "s6", TimeSpan.FromMinutes(10));

            Assert.That(await sharedPlugIn.RunTickAsync(ctx1, "s6", t0).ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(await sharedPlugIn.RunTickAsync(ctx2, "s6", t0).ConfigureAwait(false), Is.EqualTo(1));
            Assert.Multiple(() =>
            {
                Assert.That(sharedPlugIn.GetLivingBossCount(ctx1), Is.EqualTo(1));
                Assert.That(sharedPlugIn.GetLivingBossCount(ctx2), Is.EqualTo(1));
            });
        }
        finally
        {
            if (File.Exists(ctx1File))
            {
                File.Delete(ctx1File);
            }

            if (File.Exists(ctx2File))
            {
                File.Delete(ctx2File);
            }
        }
    }

    /// <summary>Real PlugInManager registers CustomInvasionAndWeatherPlugIn with zero constructor ambiguity.</summary>
    [Test]
    public void PlugInManager_RegistersCustomInvasionAndWeatherPlugInCleanly()
    {
        var manager = new HNMO.PlugIns.PlugInManager(
            null,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
            null,
            null);
        Assert.DoesNotThrow(() => manager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn, CustomInvasionAndWeatherPlugIn>());
        Assert.That(manager.KnownPlugInTypes, Does.Contain(typeof(CustomInvasionAndWeatherPlugIn)));
        var publicCtors = typeof(CustomInvasionAndWeatherPlugIn).GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        Assert.Multiple(() =>
        {
            Assert.That(publicCtors, Has.Length.EqualTo(1));
            Assert.That(publicCtors[0].GetParameters(), Is.Empty);
        });
    }
}
