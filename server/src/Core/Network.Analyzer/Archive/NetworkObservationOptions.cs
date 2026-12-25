// <copyright file="NetworkObservationOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Archive;

/// <summary>The settings for the archive of packets.</summary>
public class NetworkObservationOptions
{
    /// <summary>The name of the section in the settings.</summary>
    public const string SectionName = "NetworkObservation";

    /// <summary>Gets or sets a value indicating whether the packets of all players are written.</summary>
    public bool ArchiveEnabled { get; set; }

    /// <summary>Gets or sets the folder.</summary>
    public string ArchivePath { get; set; } = "captures";

    /// <summary>Gets or sets the size at which a new file starts, in megabytes. If it isn't positive, it's 50.</summary>
    public int MaximumSessionSizeMb { get; set; } = 50;

    /// <summary>Gets or sets the size of all sessions, in megabytes. If it isn't positive, there is no limit.</summary>
    public int MaximumTotalSizeMb { get; set; } = 1000;

    /// <summary>Gets or sets the number of days for which sessions are kept. If it isn't positive, it's forever.</summary>
    public int RetentionDays { get; set; } = 30;
}
