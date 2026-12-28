// <copyright file="FixedItemOptionRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>An admin-defined fixed item option rule applied on dropped items.</summary>
public class FixedItemOptionRule
{
    /// <summary>Gets or sets the rule identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this rule is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the display label.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets the target item group, or -1 for any.</summary>
    public int ItemGroup { get; set; } = -1;

    /// <summary>Gets or sets the target item number, or -1 for any.</summary>
    public int ItemNumber { get; set; } = -1;

    /// <summary>Gets or sets the drop source filter (<c>all</c>, <c>box_event</c>, or <c>monster</c>).</summary>
    public string SourceFilter { get; set; } = "all";

    /// <summary>Gets or sets the map number, or -1 for any map.</summary>
    public int MapNumber { get; set; } = -1;

    /// <summary>Gets or sets a value indicating whether skill is pinned if supported by the item.</summary>
    public bool PinSkill { get; set; }

    /// <summary>Gets or sets a value indicating whether luck is pinned if supported by the item.</summary>
    public bool PinLuck { get; set; }

    /// <summary>Gets or sets the minimum item upgrade level.</summary>
    public int MinLevel { get; set; }

    /// <summary>Gets or sets the minimum normal option level.</summary>
    public int MinOptionLevel { get; set; }

    /// <summary>Gets or sets the minimum number of excellent options.</summary>
    public int MinExcellentCount { get; set; }

    /// <summary>Gets or sets a bitmask of forced excellent option numbers/indices.</summary>
    public int ForcedExcellentBits { get; set; }

    /// <summary>Gets or sets the pre-conversion excellent bitmask for legacy configs, if any.</summary>
    public int? ExcellentBitsBeforeUpdate { get; set; }
}
