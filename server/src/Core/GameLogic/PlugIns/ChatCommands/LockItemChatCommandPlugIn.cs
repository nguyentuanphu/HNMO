// <copyright file="LockItemChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/lockitem &lt;slot&gt;</c> to lock an inventory item.</summary>
[Guid("4A1B2C3D-5E6F-4789-A012-3B4C5D6E7F03")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LockItemChatCommandPlugIn_Name), Description = nameof(PlugInResources.LockItemChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(LockItemChatCommandArgs))]
public class LockItemChatCommandPlugIn : ChatCommandPlugInBase<LockItemChatCommandArgs>
{
    private const string Command = "/lockitem";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, LockItemChatCommandArgs arguments)
    {
        if (AccountSafetyPlugIn.Find(player.GameContext) is not { } plugIn || player.Inventory is null)
        {
            player.ShowMessage(() => player.GetText("Item lock is not available.", "Khóa vật phẩm hiện không khả dụng."));
            return;
        }

        var item = player.Inventory.GetItem(arguments.Slot);
        if (item is null)
        {
            player.ShowMessage(() => player.GetText("No item in that slot.", "Không có vật phẩm ở ô đó."));
            return;
        }

        plugIn.TryLockItem(player, "inventory", arguments.Slot, item.Definition?.Name.ToString() ?? "Item", out var msg);
        player.ShowMessage(() => msg);
        await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
    }
}

/// <summary>Arguments for <see cref="LockItemChatCommandPlugIn"/> and <see cref="UnlockItemChatCommandPlugIn"/>.</summary>
public class LockItemChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the inventory slot.</summary>
    [Argument("slot")]
    public byte Slot { get; set; }

    /// <summary>Gets or sets the optional 4-digit PIN.</summary>
    [Argument("pin", false)]
    public string? Pin { get; set; }
}
