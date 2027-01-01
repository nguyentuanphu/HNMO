// <copyright file="DuplicateItemDetectorOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AntiDupe;

using HNMO.GameLogic.PlugIns;

/// <summary>Configuration options for <see cref="DuplicateItemDetector"/>.</summary>
public sealed class DuplicateItemDetectorOptions
{
    /// <summary>Default scan interval in minutes.</summary>
    public const int DefaultScanIntervalMinutes = 60;

    /// <summary>Minimum allowed scan interval in minutes.</summary>
    public const int MinimumScanIntervalMinutes = 5;

    /// <summary>Default delay before the first scan after server start, in minutes.</summary>
    public const int DefaultInitialDelayMinutes = 2;

    /// <summary>Gets or sets a value indicating whether periodic duplicate scans are enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether detected duplicate items are frozen from player actions. Defaults to <c>true</c>.</summary>
    public bool FreezeDuplicates { get; set; } = true;

    /// <summary>Gets or sets the periodic scan interval in minutes (clamped to at least <see cref="MinimumScanIntervalMinutes"/>).</summary>
    public int ScanIntervalMinutes { get; set; } = DefaultScanIntervalMinutes;

    /// <summary>Gets or sets the initial delay before the first scan after server start, in minutes.</summary>
    public int InitialDelayMinutes { get; set; } = DefaultInitialDelayMinutes;

    /// <summary>Gets or sets the state store file name.</summary>
    public string FileName { get; set; } = HnmoSaveFolder.DefaultStateFileName;

    /// <summary>Gets the effective scan interval clamped to at least <see cref="MinimumScanIntervalMinutes"/> minutes.</summary>
    public TimeSpan EffectiveScanInterval => TimeSpan.FromMinutes(Math.Max(MinimumScanIntervalMinutes, this.ScanIntervalMinutes));

    /// <summary>Gets the effective initial delay after server start.</summary>
    public TimeSpan EffectiveInitialDelay => TimeSpan.FromMinutes(Math.Max(0, this.InitialDelayMinutes));
}
