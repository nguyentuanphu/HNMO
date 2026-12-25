// <copyright file="PentagramMaterial.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>Items a pentagram mix takes from the bag (admin setting).</summary>
public sealed class PentagramMaterial
{
    /// <summary>Gets or sets the item group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets how many pieces are taken.</summary>
    public int Count { get; set; } = 1;
}
