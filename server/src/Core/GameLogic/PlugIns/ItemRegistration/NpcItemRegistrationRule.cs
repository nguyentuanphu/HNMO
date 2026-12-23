// <copyright file="NpcItemRegistrationRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemRegistration;

using HNMO.DataModel.Configuration;

/// <summary>Which items an NPC registers, and what players get for them.</summary>
public class NpcItemRegistrationRule
{
    /// <summary>Gets or sets the number of the NPC.</summary>
    public short NpcNumber { get; set; }

    /// <summary>Gets or sets the group of the items.</summary>
    public byte AcceptedItemGroup { get; set; }

    /// <summary>Gets or sets the number of the items.</summary>
    public short AcceptedItemNumber { get; set; }

    /// <summary>Gets or sets how many items a player has to register for one reward.</summary>
    public int RequiredItemsCount { get; set; } = 1;

    /// <summary>Gets or sets the money which is given.</summary>
    public int RewardZen { get; set; }

    /// <summary>Gets or sets the group of which an item is given, if any.</summary>
    public DropItemGroup? RewardDropItemGroup { get; set; }
}
