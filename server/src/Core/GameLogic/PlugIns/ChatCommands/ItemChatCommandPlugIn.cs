// <copyright file="ItemChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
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
            if (await TryKeepAsync(player, item).ConfigureAwait(false) is not { } stored)
            {
                this.ShowNoRoom(player);
                return;
            }

            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(stored));
            await player.GameContext.ChatRules.NoteCreatedItemAsync(player, stored, arguments.Reason).ConfigureAwait(false);
            var description = item.ToString();
            Show(player, () => PlayerMessage.ItemCreatedResult, this.Key, description[(description.IndexOf(':', StringComparison.Ordinal) + 2)..]);
        }).ConfigureAwait(false);
    }

    /// <summary>Stores an item. Nothing stays behind if its place was taken meanwhile.</summary>
    private static async ValueTask<Item?> TryKeepAsync(Player player, TemporaryItem values)
    {
        if (player.Inventory is not { } inventory || inventory.CheckInvSpace(values) is null)
        {
            return null;
        }

        var item = player.CreateStoredItem(values);
        if (await inventory.AddItemAsync(item).ConfigureAwait(false))
        {
            return item;
        }

        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        return null;
    }

    private void ShowNoRoom(Player player)
        => player.ShowMessage(() => player.GetText(
            $"{this.Key}: the bag has no room for this item, so nothing was made. Free space first.",
            $"{this.Key}: hành trang không còn chỗ cho vật phẩm này nên chưa tạo gì cả. Hãy dọn chỗ trước."));
}
