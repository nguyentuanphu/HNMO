// <copyright file="ClearInventoryConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>The settings of <see cref="ClearInventoryChatCommandPlugIn"/>.</summary>
/// <remarks>An empty text isn't shown.</remarks>
public class ClearInventoryConfiguration
{
    /// <summary>Gets or sets the price.</summary>
    [Display(Name = nameof(PlugInResources.ClearInventoryConfiguration_MoneyCost_Name), Description = nameof(PlugInResources.ClearInventoryConfiguration_MoneyCost_Description), ResourceType = typeof(PlugInResources))]
    public int MoneyCost { get; set; }

    /// <summary>Gets or sets a value indicating whether the command has to be written twice.</summary>
    [Display(Name = nameof(PlugInResources.ClearInventoryConfiguration_RequireConfirmation_Name), Description = nameof(PlugInResources.ClearInventoryConfiguration_RequireConfirmation_Description), ResourceType = typeof(PlugInResources))]
    public bool RequireConfirmation { get; set; } = true;

    /// <summary>Gets or sets what the player is told the first time.</summary>
    [Display(Name = nameof(PlugInResources.ClearInventoryConfiguration_ConfirmationMessage_Name), Description = nameof(PlugInResources.ClearInventoryConfiguration_ConfirmationMessage_Description), ResourceType = typeof(PlugInResources))]
    public LocalizedString ConfirmationMessage { get; set; } = "Confirmation: run again within 10 seconds to confirm inventory clearing||vi=Xác nhận: gõ lại lệnh trong vòng 10 giây để xác nhận dọn túi đồ";

    /// <summary>Gets or sets what the player is told in the end.</summary>
    [Display(Name = nameof(PlugInResources.ClearInventoryConfiguration_InventoryClearedMessage_Name), Description = nameof(PlugInResources.ClearInventoryConfiguration_InventoryClearedMessage_Description), ResourceType = typeof(PlugInResources))]
    public LocalizedString InventoryClearedMessage { get; set; } = "Inventory cleared||vi=Đã dọn túi đồ";

    /// <summary>Gets or sets what a player is told who can't pay the price.</summary>
    [Display(Name = nameof(PlugInResources.ClearInventoryConfiguration_NotEnoughMoneyMessage_Name), Description = nameof(PlugInResources.ClearInventoryConfiguration_NotEnoughMoneyMessage_Description), ResourceType = typeof(PlugInResources))]
    public LocalizedString NotEnoughMoneyMessage { get; set; } = "Not enough money to run command||vi=Không đủ tiền để chạy lệnh";
}
