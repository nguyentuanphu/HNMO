// <copyright file="UltimateAutoPlayConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

/// <summary>
/// Clamped, host-configurable settings for Ultimate Auto Play (next unblocked standalone Core type).
/// </summary>
public sealed class UltimateAutoPlayConfiguration
{
    /// <summary>Minimum allowed hunting range in tiles.</summary>
    public const int MinHuntingRange = 1;

    /// <summary>Maximum allowed hunting range in tiles.</summary>
    public const int MaxHuntingRange = 12;

    /// <summary>Maximum allowed daily Auto Play minutes (0 = unlimited).</summary>
    public const int MaxDailyMinutes = 1440;

    /// <summary>Gets or sets a value indicating whether Ultimate Auto Play is enabled.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets whether auto-reset is permitted.</summary>
    public bool AllowAutoReset { get; set; }

    /// <summary>Gets or sets whether return summary notifications are enabled.</summary>
    public bool AllowReturnSummary { get; set; } = true;

    /// <summary>Gets or sets the configured hunting range in tiles.</summary>
    public int HuntingRange { get; set; } = 6;

    /// <summary>Gets or sets the daily limit in minutes (0 = unlimited).</summary>
    public int DailyLimitMinutes { get; set; }

    /// <summary>Returns a copy with all numeric values clamped to safe ranges.</summary>
    /// <returns>The clamped configuration.</returns>
    public UltimateAutoPlayConfiguration Clamp() => new()
    {
        Enabled = this.Enabled,
        AllowAutoReset = this.AllowAutoReset,
        AllowReturnSummary = this.AllowReturnSummary,
        HuntingRange = Math.Clamp(this.HuntingRange, MinHuntingRange, MaxHuntingRange),
        DailyLimitMinutes = Math.Clamp(this.DailyLimitMinutes, 0, MaxDailyMinutes),
    };
}
