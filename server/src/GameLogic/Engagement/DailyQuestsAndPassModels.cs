// <copyright file="DailyQuestsAndPassModels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Engagement;

using System;
using System.Collections.Generic;
using HNMO.GameLogic.PlugIns.GiftCodes;

/// <summary>
/// Supported Daily Quest objective kinds. Post-<c>0.97d</c> kinds are blocked on <see cref="EngagementRealmId.Classic"/>.
/// </summary>
public enum DailyQuestObjectiveKind
{
    /// <summary>Monster kills (Classic-safe).</summary>
    MonsterKills,

    /// <summary>Event clear (Classic-safe).</summary>
    EventClear,

    /// <summary>Item collection (Classic-safe).</summary>
    ItemCollect,

    /// <summary>Chaos/craft mix (Classic-safe).</summary>
    CraftMix,

    /// <summary>Party clear (Classic-safe).</summary>
    PartyClear,

    /// <summary>Boss hit (Classic-safe).</summary>
    BossHit,

    /// <summary>Character reset completion (Classic-safe).</summary>
    ResetComplete,

    /// <summary>Zen spend (Classic-safe).</summary>
    ZenSpend,

    /// <summary>Market trade (Classic-safe).</summary>
    MarketTrade,

    /// <summary>Master level gain (post-0.97d only).</summary>
    MasterLevelGain,

    /// <summary>Socket seed mix (post-0.97d only).</summary>
    SocketSeedMix,

    /// <summary>Pentagram upgrade (post-0.97d only).</summary>
    PentagramUpgrade,

    /// <summary>Ruud event clear (post-0.97d only).</summary>
    RuudEventClear,

    /// <summary>Gens kill (post-0.97d only).</summary>
    GensKill,
}

/// <summary>Definition of a single Daily Quest.</summary>
public sealed record DailyQuestDefinition(
    string QuestId,
    string TitleEn,
    string TitleVi,
    DailyQuestObjectiveKind ObjectiveKind,
    int TargetCount,
    int PointsReward,
    bool UsesPost097dItemOrSkill = false);

/// <summary>Definition of a Free Battle Pass milestone tier.</summary>
public sealed record FreePassMilestone(
    int Tier,
    int RequiredPoints,
    string TitleEn,
    string TitleVi,
    GiftCodeReward Reward,
    bool Post097dItem = false);

/// <summary>Host configuration for Daily Quests &amp; Free Battle Pass (<c>engagement:daily-quests-pass</c>).</summary>
public sealed class DailyQuestsAndPassConfig
{
    /// <summary>Gets or sets whether the host enabled this feature in AdminPanel (default <c>false</c>).</summary>
    public bool HostEnabled { get; set; }

    /// <summary>Gets or sets the target realm.</summary>
    public EngagementRealmId Realm { get; set; } = EngagementRealmId.S6;

    /// <summary>Gets or sets whether a paid track is enabled (must remain <c>false</c>).</summary>
    public bool PaidTrackEnabled { get; set; }

    /// <summary>Gets or sets whether commercial feature gates are enforced (must remain <c>false</c>).</summary>
    public bool EnforceFeatureGates { get; set; }

    /// <summary>Gets or sets the free pass season key.</summary>
    public string SeasonKey { get; set; } = "s1";

    /// <summary>Gets or sets the season duration in days (<c>7..180</c>).</summary>
    public int DurationDays { get; set; } = 30;

    /// <summary>Gets or sets the configured daily quests (up to 64).</summary>
    public IReadOnlyList<DailyQuestDefinition> Quests { get; set; } = [];

    /// <summary>Gets or sets the configured free pass milestones (up to 100).</summary>
    public IReadOnlyList<FreePassMilestone> Milestones { get; set; } = [];

    /// <summary>Returns <c>true</c> if <paramref name="kind"/> is post-<c>0.97d</c>.</summary>
    /// <param name="kind">Objective kind.</param>
    /// <returns><c>true</c> when disallowed on Classic <c>0.97d</c>.</returns>
    public static bool IsPost097dObjective(DailyQuestObjectiveKind kind) => kind switch
    {
        DailyQuestObjectiveKind.MasterLevelGain => true,
        DailyQuestObjectiveKind.SocketSeedMix => true,
        DailyQuestObjectiveKind.PentagramUpgrade => true,
        DailyQuestObjectiveKind.RuudEventClear => true,
        DailyQuestObjectiveKind.GensKill => true,
        _ => false,
    };
}

/// <summary>Result of recording daily quest progress.</summary>
public sealed record DailyProgressResult(
    bool Accepted,
    string StatusCode,
    string LocalDateKey,
    int NewlyCompletedQuests,
    int TotalSeasonPoints);

/// <summary>Result of claiming a Free Battle Pass milestone into Gift Box (<c>Alt+G</c>).</summary>
public sealed record FreePassClaimResult(
    bool Claimed,
    string StatusCode,
    string IdempotentClaimKey,
    Guid? GiftBoxSendId);
