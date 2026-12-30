// <copyright file="EconomyEventsPvpPresets.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;

/// <summary>Economy / Zen Sink preset identifier (<c>HVR-110-ECONOMY-EVENTS-PVP-PRESETS</c>).</summary>
public enum EconomyZenSinkPresetId
{
    /// <summary>Tight Zen sink to curb inflation (<c>anti_inflation</c>).</summary>
    AntiInflation = 0,

    /// <summary>Balanced Zen drop and sink (<c>balanced</c>).</summary>
    Balanced = 1,

    /// <summary>Generous Zen economy (<c>relaxed</c>).</summary>
    Relaxed = 2,
}

/// <summary>Events &amp; Boss schedule preset identifier.</summary>
public enum EventsBossSchedulePresetId
{
    /// <summary>High-frequency 1-2h weekend burst events (<c>weekend_burst_1_2h</c>).</summary>
    WeekendBurst1To2h = 0,

    /// <summary>Standard 3-4h daily rotation (<c>standard_daily_3_4h</c>).</summary>
    StandardDaily3To4h = 1,

    /// <summary>Rare 6-12h world boss cadence (<c>rare_boss_6_12h</c>).</summary>
    RareBoss6To12h = 2,
}

/// <summary>PvP / PK rules preset identifier.</summary>
public enum PvpPkRulesPresetId
{
    /// <summary>PvE-friendly safe leveling (<c>pve_friendly</c>).</summary>
    PveFriendly = 0,

    /// <summary>Balanced PvP with PK penalties (<c>balanced</c>).</summary>
    Balanced = 1,

    /// <summary>Open PK &amp; Arena-focused rules (<c>free_pk_arena</c>).</summary>
    FreePkArena = 2,
}

/// <summary>Resolved Economy / Zen Sink preset.</summary>
public sealed record EconomyZenSinkPreset(
    EconomyZenSinkPresetId Id,
    string Key,
    string NameEn,
    string NameVi,
    double ZenDropMultiplier,
    double RepairAndResetSinkMultiplier,
    int MarketTaxPercent);

/// <summary>Resolved Events &amp; Boss schedule preset.</summary>
public sealed record EventsBossSchedulePreset(
    EventsBossSchedulePresetId Id,
    string Key,
    string NameEn,
    string NameVi,
    int EventIntervalMinutes,
    int BossRespawnMinMinutes,
    int BossRespawnMaxMinutes);

/// <summary>Resolved PvP / PK rules preset.</summary>
public sealed record PvpPkRulesPreset(
    PvpPkRulesPresetId Id,
    string Key,
    string NameEn,
    string NameVi,
    bool SafeZoneStrict,
    bool PkPenaltyEnabled,
    int MaxPkClearZenCost);

/// <summary>Combined mix-and-match host preset bundle.</summary>
public sealed record HostModulePresetBundle(
    EconomyZenSinkPreset Economy,
    EventsBossSchedulePreset EventsAndBoss,
    PvpPkRulesPreset PvpAndPk);

/// <summary>
/// Deterministic mix-and-match Economy/Zen Sink, Events/Boss Schedule, and PvP/PK Rules presets
/// (<c>HVR-110-ECONOMY-EVENTS-PVP-PRESETS</c>).
/// </summary>
public static class EconomyEventsPvpPresets
{
    /// <summary>Gets an Economy / Zen Sink preset.</summary>
    /// <param name="id">Preset ID.</param>
    /// <returns>Resolved <see cref="EconomyZenSinkPreset"/>.</returns>
    public static EconomyZenSinkPreset GetEconomyPreset(EconomyZenSinkPresetId id = EconomyZenSinkPresetId.Balanced) => id switch
    {
        EconomyZenSinkPresetId.AntiInflation => new(id, "anti_inflation", "Anti-Inflation Zen Sink", "Chống lạm phát Zen", 0.75, 1.5, 10),
        EconomyZenSinkPresetId.Balanced => new(id, "balanced", "Balanced Economy", "Kinh tế cân bằng", 1.0, 1.0, 5),
        EconomyZenSinkPresetId.Relaxed => new(id, "relaxed", "Relaxed Economy", "Kinh tế thoải mái", 1.4, 0.6, 2),
        _ => GetEconomyPreset(EconomyZenSinkPresetId.Balanced),
    };

    /// <summary>Gets an Events &amp; Boss Schedule preset.</summary>
    /// <param name="id">Preset ID.</param>
    /// <returns>Resolved <see cref="EventsBossSchedulePreset"/>.</returns>
    public static EventsBossSchedulePreset GetEventsPreset(EventsBossSchedulePresetId id = EventsBossSchedulePresetId.StandardDaily3To4h) => id switch
    {
        EventsBossSchedulePresetId.WeekendBurst1To2h => new(id, "weekend_burst_1_2h", "Weekend Burst (1-2h)", "Sự kiện dồn cuối tuần (1-2h)", 60, 60, 120),
        EventsBossSchedulePresetId.StandardDaily3To4h => new(id, "standard_daily_3_4h", "Standard Daily (3-4h)", "Chuẩn hằng ngày (3-4h)", 180, 180, 240),
        EventsBossSchedulePresetId.RareBoss6To12h => new(id, "rare_boss_6_12h", "Rare Boss (6-12h)", "Boss hiếm (6-12h)", 360, 360, 720),
        _ => GetEventsPreset(EventsBossSchedulePresetId.StandardDaily3To4h),
    };

    /// <summary>Gets a PvP / PK Rules preset.</summary>
    /// <param name="id">Preset ID.</param>
    /// <returns>Resolved <see cref="PvpPkRulesPreset"/>.</returns>
    public static PvpPkRulesPreset GetPvpPreset(PvpPkRulesPresetId id = PvpPkRulesPresetId.Balanced) => id switch
    {
        PvpPkRulesPresetId.PveFriendly => new(id, "pve_friendly", "PvE-Friendly", "Ưu tiên PvE an toàn", true, true, 5_000_000),
        PvpPkRulesPresetId.Balanced => new(id, "balanced", "Balanced PvP", "PvP cân bằng", true, true, 1_500_000),
        PvpPkRulesPresetId.FreePkArena => new(id, "free_pk_arena", "Free PK / Arena", "PK tự do / Đấu trường", false, false, 0),
        _ => GetPvpPreset(PvpPkRulesPresetId.Balanced),
    };

    /// <summary>Builds a mix-and-match host module preset bundle.</summary>
    /// <param name="economy">Economy preset ID.</param>
    /// <param name="events">Events &amp; Boss preset ID.</param>
    /// <param name="pvp">PvP / PK preset ID.</param>
    /// <returns>Combined <see cref="HostModulePresetBundle"/>.</returns>
    public static HostModulePresetBundle BuildBundle(
        EconomyZenSinkPresetId economy = EconomyZenSinkPresetId.Balanced,
        EventsBossSchedulePresetId events = EventsBossSchedulePresetId.StandardDaily3To4h,
        PvpPkRulesPresetId pvp = PvpPkRulesPresetId.Balanced) =>
        new(GetEconomyPreset(economy), GetEventsPreset(events), GetPvpPreset(pvp));
}
