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
/// and Obfuscar JSON compatibility.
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
