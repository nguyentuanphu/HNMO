// <copyright file="PentagramMaterialDropSetting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>A material of the pentagram mixes which a monster drops (admin setting).</summary>
public sealed class PentagramMaterialDropSetting
{
    /// <summary>Gets or sets the number of the monster.</summary>
    public short MonsterNumber { get; set; }

    /// <summary>Gets or sets the number of the item in group 12.</summary>
    public short ItemNumber { get; set; }

    /// <summary>Gets or sets the chance, out of 10000. Each material of a monster has its own roll.</summary>
    public int Chance { get; set; }
}
