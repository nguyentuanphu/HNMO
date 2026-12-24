// <copyright file="ClearInventoryConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.Interfaces;

/// <summary>The settings of <see cref="ClearInventoryChatCommandPlugIn"/>.</summary>
/// <remarks>Unconfirmed: the texts, and that the command has to be repeated by default.</remarks>
public class ClearInventoryConfiguration
{
    /// <summary>Gets or sets the level which is needed.</summary>
    public int MinimumLevel { get; set; } = 1;

    /// <summary>Gets or sets the price.</summary>
    public int MoneyCost { get; set; }

    /// <summary>Gets or sets a value indicating whether the command has to be written twice.</summary>
    public bool RequireConfirmation { get; set; } = true;

    /// <summary>Gets or sets what the player is told the first time.</summary>
    public LocalizedString ConfirmationMessage { get; set; } = "All items in your bag will be destroyed. Write the command again to go on.||vi=Mọi vật phẩm trong túi của bạn sẽ bị hủy. Hãy gõ lại lệnh để tiếp tục.";

    /// <summary>Gets or sets what the player is told in the end.</summary>
    public LocalizedString InventoryClearedMessage { get; set; } = "All items in your bag have been destroyed.||vi=Mọi vật phẩm trong túi của bạn đã bị hủy.";

    /// <summary>Gets or sets what a player is told who can't pay the price.</summary>
    public LocalizedString NotEnoughMoneyMessage { get; set; } = "You don't have enough Zen for this command.||vi=Bạn không đủ Zen để dùng lệnh này.";
}
