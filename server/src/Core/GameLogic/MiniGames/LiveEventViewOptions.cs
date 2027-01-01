// <copyright file="LiveEventViewOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>Host settings for the read-only live event viewer (off by default).</summary>
public sealed class LiveEventViewOptions
{
    /// <summary>Minimum allowed concurrent viewer cap.</summary>
    public const int MinViewers = 1;

    /// <summary>Maximum allowed concurrent viewer cap.</summary>
    public const int MaxAllowedViewers = 500;

    /// <summary>Default concurrent viewer cap.</summary>
    public const int DefaultMaxViewers = 50;

    /// <summary>Maximum alive monster dots included in one event snapshot.</summary>
    public const int MaxMonsterDotsPerSnapshot = 200;

    /// <summary>Gets or sets a value indicating whether the read-only live event view is enabled (off by default).</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether Blood Castle snapshots are included when enabled.</summary>
    public bool BloodCastleEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Devil Square snapshots are included when enabled.</summary>
    public bool DevilSquareEnabled { get; set; } = true;

    /// <summary>Gets or sets the configured concurrent viewer cap (default 50, clamped 1–500).</summary>
    public int MaxViewers { get; set; } = DefaultMaxViewers;

    /// <summary>Gets or sets the sliding lease duration per signed-in viewer (default 30 seconds).</summary>
    public TimeSpan ViewerLeaseDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Returns the effective viewer cap clamped to 1–500.</summary>
    /// <returns>The clamped viewer cap.</returns>
    public int GetEffectiveMaxViewers() => Math.Clamp(this.MaxViewers, MinViewers, MaxAllowedViewers);
}
