// <copyright file="EngagementRankingEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Ranking score entry for an account or guild in a specific realm, category, and ISO week.</summary>
public sealed class EngagementRankingEntry
{
    /// <summary>Gets or sets the realm key.</summary>
    public string RealmKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the ranking category.</summary>
    public EngagementRankingCategory Category { get; set; }

    /// <summary>Gets or sets the ISO week key.</summary>
    public string WeekKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the hashed account identifier (for guilds, hash of guild ID/leader account).</summary>
    public string AccountHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the recipient account login key used strictly for internal gift-box delivery (never exposed publicly).</summary>
    public string DeliveryAccountKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the public display name (character or guild name).</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional guild ID.</summary>
    public uint GuildId { get; set; }

    /// <summary>Gets or sets the optional guild name.</summary>
    public string? GuildName { get; set; }

    /// <summary>Gets or sets the accumulated weekly score.</summary>
    public long Score { get; set; }

    /// <summary>Gets or sets the earliest UTC timestamp when the current score was achieved (ascending tiebreak).</summary>
    public DateTime FirstAchievedAtUtc { get; set; }

    /// <summary>Gets or sets the character level at scoring time (descending tiebreak).</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets a value indicating whether the account is banned.</summary>
    public bool IsBanned { get; set; }

    /// <summary>Gets or sets a value indicating whether the account is staff/GM/spectator.</summary>
    public bool IsStaff { get; set; }

    /// <summary>Gets or sets a value indicating whether the account is a bot or template.</summary>
    public bool IsBot { get; set; }

    /// <summary>Gets or sets a value indicating whether the account is soft-deleted.</summary>
    public bool IsSoftDeleted { get; set; }

    /// <summary>Gets or sets optional active guild member records ordered by earliest activity (for split payouts).</summary>
    public List<EngagementGuildMemberRecord> ActiveGuildMembers { get; set; } = [];
}
