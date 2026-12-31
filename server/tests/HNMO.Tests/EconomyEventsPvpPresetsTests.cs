// <copyright file="EconomyEventsPvpPresetsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="EconomyEventsPvpPresets"/> (<c>HVR-110-ECONOMY-EVENTS-PVP-PRESETS</c>).
/// </summary>
[TestFixture]
public sealed class EconomyEventsPvpPresetsTests
{
    /// <summary>Verifies all 3 Economy, 3 Events/Boss, and 3 PvP/PK presets and mix-and-match bundle.</summary>
    [Test]
    public void Presets_CoverAllNineModesAndMixAndMatchBundle()
    {
        Assert.That(EconomyEventsPvpPresets.GetEconomyPreset(EconomyZenSinkPresetId.AntiInflation).Key, Is.EqualTo("anti_inflation"));
        Assert.That(EconomyEventsPvpPresets.GetEconomyPreset(EconomyZenSinkPresetId.Balanced).Key, Is.EqualTo("balanced"));
        Assert.That(EconomyEventsPvpPresets.GetEconomyPreset(EconomyZenSinkPresetId.Relaxed).Key, Is.EqualTo("relaxed"));

        Assert.That(EconomyEventsPvpPresets.GetEventsPreset(EventsBossSchedulePresetId.WeekendBurst1To2h).Key, Is.EqualTo("weekend_burst_1_2h"));
        Assert.That(EconomyEventsPvpPresets.GetEventsPreset(EventsBossSchedulePresetId.StandardDaily3To4h).Key, Is.EqualTo("standard_daily_3_4h"));
        Assert.That(EconomyEventsPvpPresets.GetEventsPreset(EventsBossSchedulePresetId.RareBoss6To12h).Key, Is.EqualTo("rare_boss_6_12h"));

        Assert.That(EconomyEventsPvpPresets.GetPvpPreset(PvpPkRulesPresetId.PveFriendly).Key, Is.EqualTo("pve_friendly"));
        Assert.That(EconomyEventsPvpPresets.GetPvpPreset(PvpPkRulesPresetId.Balanced).Key, Is.EqualTo("balanced"));
        Assert.That(EconomyEventsPvpPresets.GetPvpPreset(PvpPkRulesPresetId.FreePkArena).Key, Is.EqualTo("free_pk_arena"));

        var mix = EconomyEventsPvpPresets.BuildBundle(
            EconomyZenSinkPresetId.AntiInflation,
            EventsBossSchedulePresetId.WeekendBurst1To2h,
            PvpPkRulesPresetId.FreePkArena);

        Assert.That(mix.Economy.MarketTaxPercent, Is.EqualTo(10));
        Assert.That(mix.EventsAndBoss.BossRespawnMaxMinutes, Is.EqualTo(120));
        Assert.That(mix.PvpAndPk.PkPenaltyEnabled, Is.False);
    }
}
