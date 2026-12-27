// <copyright file="PlayerRankingConfiguration.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PlayerRanking;

/// <summary>
/// Configuration for <see cref="PlayerRankingPlugIn"/> (controls the in-game ranking panel and bulk add-stats window).
/// </summary>
public sealed class PlayerRankingConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether the in-game Player Rankings panel (<c>Shift+H</c> / <c>/rank</c>) is enabled.
    /// </summary>
    public bool EnableRankings { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the bulk Add Stats window (<c>Shift+A</c>) is enabled.
    /// </summary>
    public bool EnableBulkAddStats { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum number of entries returned per leaderboard tab (<c>5..100</c>).
    /// </summary>
    public int TopCount { get; set; } = 20;

    /// <summary>
    /// Gets or sets how many seconds database ranking snapshots are cached (<c>0..300</c>).
    /// </summary>
    public int CacheSeconds { get; set; } = 30;

    /// <summary>
    /// Gets or sets a value indicating whether the Top Online Players tab is shown.
    /// </summary>
    public bool ShowOnlineLeaderboard { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the Top Guilds tab is shown.
    /// </summary>
    public bool ShowGuildRankings { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether Mini-Game event leaderboards (Blood Castle, Devil Square, Chaos Castle) are shown.
    /// </summary>
    public bool ShowEventRankings { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether character rows display an online status indicator.
    /// </summary>
    public bool ShowOnlineStatus { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the Per-Class leaderboard tab is shown.
    /// </summary>
    public bool ShowClassRankings { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the Top by Defeated Players leaderboard tab is shown.
    /// </summary>
    public bool ShowDefeatedRankings { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the Top by Play Time leaderboard tab is shown.
    /// </summary>
    public bool ShowPlayTimeRankings { get; set; } = true;

    /// <summary>
    /// Gets or sets the persistence state file key (<see cref="HnmoStateStore.StateFileName"/>).
    /// </summary>
    public string FileName { get; set; } = HnmoStateStore.StateFileName;
}
