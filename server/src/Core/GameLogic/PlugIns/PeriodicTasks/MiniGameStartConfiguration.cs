// <copyright file="MiniGameStartConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>The settings for opening the mini games of one type.</summary>
/// <remarks>Unconfirmed: the texts. The first one gets the minutes until the entrance closes.</remarks>
public class MiniGameStartConfiguration : PeriodicTaskConfiguration
{
    /// <summary>Gets or sets the message for each minute during which the entrance is open.</summary>
    [Display(Name = nameof(PlugInResources.MiniGameStartConfiguration_EntranceOpenedMessage_Name), ResourceType = typeof(PlugInResources))]
    public LocalizedString EntranceOpenedMessage { get; set; }

    /// <summary>Gets or sets the message after the entrance has closed.</summary>
    [Display(Name = nameof(PlugInResources.MiniGameStartConfiguration_EntranceClosedMessage_Name), ResourceType = typeof(PlugInResources))]
    public LocalizedString EntranceClosedMessage { get; set; }

    /// <summary>Sets the messages for the name of an event.</summary>
    /// <param name="name">The name.</param>
    protected void SetMessages(string name)
    {
        this.EntranceOpenedMessage = $"The entrance of {name} is open. It closes in {{0}} minute(s).||vi=Cổng vào {name} đang mở. Cổng đóng sau {{0}} phút.";
        this.EntranceClosedMessage = $"The entrance of {name} is closed.||vi=Cổng vào {name} đã đóng.";
    }
}
