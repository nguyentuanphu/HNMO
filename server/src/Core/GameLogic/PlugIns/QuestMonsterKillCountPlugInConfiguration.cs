// <copyright file="QuestMonsterKillCountPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>The settings for counting the monsters of quests.</summary>
public class QuestMonsterKillCountPlugInConfiguration
{
    /// <summary>Gets or sets the message after each kill: the quest, the monster, the kills and the needed kills.</summary>
    [Display(Name = nameof(PlugInResources.QuestMonsterKillCountPlugInConfiguration_Message_Name), ResourceType = typeof(PlugInResources))]
    public LocalizedString Message { get; set; } = "[{0}] Defeat {1} - {2}/{3}";
}
