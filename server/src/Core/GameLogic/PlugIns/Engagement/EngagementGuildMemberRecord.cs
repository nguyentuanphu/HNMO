// <copyright file="EngagementGuildMemberRecord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Active guild member entry used when splitting guild rewards.</summary>
public sealed class EngagementGuildMemberRecord
{
    /// <summary>Gets or sets the hashed account identifier.</summary>
    public string AccountHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the internal delivery account login key (never exposed publicly).</summary>
    public string DeliveryAccountKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp of first qualifying activity this week.</summary>
    public DateTime FirstActiveAtUtc { get; set; }
}
