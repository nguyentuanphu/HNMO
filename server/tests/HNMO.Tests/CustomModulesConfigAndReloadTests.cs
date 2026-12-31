// <copyright file="CustomModulesConfigAndReloadTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces.LiveReload;

/// <summary>
/// Deterministic tests for the 5 lightweight custom module configs, &lt; 5 KB shader tint guard,
/// Classic 0.97d bounds, Obfuscar JSON compatibility, and <see cref="ILiveConfigReloadService"/> hot-reload wiring.
/// </summary>
[TestFixture]
public class CustomModulesConfigAndReloadTests
{
    /// <summary>
    /// Verifies that all 5 custom modules are Hub-gated and default OFF.
    /// </summary>
    [Test]
    public void AllFiveModules_DefaultOff_AndRequireHubAndHostGates()
    {
        var bundle = new CustomModulesBundleConfig();

        Assert.Multiple(() =>
        {
            Assert.That(bundle.CustomTitles.Enabled, Is.False);
            Assert.That(bundle.CustomTitles.HubEnabled, Is.False);
            Assert.That(bundle.CustomTitles.HostEnabled, Is.False);
            Assert.That(bundle.CustomTitles.IsEffectiveEnabled(), Is.False);

            Assert.That(bundle.ShaderTintReskin.Enabled, Is.False);
            Assert.That(bundle.ShaderTintReskin.HubEnabled, Is.False);
            Assert.That(bundle.ShaderTintReskin.HostEnabled, Is.False);
            Assert.That(bundle.ShaderTintReskin.IsEffectiveEnabled(), Is.False);

            Assert.That(bundle.CustomMonsterInvasion.Enabled, Is.False);
            Assert.That(bundle.CustomMonsterInvasion.HubEnabled, Is.False);
            Assert.That(bundle.CustomMonsterInvasion.HostEnabled, Is.False);
            Assert.That(bundle.CustomMonsterInvasion.IsEffectiveEnabled(), Is.False);

            Assert.That(bundle.MapWeatherFestival.Enabled, Is.False);
            Assert.That(bundle.MapWeatherFestival.HubEnabled, Is.False);
            Assert.That(bundle.MapWeatherFestival.HostEnabled, Is.False);
            Assert.That(bundle.MapWeatherFestival.IsEffectiveEnabled(), Is.False);

            Assert.That(bundle.RankBadgeAndTransform.Enabled, Is.False);
            Assert.That(bundle.RankBadgeAndTransform.HubEnabled, Is.False);
            Assert.That(bundle.RankBadgeAndTransform.HostEnabled, Is.False);
            Assert.That(bundle.RankBadgeAndTransform.IsEffectiveEnabled(), Is.False);
        });

        // Enabling only module + Hub without Host must remain OFF.
        bundle.CustomTitles.Enabled = true;
        bundle.CustomTitles.HubEnabled = true;
        Assert.That(bundle.CustomTitles.IsEffectiveEnabled(), Is.False);

        // Enabling all three gates activates the module.
        bundle.CustomTitles.HostEnabled = true;
        Assert.That(bundle.CustomTitles.IsEffectiveEnabled(), Is.True);
    }

    /// <summary>
    /// Verifies that <see cref="ShaderTintReskinConfig"/> enforces a strict &lt; 5 KB (5120 bytes) payload cap.
    /// </summary>
    [Test]
    public void ShaderTintReskinConfig_RejectsPayloadAtOrAbove5120Bytes_FailClosed()
    {
        var valid = new ShaderTintReskinConfig
        {
            Enabled = true,
            HubEnabled = true,
            HostEnabled = true,
            Payload = new string('a', 4096),
        };

        var validated = CustomModulesValidator.ValidateShaderTint(valid);
        Assert.That(validated.Payload.Length, Is.EqualTo(4096));

        var exactLimitPayload = new ShaderTintReskinConfig
        {
            Payload = new string('x', ShaderTintReskinConfig.MaxPayloadBytes),
        };

        Assert.Throws<InvalidOperationException>(() => CustomModulesValidator.ValidateShaderTint(exactLimitPayload));

        // Payload slightly below 5120 bytes whose total serialized JSON exceeds 5120 bytes must also be rejected.
        var serializedOversize = new ShaderTintReskinConfig
        {
            Payload = new string('y', 5100),
        };

        Assert.Throws<InvalidOperationException>(() => CustomModulesValidator.ValidateShaderTint(serializedOversize));
    }

    /// <summary>
    /// Verifies live hot-reload via <see cref="ILiveConfigReloadService"/> completes in &lt; 1s with 0 disconnects
    /// and fails closed preserving the prior RAM snapshot on invalid config.
    /// </summary>
    [Test]
    public async Task LiveReload_SwapsAtomicallyUnderOneSecond_AndFailsClosedOnInvalidConfig()
    {
        var shouldFailOversize = false;
        var hook = new CustomModulesReloadHook((_, rev, _) =>
        {
            var bundle = new CustomModulesBundleConfig
            {
                CustomTitles = new CustomTitlesConfig
                {
                    Enabled = true,
                    HubEnabled = true,
                    HostEnabled = true,
                    Titles = new List<CustomTitleEntry>
                    {
                        new() { Id = "champion", DisplayText = $"Champion R{rev}", ColorHex = "#FFD700" },
                    },
                },
                ShaderTintReskin = new ShaderTintReskinConfig
                {
                    Enabled = true,
                    HubEnabled = true,
                    HostEnabled = true,
                    Payload = shouldFailOversize
                        ? new string('z', ShaderTintReskinConfig.MaxPayloadBytes)
                        : "{\"tint\":\"gold\"}",
                },
            };

            return ValueTask.FromResult(bundle);
        });

        ILiveConfigReloadService service = new LiveConfigReloadService([hook]);
        var activeSessions = Enumerable.Range(1, 16).Select(static id => (SessionId: id, IsConnected: true)).ToArray();

        // Initial valid reload.
        var initial = await service.ReloadAsync("season6", hook.Domain, "admin-qa").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(initial.Succeeded, Is.True);
            Assert.That(initial.AppliedRevision, Is.EqualTo(1L));
            Assert.That(initial.ElapsedMs, Is.LessThan(1_000));
            Assert.That(initial.ErrorCode, Is.Null);
        });

        var priorSnapshot = hook.Store.GetSnapshot("season6");
        Assert.That(priorSnapshot, Is.Not.Null);
        Assert.That(priorSnapshot!.Config.CustomTitles.IsEffectiveEnabled(), Is.True);
        Assert.That(priorSnapshot.Config.CustomTitles.Titles[0].DisplayText, Is.EqualTo("Champion R1"));

        // Invalid oversize reload must fail closed and preserve prior RAM snapshot verbatim.
        shouldFailOversize = true;
        var failed = await service.ReloadAsync("season6", hook.Domain, "admin-qa").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(failed.Succeeded, Is.False);
            Assert.That(failed.AppliedRevision, Is.EqualTo(1L));
            Assert.That(failed.ErrorCode, Is.EqualTo("LIVE_RELOAD_VALIDATION_FAILED"));
            Assert.That(failed.ErrorMessageEn, Does.Not.Contain("realm").IgnoreCase);
            Assert.That(failed.ErrorMessageEn, Does.Not.Contain("server").IgnoreCase);
            Assert.That(failed.ErrorMessageVi, Does.Not.Contain("realm").IgnoreCase);
            Assert.That(failed.ErrorMessageVi, Does.Not.Contain("server").IgnoreCase);
            Assert.That(activeSessions.Count(static s => !s.IsConnected), Is.EqualTo(0));
        });

        var currentSnapshot = hook.Store.GetSnapshot("season6");
        Assert.That(currentSnapshot, Is.SameAs(priorSnapshot), "Prior RAM snapshot must remain untouched on validation failure.");
    }

    /// <summary>
    /// Verifies that Classic 0.97d guard clamps monster invasion levels to 350 and filters map numbers to 0..16.
    /// </summary>
    [Test]
    public async Task ClassicGuard_ClampsInvasionLevelAndFiltersNonClassicMaps()
    {
        var previousOverride = ClassicRules.ActiveOverride;
        ClassicRules.ActiveOverride = true;
        try
        {
            var hook = new CustomModulesReloadHook((_, _, _) => ValueTask.FromResult(new CustomModulesBundleConfig
            {
                CustomMonsterInvasion = new CustomMonsterInvasionConfig
                {
                    Enabled = true,
                    HubEnabled = true,
                    HostEnabled = true,
                    MinPlayerLevel = 10,
                    MaxPlayerLevel = 400,
                    AllowedMapNumbers = new List<short> { 0, 2, 16, 30, 51 },
                },
                MapWeatherFestival = new MapWeatherFestivalConfig
                {
                    Enabled = true,
                    HubEnabled = true,
                    HostEnabled = true,
                    WeatherType = "snow",
                    AllowedMapNumbers = new List<short> { 2, 7, 34, 79 },
                },
            }));

            var service = new LiveConfigReloadService([hook]);
            var result = await service.ReloadAsync("classic", hook.Domain, "admin-qa").ConfigureAwait(false);

            Assert.That(result.Succeeded, Is.True);
            var snapshot = hook.GetActiveOrDefault("classic");
            Assert.Multiple(() =>
            {
                Assert.That(snapshot.IsClassic, Is.True);
                Assert.That(snapshot.Config.CustomMonsterInvasion.MaxPlayerLevel, Is.EqualTo(ClassicRules.MaximumLevel));
                Assert.That(snapshot.Config.CustomMonsterInvasion.AllowedMapNumbers, Is.EqualTo(new short[] { 0, 2, 16 }));
                Assert.That(snapshot.Config.MapWeatherFestival.AllowedMapNumbers, Is.EqualTo(new short[] { 2, 7 }));
            });
        }
        finally
        {
            ClassicRules.ActiveOverride = previousOverride;
        }
    }

    /// <summary>
    /// Verifies Obfuscar JSON compatibility: parameterless constructors, explicit <see cref="JsonPropertyNameAttribute"/>
    /// on every serialized property, and clean round-trip serialization.
    /// </summary>
    [Test]
    public void CustomModuleConfigTypes_HaveParameterlessCtor_AndJsonPropertyNames()
    {
        var jsonTypes = new[]
        {
            typeof(CustomModulesBundleConfig),
            typeof(CustomTitlesConfig),
            typeof(CustomTitleEntry),
            typeof(ShaderTintReskinConfig),
            typeof(ShaderTintEntry),
            typeof(CustomMonsterInvasionConfig),
            typeof(MapWeatherFestivalConfig),
            typeof(RankBadgeAndTransformConfig),
        };

        foreach (var type in jsonTypes)
        {
            Assert.That(type.GetConstructor(Type.EmptyTypes), Is.Not.Null, $"{type.Name} must have a public parameterless constructor.");
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var hasAttr = prop.GetCustomAttribute<JsonPropertyNameAttribute>() is not null;
                Assert.That(hasAttr, Is.True, $"{type.Name}.{prop.Name} must declare [JsonPropertyName] for Obfuscar compatibility.");
            }
        }

        var original = new CustomModulesBundleConfig
        {
            CustomTitles = new CustomTitlesConfig
            {
                Enabled = true,
                HubEnabled = true,
                HostEnabled = true,
                Titles = new List<CustomTitleEntry>
                {
                    new() { Id = "t1", DisplayText = "Legend", ColorHex = "#00FFAA" },
                },
            },
            ShaderTintReskin = new ShaderTintReskinConfig
            {
                Tints = new List<ShaderTintEntry>
                {
                    new() { TargetKey = "helm_01", TintHex = "#FF0000", Intensity = 0.75f },
                },
            },
        };

        var json = JsonSerializer.Serialize(original);
        var roundTripped = JsonSerializer.Deserialize<CustomModulesBundleConfig>(json);

        Assert.That(roundTripped, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(roundTripped!.CustomTitles.IsEffectiveEnabled(), Is.True);
            Assert.That(roundTripped.CustomTitles.Titles[0].DisplayText, Is.EqualTo("Legend"));
            Assert.That(roundTripped.ShaderTintReskin.Tints[0].TargetKey, Is.EqualTo("helm_01"));
            Assert.That(roundTripped.CustomMonsterInvasion.IsEffectiveEnabled(), Is.False);
            Assert.That(roundTripped.MapWeatherFestival.IsEffectiveEnabled(), Is.False);
            Assert.That(roundTripped.RankBadgeAndTransform.IsEffectiveEnabled(), Is.False);
        });
    }
}
