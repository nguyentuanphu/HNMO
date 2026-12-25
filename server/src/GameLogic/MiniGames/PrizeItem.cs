// <copyright file="PrizeItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>
/// One item a <see cref="PrizeGroup"/> can give, with what it may carry.
/// </summary>
public class PrizeItem
{
    /// <summary>Gets or sets the item group.</summary>
    [Range(0, 15)]
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number in its group.</summary>
    [Range(0, 511)]
    public short Number { get; set; }

    /// <summary>Gets or sets the lowest level.</summary>
    [Range(0, 15)]
    public byte MinimumLevel { get; set; }

    /// <summary>Gets or sets the highest level.</summary>
    [Range(0, 15)]
    public byte MaximumLevel { get; set; }

    /// <summary>Gets or sets a value indicating whether it has its skill, when there is one.</summary>
    public bool Skill { get; set; }

    /// <summary>Gets or sets a value indicating whether it has luck.</summary>
    public bool Luck { get; set; }

    /// <summary>Gets or sets the level of the additional option; 1 stands for +4, 0 for none.</summary>
    [Range(0, 7)]
    public byte OptionLevel { get; set; }

    /// <summary>Gets or sets a value indicating whether it is excellent, with random options.</summary>
    public bool Excellent { get; set; }
}
