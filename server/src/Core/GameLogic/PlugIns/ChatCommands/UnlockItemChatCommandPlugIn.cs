// <copyright file="UnlockItemChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/unlockitem &lt;slot&gt; &lt;pin&gt;</c> to unlock an inventory item.</summary>
[Guid("4A1B2C3D-5E6F-4789-A012-3B4C5D6E7F04")]
[PlugIn]
[Display(Name = nameof(PlugInResources.UnlockItemChatCommandPlugIn_Name), Description = nameof(PlugInResources.UnlockItemChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(LockItemChatCommandArgs))]
public class UnlockItemChatCommandPlugIn : ChatCommandPlugInBase<LockItemChatCommandArgs>
{
    private const string Command = "/unlockitem";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, LockItemChatCommandArgs arguments)
    {
        if (AccountSafetyPlugIn.Find(player.GameContext) is not { } plugIn)
        {
            player.ShowMessage(() => player.GetText("Item lock is not available.", "Khóa vật phẩm hiện không khả dụng."));
            return;
        }

        plugIn.TryUnlockItem(player, "inventory", arguments.Slot, arguments.Pin?.Trim() ?? string.Empty, out var msg);
        player.ShowMessage(() => msg);
        await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
    }
}
