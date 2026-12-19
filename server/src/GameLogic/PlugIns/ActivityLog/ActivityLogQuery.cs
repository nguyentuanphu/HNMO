// <copyright file="ActivityLogQuery.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ActivityLog;

/// <summary>
/// Filter parameters for querying the HNMO player activity log.
/// </summary>
public sealed class ActivityLogQuery
{
    /// <summary>Gets or sets optional account substring filter (matches Account or PartnerAccount).</summary>
    public string? Account { get; set; }

    /// <summary>
    /// Gets or sets a second account: together with <see cref="Account"/>, only entries between exactly these two accounts
    /// (either one as the actor, the other as the partner) match. Without <see cref="Account"/> it is ignored.
    /// </summary>
    public string? PairAccount { get; set; }

    /// <summary>Gets or sets optional character substring filter (matches Character or PartnerCharacter).</summary>
    public string? Character { get; set; }

    /// <summary>Gets or sets optional item name, GUID, or detail substring filter.</summary>
    public string? Item { get; set; }

    /// <summary>Gets or sets a filter for the exact origin serial, excluding old entity IDs and unstructured text.</summary>
    public Guid? ItemSerial { get; set; }

    /// <summary>Gets or sets optional activity type filter.</summary>
    public ActivityKind? Kind { get; set; }

    /// <summary>Gets or sets an exact combat mode filter.</summary>
    public ActivityPvpMode? PvpMode { get; set; }

    /// <summary>Gets or sets optional inclusive lower bound (UTC).</summary>
    public DateTime? FromUtc { get; set; }

    /// <summary>Gets or sets optional inclusive upper bound (UTC).</summary>
    public DateTime? ToUtc { get; set; }

    /// <summary>Gets or sets maximum entries to return (1..2000 unless <see cref="Unlimited"/> is true).</summary>
    public int MaxResults { get; set; } = 200;

    /// <summary>Gets or sets a value indicating whether all matching entries should be returned without the 2,000-row cap.</summary>
    public bool Unlimited { get; set; }

    /// <summary>Gets or sets a value indicating whether entries marked <see cref="ActivityLogEntry.IsBot"/> are excluded before limiting.</summary>
    public bool ExcludeBots { get; set; }

    /// <summary>Gets or sets an optional set of bot login or character names to exclude before limiting.</summary>
    public IReadOnlySet<string>? ExcludedAccounts { get; set; }

    /// <summary>Gets or sets an optional set of allowed activity kinds to filter before limiting.</summary>
    public IReadOnlySet<ActivityKind>? AllowedKinds { get; set; }

    /// <summary>Gets or sets a value indicating whether rows without an <see cref="ActivityLogEntry.Account"/> are excluded before limiting.</summary>
    public bool RequireAccount { get; set; }
}
