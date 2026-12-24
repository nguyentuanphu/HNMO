// <copyright file="GensKillContribution.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Gens;

/// <summary>What a kill in the battle zone counts for some difference of the levels. Unconfirmed: the names, except for <see cref="MinimumLevelDifference"/>.</summary>
public class GensKillContribution
{
    /// <summary>Gets or sets by how much the level of the killer is at least higher. The largest one which fits counts.</summary>
    public int MinimumLevelDifference { get; set; }

    /// <summary>Gets or sets what the killer gains.</summary>
    public int Gain { get; set; }

    /// <summary>Gets or sets what the victim loses.</summary>
    public int Loss { get; set; }
}
