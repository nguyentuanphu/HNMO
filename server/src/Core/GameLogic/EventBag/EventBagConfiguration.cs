// <copyright file="EventBagConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EventBag;

/// <summary>Host settings for the 32-slot event bag (off by default, Season 9 only by default).</summary>
public sealed class EventBagConfiguration
{
    /// <summary>Total slots in one character's event bag (8 x 4 grid, indices 0–31).</summary>
    public const int SlotCount = 32;

    /// <summary>Gets or sets a value indicating whether deposits into the event bag are enabled (off by default). Withdrawals always work.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether deposits are restricted to Season 9 (default <c>true</c>; host may lift).</summary>
    public bool RestrictToSeasonNine { get; set; } = true;

    /// <summary>Gets or sets the persistent state file name passed to <see cref="PlugIns.IHnmoStateStore"/>.</summary>
    public string? FileName { get; set; } = "../save/event-bag.json";
}
