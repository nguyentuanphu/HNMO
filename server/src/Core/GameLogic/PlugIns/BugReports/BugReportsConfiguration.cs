// <copyright file="BugReportsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.BugReports;

/// <summary>Configuration for <see cref="BugReportsPlugIn"/>.</summary>
public sealed class BugReportsConfiguration
{
    /// <summary>Gets or sets a value indicating whether bug and auto-error report collection is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the optional JSON state file name when an <see cref="IHnmoStateStore"/> is attached.</summary>
    public string FileName { get; set; } = "bug-reports.json";

    /// <summary>Gets or sets the maximum number of reports retained in the ring buffer.</summary>
    public int MaxStoredReports { get; set; } = 200;

    /// <summary>Gets or sets the maximum number of reports returned in a player's list query.</summary>
    public int MaxReportsPerPlayer { get; set; } = 20;

    /// <summary>Gets or sets the maximum character length for report summary or detail text.</summary>
    public int MaxTextLength { get; set; } = 1024;

    /// <summary>Gets or sets the minimum seconds required between submissions by the same player.</summary>
    public int MinSubmitIntervalSeconds { get; set; } = 10;
}
