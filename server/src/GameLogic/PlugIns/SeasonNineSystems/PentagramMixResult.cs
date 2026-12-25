// <copyright file="PentagramMixResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>One item a successful pentagram mix can give (admin setting).</summary>
public sealed class PentagramMixResult
{
    /// <summary>Gets or sets the number of the item in group 12.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the share of this item among the results of the mix.</summary>
    public int Chance { get; set; }
}
