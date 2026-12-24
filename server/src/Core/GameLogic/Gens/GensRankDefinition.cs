// <copyright file="GensRankDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Gens;

/// <summary>What a rank in the gens asks for.</summary>
public class GensRankDefinition
{
    /// <summary>Gets or sets the rank. The best one is 1.</summary>
    public byte Rank { get; set; }

    /// <summary>Gets or sets the lowest contribution.</summary>
    public int MinimumContribution { get; set; }

    /// <summary>Gets or sets the last place in the ranking which gets the rank; 0 if the place doesn't matter.</summary>
    public int MaximumRankingPosition { get; set; }
}
