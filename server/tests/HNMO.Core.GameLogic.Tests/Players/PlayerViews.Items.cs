// <copyright file="PlayerViews.Items.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameLogic.Views.Vault;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <content>The views of items and of the dialogs with NPCs.</content>
internal sealed partial class PlayerViews : IItemMovedPlugIn, IItemMoveFailedPlugIn, IItemRemovedPlugIn, IAppearanceChangedPlugIn,
    ITradeItemAppearPlugIn, ITradeItemDisappearPlugIn, IOpenNpcWindowPlugIn, IShowMerchantStoreItemListPlugIn, INpcDialogClosedPlugIn,
    IShowVaultPlugIn, ILegacyQuestStateDialogPlugIn, IShowGuildMasterDialogPlugIn, IItemPickUpFailedPlugIn, IItemAppearPlugIn, IItemDropResultPlugIn, IShowItemDropEffectPlugIn,
    IBuyNpcItemFailedPlugIn, INpcItemBoughtPlugIn, IItemSoldToNpcPlugIn, IPeriodItemInfoPlugIn
{
    /// <inheritdoc />
    public ValueTask BuyNpcItemFailedAsync() => this.Write("not bought");

    /// <inheritdoc />
    public ValueTask NpcItemBoughtAsync(Item newItem) => this.Write($"bought {newItem.ItemSlot} x{newItem.Durability}");

    /// <inheritdoc />
    public ValueTask ItemSoldToNpcAsync(bool success) => this.Write($"sold {success}");

    /// <inheritdoc />
    public ValueTask ShowEffectAsync(ItemDropEffect effect, Point targetCoordinates) => this.Write($"effect {effect} {targetCoordinates.X}/{targetCoordinates.Y}");

    /// <inheritdoc />
    public ValueTask ItemPickUpFailedAsync(ItemPickFailReason reason) => this.Write($"pick up failed {reason}");

    /// <inheritdoc />
    public ValueTask ItemAppearAsync(Item newItem) => this.Write($"new {newItem.ItemSlot} x{newItem.Durability}");

    /// <inheritdoc />
    public ValueTask SendPeriodItemInfoAsync(ushort itemSlot, uint expirationUnixSeconds) => this.Write($"period {itemSlot} {expirationUnixSeconds}");

    /// <inheritdoc />
    public ValueTask ItemDropResultAsync(byte slot, bool success) => this.Write($"dropped {slot} {success}");

    /// <inheritdoc />
    public ValueTask ItemMovedAsync(Item item, byte toSlot, Storages storage) => this.Write($"moved to {storage} {toSlot}");

    /// <inheritdoc />
    public ValueTask ItemMoveFailedAsync(Item? item) => this.Write(item is null ? "not moved, nothing there" : "not moved");

    /// <inheritdoc />
    public ValueTask RemoveItemAsync(byte inventorySlot) => this.Write($"removed {inventorySlot}");

    /// <inheritdoc />
    public ValueTask AppearanceChangedAsync(Player changedPlayer, Item changedItem, byte itemSlot, bool isEquipped)
        => this.Write($"{this.NameOf(changedPlayer)} {(isEquipped ? "wears" : "takes off")} {changedItem.Definition!.Name} {itemSlot}");

    /// <inheritdoc />
    public ValueTask TradeItemAppearAsync(byte toSlot, Item item) => this.LogTrade($"item {toSlot} x{item.Durability}");

    /// <inheritdoc />
    public ValueTask TradeItemDisappearAsync(byte fromSlot, Item item) => this.LogTrade($"no item {fromSlot}");

    /// <inheritdoc />
    public ValueTask OpenNpcWindowAsync(NpcWindow window) => this.Write($"window {window}");

    /// <inheritdoc />
    public ValueTask ShowMerchantStoreItemListAsync(ICollection<Item> storeItems, StoreKind storeKind) => this.Write($"store {storeKind} {storeItems.Count}");

    /// <inheritdoc />
    public ValueTask DialogClosedAsync(MonsterDefinition npc) => this.Write($"closed {npc.Number}");

    /// <inheritdoc />
    public ValueTask ShowVaultAsync() => this.Write("vault");

    /// <inheritdoc />
    public ValueTask ShowAsync() => this.Write("legacy quest");

    /// <inheritdoc />
    public ValueTask ShowGuildMasterDialogAsync() => this.Write("guild master");
}
