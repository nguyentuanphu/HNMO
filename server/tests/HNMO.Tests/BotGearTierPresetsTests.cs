// <copyright file="BotGearTierPresetsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="BotGearTierPresets"/> (<c>HVR-110-BOT-GEAR-TIER-PRESETS</c>).
/// </summary>
[TestFixture]
public sealed class BotGearTierPresetsTests
{
    /// <summary>Verifies preset mappings, default natural preservation, and maxBotItemLevel (0..15) ceiling clamping.</summary>
    [Test]
    public void Evaluate_CoversPresetsDefaultNaturalAndMaxBotItemLevelClamping()
    {
        // 1. Default natural preserved
        var def = BotGearTierPresets.GetPreset();
        Assert.That(def.Id, Is.EqualTo(BotGearTierPresetId.Natural));
        Assert.That(def.Key, Is.EqualTo("natural"));
        Assert.That(def.OrganicLootOnly, Is.True);

        // 2. starter_0_to_6: +6 cap, no wings 2-3
        var starter = BotGearTierPresets.Evaluate(BotGearTierPresetId.Starter0To6, maxBotItemLevel: 15);
        Assert.That(starter.Preset.Key, Is.EqualTo("starter_0_to_6"));
        Assert.That(starter.EffectiveMaxItemLevel, Is.EqualTo(6));
        Assert.That(starter.EffectiveMaxWingTier, Is.EqualTo(1));
        Assert.That(starter.EffectiveExcellentAllowed, Is.False);

        // 3. mid_9_to_11: +11 cap, wings 1-2
        var mid = BotGearTierPresets.Evaluate(BotGearTierPresetId.Mid9To11, maxBotItemLevel: 15);
        Assert.That(mid.Preset.Key, Is.EqualTo("mid_9_to_11"));
        Assert.That(mid.EffectiveMaxItemLevel, Is.EqualTo(11));
        Assert.That(mid.EffectiveMaxWingTier, Is.EqualTo(2));

        // 4. endgame_13_to_15 + host slider clamping (0..15)
        var endgame = BotGearTierPresets.Evaluate(BotGearTierPresetId.Endgame13To15, maxBotItemLevel: 99);
        Assert.That(endgame.ClampedMaxBotItemLevel, Is.EqualTo(15));
        Assert.That(endgame.EffectiveMaxItemLevel, Is.EqualTo(15));
        Assert.That(endgame.EffectiveMaxWingTier, Is.EqualTo(3));
        Assert.That(endgame.EffectiveExcellentAllowed, Is.True);

        var cappedByHost = BotGearTierPresets.Evaluate(BotGearTierPresetId.Endgame13To15, maxBotItemLevel: 9);
        Assert.That(cappedByHost.EffectiveMaxItemLevel, Is.EqualTo(9));

        var negativeClamped = BotGearTierPresets.Evaluate(BotGearTierPresetId.Natural, maxBotItemLevel: -5);
        Assert.That(negativeClamped.ClampedMaxBotItemLevel, Is.EqualTo(0));
        Assert.That(negativeClamped.EffectiveMaxItemLevel, Is.EqualTo(0));
    }
}
