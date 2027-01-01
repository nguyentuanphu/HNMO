// <copyright file="EngagementWeeklySnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Immutable weekly ranking snapshot sealed with an integrity hash.</summary>
public sealed class EngagementWeeklySnapshot
{
    /// <summary>Gets or sets the unique snapshot key (<c>{realm}:{category}:{weekKey}</c>).</summary>
    public string SnapshotKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the canonical realm key.</summary>
    public string RealmKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the ranking category.</summary>
    public EngagementRankingCategory Category { get; set; }

    /// <summary>Gets or sets the ISO week key.</summary>
    public string WeekKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp when the snapshot was sealed.</summary>
    public DateTime TakenAtUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether the snapshot was skipped because policy or host switches were off (never paid).</summary>
    public bool Skipped { get; set; }

    /// <summary>Gets or sets the optional skip reason code.</summary>
    public string? SkipReason { get; set; }

    /// <summary>Gets or sets the deterministic SHA-256 integrity hash over rank, account hash, and score.</summary>
    public string IntegrityHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the immutable ordered winner list.</summary>
    public List<EngagementSnapshotWinner> Winners { get; set; } = [];

    /// <summary>Gets or sets individual recipient delivery records enabling safe resume without double-paying.</summary>
    public Dictionary<string, EngagementRecipientDelivery> Deliveries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
