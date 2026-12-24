// <copyright file="NpcItemRegistrationRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemRegistration;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Which items an NPC registers, and what players get for them.</summary>
public class NpcItemRegistrationRule
{
    /// <summary>Gets or sets the number of the NPC.</summary>
    [Display(Name = nameof(PlugInResources.NpcItemRegistrationRule_NpcNumber_Name), Description = nameof(PlugInResources.NpcItemRegistrationRule_NpcNumber_Description), ResourceType = typeof(PlugInResources))]
    public short NpcNumber { get; set; }

    /// <summary>Gets or sets the group of the items.</summary>
    [Display(Name = nameof(PlugInResources.NpcItemRegistrationRule_AcceptedItemGroup_Name), Description = nameof(PlugInResources.NpcItemRegistrationRule_AcceptedItemGroup_Description), ResourceType = typeof(PlugInResources))]
    public byte AcceptedItemGroup { get; set; }

    /// <summary>Gets or sets the number of the items.</summary>
    [Display(Name = nameof(PlugInResources.NpcItemRegistrationRule_AcceptedItemNumber_Name), Description = nameof(PlugInResources.NpcItemRegistrationRule_AcceptedItemNumber_Description), ResourceType = typeof(PlugInResources))]
    public short AcceptedItemNumber { get; set; }

    /// <summary>Gets or sets how many items a player has to register for one reward.</summary>
    [Display(Name = nameof(PlugInResources.NpcItemRegistrationRule_RequiredItemsCount_Name), Description = nameof(PlugInResources.NpcItemRegistrationRule_RequiredItemsCount_Description), ResourceType = typeof(PlugInResources))]
    public int RequiredItemsCount { get; set; } = 1;

    /// <summary>Gets or sets the money which is given.</summary>
    [Display(Name = nameof(PlugInResources.NpcItemRegistrationRule_RewardZen_Name), Description = nameof(PlugInResources.NpcItemRegistrationRule_RewardZen_Description), ResourceType = typeof(PlugInResources))]
    public int RewardZen { get; set; }

    /// <summary>Gets or sets the group of which an item is given, if any.</summary>
    [Display(Name = nameof(PlugInResources.NpcItemRegistrationRule_RewardDropItemGroup_Name), Description = nameof(PlugInResources.NpcItemRegistrationRule_RewardDropItemGroup_Description), ResourceType = typeof(PlugInResources))]
    public DropItemGroup? RewardDropItemGroup { get; set; }
}
