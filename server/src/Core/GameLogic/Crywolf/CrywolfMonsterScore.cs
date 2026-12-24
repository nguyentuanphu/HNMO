// <copyright file="CrywolfMonsterScore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>What a monster is worth.</summary>
public class CrywolfMonsterScore
{
    /// <summary>Gets or sets the number of the monster.</summary>
    public short MonsterNumber { get; set; }

    /// <summary>Gets or sets the points for its killer.</summary>
    public int Score { get; set; }
}
