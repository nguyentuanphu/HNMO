// <copyright file="PlayerRankingConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for <see cref="PlayerRankingPlugIn"/>.</summary>
public class PlayerRankingConfiguration
{
    /// <summary>Gets or sets a value indicating whether rankings are enabled.</summary>
    public bool EnableRankings { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether bulk stat allocation via the panel is enabled.</summary>
    public bool EnableBulkAddStats { get; set; } = true;

    /// <summary>Gets or sets the number of top entries included in leaderboards.</summary>
    public int TopCount { get; set; } = 20;

    /// <summary>Gets or sets the leaderboard cache lifetime in seconds.</summary>
    public int CacheSeconds { get; set; } = 30;

    /// <summary>Gets or sets a value indicating whether the online leaderboard section is shown.</summary>
    public bool ShowOnlineLeaderboard { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether guild rankings are shown.</summary>
    public bool ShowGuildRankings { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether event rankings are shown.</summary>
    public bool ShowEventRankings { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether online status flags are exposed.</summary>
    public bool ShowOnlineStatus { get; set; } = true;
}
