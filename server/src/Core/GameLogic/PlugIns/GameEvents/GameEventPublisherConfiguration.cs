// <copyright file="GameEventPublisherConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameEvents;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings of <see cref="GameEventPublisherPlugIn"/>.</summary>
public class GameEventPublisherConfiguration
{
    /// <summary>Gets or sets a value indicating whether the entrance, the beginning and the end of mini games are told.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_PublishMiniGameEvents_Name), ResourceType = typeof(PlugInResources))]
    public bool PublishMiniGameEvents { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the beginning and the end of invasions are told.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_PublishInvasionEvents_Name), ResourceType = typeof(PlugInResources))]
    public bool PublishInvasionEvents { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether each new state of the castle siege is told.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_PublishCastleSiegeEvents_Name), ResourceType = typeof(PlugInResources))]
    public bool PublishCastleSiegeEvents { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the messages of game masters to everybody are told.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_PublishGlobalNotices_Name), ResourceType = typeof(PlugInResources))]
    public bool PublishGlobalNotices { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether excellent items which a monster drops are told.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_PublishExcellentItemDrops_Name), ResourceType = typeof(PlugInResources))]
    public bool PublishExcellentItemDrops { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether ancient items which a monster drops are told.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_PublishAncientItemDrops_Name), ResourceType = typeof(PlugInResources))]
    public bool PublishAncientItemDrops { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the death of a boss is told.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_PublishBossKills_Name), ResourceType = typeof(PlugInResources))]
    public bool PublishBossKills { get; set; } = true;

    /// <summary>Gets or sets the numbers of the monsters which are bosses.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_BossMonsterNumbers_Name), ResourceType = typeof(PlugInResources))]
    public ICollection<short> BossMonsterNumbers { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether it is told that a character has reached one of the levels.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_PublishLevelMilestones_Name), ResourceType = typeof(PlugInResources))]
    public bool PublishLevelMilestones { get; set; } = true;

    /// <summary>Gets or sets the levels which are told.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_LevelMilestones_Name), ResourceType = typeof(PlugInResources))]
    public ICollection<int> LevelMilestones { get; set; } = [400];

    /// <summary>Gets or sets the master levels which are told.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_MasterLevelMilestones_Name), ResourceType = typeof(PlugInResources))]
    public ICollection<int> MasterLevelMilestones { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the messages to a guild, an alliance and the world are told.</summary>
    [Display(Name = nameof(PlugInResources.GameEventPublisherConfiguration_PublishChatMessages_Name), ResourceType = typeof(PlugInResources))]
    public bool PublishChatMessages { get; set; }
}
