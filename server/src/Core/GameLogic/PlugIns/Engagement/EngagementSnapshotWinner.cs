// <copyright file="EngagementSnapshotWinner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>One sealed winner entry inside an <see cref="EngagementWeeklySnapshot"/>.</summary>
public sealed class EngagementSnapshotWinner
{
    /// <summary>Gets or sets the 1-based rank.</summary>
    public int Rank { get; set; }

    /// <summary>Gets or sets the hashed account identifier.</summary>
    public string AccountHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the internal delivery account login key.</summary>
    public string DeliveryAccountKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the display name at snapshot time.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Gets or sets the final weekly score.</summary>
    public long Score { get; set; }

    /// <summary>Gets or sets the character level at snapshot time.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the optional guild ID.</summary>
    public uint GuildId { get; set; }

    /// <summary>Gets or sets the optional guild name.</summary>
    public string? GuildName { get; set; }

    /// <summary>Gets or sets active guild members ordered by earliest activity for split payouts.</summary>
    public List<EngagementGuildMemberRecord> ActiveGuildMembers { get; set; } = [];
}
