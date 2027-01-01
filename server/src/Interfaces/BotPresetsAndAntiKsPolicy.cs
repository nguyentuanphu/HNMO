// <copyright file="BotPresetsAndAntiKsPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;

/// <summary>1-click bot population preset identifier (<c>HVR-110-BOTS-PRESETS-AND-ANTIKS</c>).</summary>
public enum BotPopulationPresetId
{
    /// <summary>Gentle early-server population (<c>fresh_launch</c>).</summary>
    FreshLaunch = 0,

    /// <summary>Balanced town &amp; field activity (<c>lively_town_farm</c>).</summary>
    LivelyTownFarm = 1,

    /// <summary>High-level endgame &amp; boss-hunt presence (<c>endgame_pvp_boss</c>).</summary>
    EndgamePvpBoss = 2,
}

/// <summary>Anti-KS / Yield-to-Real-Player configuration and bounds.</summary>
public sealed record BotAntiKsConfig(
    bool Enabled,
    int YieldRadiusTiles,
    int GracePeriodSeconds)
{
    /// <summary>Clamps Anti-KS radius (1..15 tiles) and grace period (1..30 seconds) to safe bounds.</summary>
    /// <returns>Bounded <see cref="BotAntiKsConfig"/>.</returns>
    public BotAntiKsConfig Clamp() => new(
        this.Enabled,
        Math.Clamp(this.YieldRadiusTiles, 1, 15),
        Math.Clamp(this.GracePeriodSeconds, 1, 30));

    /// <summary>Determines whether a bot should yield its hunting spot to an approaching real player.</summary>
    /// <param name="distanceTiles">Distance in tiles between bot and real player.</param>
    /// <param name="playerDwellSeconds">Seconds the real player has been within range.</param>
    /// <returns><see langword="true"/> if the bot should yield.</returns>
    public bool ShouldYieldSpot(int distanceTiles, int playerDwellSeconds)
    {
        var bounded = this.Clamp();
        return bounded.Enabled &&
               distanceTiles >= 0 &&
               distanceTiles <= bounded.YieldRadiusTiles &&
               playerDwellSeconds >= bounded.GracePeriodSeconds;
    }
}

/// <summary>Resolved 1-click bot population preset with day/night curve and capacity check.</summary>
public sealed record BotPopulationPresetProfile(
    BotPopulationPresetId Id,
    string Key,
    string NameEn,
    string NameVi,
    bool Enabled,
    bool ForbidExceedingAdvisorCeiling,
    int BotAccounts,
    int CharsPerAccount,
    double BotCapacityPct,
    double PeakHourMultiplier,
    double OffPeakMultiplier,
    int PeakStartHourUtc,
    int PeakEndHourUtc,
    BotAntiKsConfig AntiKs,
    IReadOnlyList<short> ForbiddenBotMaps);

/// <summary>
/// Deterministic 1-click bot population presets, day/night curve evaluator, and Anti-KS yield policy
/// (<c>HVR-110-BOTS-PRESETS-AND-ANTIKS</c>), validated against <see cref="BotPopulationCapacityAdvisor"/>.
/// </summary>
public static class BotPresetsAndAntiKsPolicy
{
    /// <summary>Returns the canonical 1-click preset profile for <paramref name="presetId"/>.</summary>
    /// <param name="presetId">Preset identifier.</param>
    /// <returns>Deterministic <see cref="BotPopulationPresetProfile"/>.</returns>
    public static BotPopulationPresetProfile GetPreset(BotPopulationPresetId presetId) => presetId switch
    {
        BotPopulationPresetId.FreshLaunch => new BotPopulationPresetProfile(
            BotPopulationPresetId.FreshLaunch,
            "fresh_launch",
            "Fresh Launch",
            "Mới mở server",
            Enabled: false,
            ForbidExceedingAdvisorCeiling: true,
            BotAccounts: 20,
            CharsPerAccount: 2,
            BotCapacityPct: 25.0,
            PeakHourMultiplier: 1.0,
            OffPeakMultiplier: 0.45,
            PeakStartHourUtc: 11,
            PeakEndHourUtc: 16,
            new BotAntiKsConfig(Enabled: true, YieldRadiusTiles: 6, GracePeriodSeconds: 3),
            [BotPopulationCapacityAdvisor.ArenaMapNumber, BotPopulationCapacityAdvisor.CrywolfMapNumber]),

        BotPopulationPresetId.LivelyTownFarm => new BotPopulationPresetProfile(
            BotPopulationPresetId.LivelyTownFarm,
            "lively_town_farm",
            "Lively Town & Farm",
            "Thị trấn & Bãi train sôi động",
            Enabled: false,
            ForbidExceedingAdvisorCeiling: true,
            BotAccounts: 100,
            CharsPerAccount: 2,
            BotCapacityPct: 35.0,
            PeakHourMultiplier: 1.0,
            OffPeakMultiplier: 0.55,
            PeakStartHourUtc: 11,
            PeakEndHourUtc: 17,
            new BotAntiKsConfig(Enabled: true, YieldRadiusTiles: 7, GracePeriodSeconds: 4),
            [BotPopulationCapacityAdvisor.ArenaMapNumber, BotPopulationCapacityAdvisor.CrywolfMapNumber]),

        BotPopulationPresetId.EndgamePvpBoss => new BotPopulationPresetProfile(
            BotPopulationPresetId.EndgamePvpBoss,
            "endgame_pvp_boss",
            "Endgame PvP & Boss",
            "Cuối mùa PvP & Săn Boss",
            Enabled: false,
            ForbidExceedingAdvisorCeiling: true,
            BotAccounts: 250,
            CharsPerAccount: 2,
            BotCapacityPct: 45.0,
            PeakHourMultiplier: 1.0,
            OffPeakMultiplier: 0.65,
            PeakStartHourUtc: 12,
            PeakEndHourUtc: 18,
            new BotAntiKsConfig(Enabled: true, YieldRadiusTiles: 8, GracePeriodSeconds: 2),
            [BotPopulationCapacityAdvisor.ArenaMapNumber, BotPopulationCapacityAdvisor.CrywolfMapNumber]),

        _ => throw new ArgumentOutOfRangeException(nameof(presetId), presetId, "Unknown bot preset."),
    };

    /// <summary>Computes target bot count at <paramref name="hourUtc"/> bounded safely by <see cref="BotPopulationCapacityAdvisor"/>.</summary>
    /// <param name="preset">Selected preset.</param>
    /// <param name="hourUtc">Hour of day in UTC (0..23).</param>
    /// <param name="maxPlayers">Realm max players.</param>
    /// <param name="isHostLinked">Whether the host is linked to Hub.</param>
    /// <param name="hostBotLimit">The most bots of a host which is not linked.</param>
    /// <returns>Bounded target bot count and capacity advisor evaluation.</returns>
    public static (int TargetBotsAtHour, BotCapacityAdvisorResult CapacityCheck) EvaluatePresetForHour(
        BotPopulationPresetProfile preset,
        int hourUtc,
        int maxPlayers,
        bool isHostLinked,
        int hostBotLimit = BotPopulationCapacityAdvisor.UnlinkedHostBotCap)
    {
        ArgumentNullException.ThrowIfNull(preset);

        int normalizedHour = ((hourUtc % 24) + 24) % 24;

        // Peak hours which go over midnight (20 to 2) start later than they end.
        bool isPeak = preset.PeakStartHourUtc <= preset.PeakEndHourUtc
            ? normalizedHour >= preset.PeakStartHourUtc && normalizedHour <= preset.PeakEndHourUtc
            : normalizedHour >= preset.PeakStartHourUtc || normalizedHour <= preset.PeakEndHourUtc;
        double mult = isPeak
            ? Math.Clamp(preset.PeakHourMultiplier, 0.1, 1.0)
            : Math.Clamp(preset.OffPeakMultiplier, 0.1, 1.0);

        var capacity = BotPopulationCapacityAdvisor.Evaluate(new BotCapacityAdvisorInput(
            preset.BotAccounts,
            preset.CharsPerAccount,
            maxPlayers,
            preset.BotCapacityPct,
            isHostLinked ? null : hostBotLimit,
            preset.ForbiddenBotMaps));

        int targetAtHour = (int)Math.Floor(capacity.EffectiveAllowedBots * mult);
        return (Math.Max(0, targetAtHour), capacity);
    }

    /// <summary>Validates that a preset save obeys <c>forbidExceedingAdvisorCeiling: true</c>.</summary>
    /// <param name="preset">Candidate preset profile.</param>
    /// <param name="maxPlayers">Realm max players.</param>
    /// <param name="isHostLinked">Whether the host is linked to Hub.</param>
    /// <returns><see langword="true"/> if valid to save; <see langword="false"/> if ceiling is exceeded.</returns>
    public static bool CanSavePolicy(BotPopulationPresetProfile preset, int maxPlayers, bool isHostLinked)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (!preset.ForbidExceedingAdvisorCeiling)
        {
            return false;
        }

        var capacity = BotPopulationCapacityAdvisor.Evaluate(new BotCapacityAdvisorInput(
            preset.BotAccounts,
            preset.CharsPerAccount,
            maxPlayers,
            preset.BotCapacityPct,
            isHostLinked ? null : BotPopulationCapacityAdvisor.UnlinkedHostBotCap,
            preset.ForbiddenBotMaps));

        return capacity.IsWithinCapacityRule && !capacity.IsUnlinkedCapApplied;
    }
}
