// <copyright file="GensRankBonus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Gens;

/// <summary>What the killer gains in addition if the victim has a better rank. Unconfirmed: the names.</summary>
public class GensRankBonus
{
    /// <summary>Gets or sets by how many ranks the victim is at least better. The largest one which fits counts.</summary>
    public int MinimumRankDifference { get; set; }

    /// <summary>Gets or sets the bonus for a killer with a high rank.</summary>
    public int HighRankBonus { get; set; }

    /// <summary>Gets or sets the bonus for a killer with a low rank, see <see cref="GensConfiguration.LowRankBonusFromRank"/>.</summary>
    public int LowRankBonus { get; set; }
}
