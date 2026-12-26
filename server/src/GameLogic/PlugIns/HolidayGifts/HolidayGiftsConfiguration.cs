// <copyright file="HolidayGiftsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HolidayGifts;

using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

/// <summary>
/// Configuration for <see cref="HolidayGiftsPlugIn"/>: per-gift monster drop toggles, rates, maps, and date window.
/// Everything is off by default.
/// </summary>
public sealed class HolidayGiftsConfiguration
{
    /// <summary>Gets or sets the configured gift drop rules.</summary>
    [Display(Name = "Holiday gift rules")]
    public List<HolidayGiftDropRule> Rules { get; set; } = [];
}

/// <summary>
/// Drop schedule and rate for one holiday gift item.
/// </summary>
public sealed class HolidayGiftDropRule
{
    /// <summary>Gets or sets the stable gift key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether monster drops are enabled (off by default).</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the drop chance percentage (0..100).</summary>
    public double DropRatePercent { get; set; } = 1.0;

    /// <summary>Gets or sets the allowed map numbers (empty = all maps).</summary>
    public List<int> MapNumbers { get; set; } = [];

    /// <summary>Gets or sets the first active day (Sydney date, yyyy-MM-dd), or null for no start limit.</summary>
    public string? FirstDay { get; set; }

    /// <summary>Gets or sets the last active day (Sydney date, yyyy-MM-dd), or null for no end limit.</summary>
    public string? LastDay { get; set; }
}
