// <copyright file="ItemChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Puts a new item into the bag of a game master.</summary>
/// <remarks>Unconfirmed: the text if there is no room.</remarks>
[Guid("ABFE2440-E765-4F17-A588-BD9AE3799887")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemChatCommandPlugIn_Name), Description = nameof(PlugInResources.ItemChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(ItemChatCommandArgs))]
public class ItemChatCommandPlugIn : ChatCommandPlugInBase<ItemChatCommandArgs>
{
    private const string Command = "/item";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, ItemChatCommandArgs arguments)
    {
        if (GameMasterItems.Create(player, arguments) is not { } item)
        {
            return;
        }

        // An item without room must not count for the limits of the rules.
        if (player.Inventory?.CheckInvSpace(item) is null)
        {
            this.ShowNoRoom(player);
            return;
        }

        if (!await player.GameContext.ChatRules.MayCreateItemAsync(player, item, arguments.Reason).ConfigureAwait(false))
        {
            return;
        }

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (await GameMasterActions.TryKeepAsync(player, item).ConfigureAwait(false) is not { } stored)
            {
                this.ShowNoRoom(player);
                return;
            }

            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(stored));
            ItemExpirySender.QueueItemExpiry(player, stored);
            await player.GameContext.ChatRules.NoteCreatedItemAsync(player, stored, arguments.Reason).ConfigureAwait(false);
            ActivityLogEmitter.EmitAdminNotice(player, this.Key, player.Account?.LoginName, player.SelectedCharacter?.Name, ActivityLogEmitter.TrySnapshot(stored), details: string.IsNullOrWhiteSpace(arguments.Reason) ? null : arguments.Reason);
            var description = item.ToString();
            Show(player, () => PlayerMessage.ItemCreatedResult, this.Key, description[(description.IndexOf(':', StringComparison.Ordinal) + 2)..]);
        }).ConfigureAwait(false);
    }

    private void ShowNoRoom(Player player)
        => player.ShowMessage(() => player.GetText(
            $"{this.Key}: the bag has no room for this item, so nothing was made. Free space first.",
            $"{this.Key}: hành trang không còn chỗ cho vật phẩm này nên chưa tạo gì cả. Hãy dọn chỗ trước."));
}
