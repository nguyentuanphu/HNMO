// <copyright file="MiniGameStartConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.ComponentModel;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.Interfaces;

/// <summary>
/// The minimal minigame start configuration.
/// </summary>
public abstract class MiniGameStartConfiguration : PeriodicTaskConfiguration
{
    /// <summary>
    /// Gets or sets the entrance opened message.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MiniGameStartConfiguration_EntranceOpenedMessage_Name), Order = 100)]
    public LocalizedString EntranceOpenedMessage { get; set; }

    /// <summary>
    /// Gets or sets the entrance closed message.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.MiniGameStartConfiguration_EntranceClosedMessage_Name), Order = 101)]
    public LocalizedString EntranceClosedMessage { get; set; }

    /// <summary>
    /// Gets or sets the optional extra prize given at the end of the event.
    /// </summary>
    [Browsable(false)]
    public ExtraEventPrize ExtraPrize { get; set; } = new();
}