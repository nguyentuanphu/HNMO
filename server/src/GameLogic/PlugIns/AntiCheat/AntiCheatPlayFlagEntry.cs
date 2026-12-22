// <copyright file="AntiCheatPlayFlagEntry.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System;

/// <summary>
/// Flagged-player review record for bot-like play signals stored in <see cref="HnmoStateStore"/> (<c>antiCheatPlayFlags</c>).
/// Flag-only: never triggers automatic ban, mute, or disconnect.
/// </summary>
public sealed class AntiCheatPlayFlagEntry
{
    /// <summary>Gets or sets unique identifier for this flagged-player signal record.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets account login name.</summary>
    public string Account { get; set; } = string.Empty;

    /// <summary>Gets or sets character name.</summary>
    public string Character { get; set; } = string.Empty;

    /// <summary>Gets or sets normalized client IP address.</summary>
    public string IpAddress { get; set; } = string.Empty;

    /// <summary>Gets or sets client machine identifier (<c>ClientMachineId</c>).</summary>
    public string ClientMachineId { get; set; } = string.Empty;

    /// <summary>Gets or sets per-PC window context (e.g., <c>2/3 windows</c>).</summary>
    public string PcContext { get; set; } = string.Empty;

    /// <summary>Gets or sets play-flag signal (<c>RoboticCadence</c>, <c>PacketFlood</c>, <c>UnattendedLoop</c>, <c>MultiWindowCorrelation</c>).</summary>
    public string Signal { get; set; } = string.Empty;

    /// <summary>Gets or sets diagnostic details for the latest flag.</summary>
    public string Details { get; set; } = string.Empty;

    /// <summary>Gets or sets total number of times this signal was raised for this player.</summary>
    public int HitCount { get; set; }

    /// <summary>Gets or sets UTC timestamp of the first flag.</summary>
    public DateTime FirstFlaggedAtUtc { get; set; }

    /// <summary>Gets or sets Sydney local timestamp of the first flag.</summary>
    public string FirstFlaggedAtSydney { get; set; } = string.Empty;

    /// <summary>Gets or sets UTC timestamp of the most recent flag.</summary>
    public DateTime LastFlaggedAtUtc { get; set; }

    /// <summary>Gets or sets Sydney local timestamp of the most recent flag.</summary>
    public string LastFlaggedAtSydney { get; set; } = string.Empty;
}
