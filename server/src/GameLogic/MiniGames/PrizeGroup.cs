// <copyright file="PrizeGroup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>
/// Items of a <see cref="PrizeBag"/> which share one chance.
/// </summary>
public class PrizeGroup
{
    /// <summary>Gets or sets the chance in percent that the prize is one of these items.</summary>
    [Range(0.0, 100.0)]
    public double Chance { get; set; }

    /// <summary>Gets or sets the items; each is as likely as the others.</summary>
    public IList<PrizeItem> Items { get; set; } = new List<PrizeItem>();
}
