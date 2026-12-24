// <copyright file="GiftCodeItem.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GiftCodes;

using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.TopRaces;

/// <summary>
/// An item of a gift code's reward.
/// </summary>
public class GiftCodeItem
{
    /// <summary>Gets or sets the item group.</summary>
    [Range(0, 15)]
    public short Group { get; set; }

    /// <summary>Gets or sets the item number in its group.</summary>
    [Range(0, 511)]
    public short Number { get; set; }

    /// <summary>Gets or sets the item level.</summary>
    [Range(0, 15)]
    public byte Level { get; set; }

    /// <summary>Gets or sets how many pieces of the item are given; pieces which stack are given in stacks.</summary>
    [Range(1, 50)]
    public int Count { get; set; } = 1;

    /// <summary>Gets or sets the durability of a piece, 0 is full. When it is set for a stackable item (potions, jewels), it is the size of a stack, and <see cref="Count"/> is the number of stacks.</summary>
    [Range(0, 255)]
    public byte Durability { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has its skill (when it has one).</summary>
    public bool Skill { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has luck (when it can).</summary>
    public bool Luck { get; set; }

    /// <summary>Gets or sets the level of the item's additional option (0-4, when it can have one).</summary>
    [Range(0, 7)]
    public byte OptionLevel { get; set; }

    /// <summary>Gets or sets the excellent options as bits (1-63; 0 is none).</summary>
    [Range(0, 63)]
    public byte ExcellentOptions { get; set; }
}
