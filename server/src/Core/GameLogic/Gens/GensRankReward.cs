// <copyright file="GensRankReward.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Gens;

/// <summary>What the members with a rank get each month.</summary>
public class GensRankReward
{
    /// <summary>Gets or sets the rank.</summary>
    public byte Rank { get; set; }

    /// <summary>Gets or sets the group of the item.</summary>
    public byte ItemGroup { get; set; }

    /// <summary>Gets or sets the number of the item.</summary>
    public short ItemNumber { get; set; }

    /// <summary>Gets or sets how many of them a member gets.</summary>
    public int Count { get; set; }
}
