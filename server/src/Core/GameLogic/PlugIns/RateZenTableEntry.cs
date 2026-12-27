// <copyright file="RateZenTableEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>A per-map monster Zen drop override entry.</summary>
public class RateZenTableEntry
{
    /// <summary>Gets or sets the map number.</summary>
    public short MapNumber { get; set; }

    /// <summary>Gets or sets the minimum Zen amount.</summary>
    public int MinimumZen { get; set; } = 100;

    /// <summary>Gets or sets the maximum Zen amount.</summary>
    public int MaximumZen { get; set; } = 100;
}
