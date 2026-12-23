// <copyright file="PlayerViews.Stores.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameLogic.Views.Vault;

/// <content>The views of personal stores and of the vault.</content>
internal sealed partial class PlayerViews : IItemPriceSetResponsePlugIn, IPlayerShopBuyRequestResultPlugIn, IPlayerShopClosedPlugIn, IPlayerShopOpenedPlugIn,
    IShowShopItemListPlugIn, IShowShopsOfPlayersPlugIn, IItemSoldByPlayerShopPlugIn, IUpdateVaultStatePlugIn, IShowVaultLockChangeResponse
{
    /// <inheritdoc />
    public ValueTask ItemPriceSetResponseAsync(byte itemSlot, ItemPriceResult result) => this.Write($"price {itemSlot} {result}");

    /// <inheritdoc />
    public ValueTask ShowResultAsync(IIdentifiable? seller, ItemBuyResult result, Item? item) => this.Write($"bought from {this.PlayerName(seller as Player)} {result} {item?.ItemSlot}".TrimEnd());

    /// <inheritdoc />
    public ValueTask PlayerShopClosedAsync(Player playerWithClosedShop) => this.Write($"store of {this.PlayerName(playerWithClosedShop)} closed");

    /// <inheritdoc />
    public ValueTask PlayerShopOpenedAsync(Player player) => this.Write($"store of {this.PlayerName(player)} open: {player.SelectedCharacter!.StoreName}");

    /// <inheritdoc />
    public ValueTask PlayerShopOpenFailedAsync() => this.Write("store not opened");

    /// <inheritdoc />
    public ValueTask ShowShopItemListAsync(Player requestedPlayer, bool isUpdate) => this.Write($"items of {this.PlayerName(requestedPlayer)} {requestedPlayer.ShopStorage!.Items.Count}{(isUpdate ? " update" : null)}");

    /// <inheritdoc />
    public ValueTask ShowShopsOfPlayersAsync(ICollection<Player> playersWithShop) => this.Write($"stores {string.Join(' ', playersWithShop.Select(x => x.Name))}");

    /// <inheritdoc />
    public ValueTask ItemSoldByPlayerShopAsync(byte slot, Player buyer) => this.Write($"store sold {slot} to {this.PlayerName(buyer)}");

    /// <inheritdoc />
    public ValueTask UpdateStateAsync() => this.Write($"vault locked {this.Player.IsVaultLocked}");

    /// <inheritdoc />
    public ValueTask ShowResponseAsync(VaultLockChangeResult result) => this.Write($"vault {result}");

    private string? PlayerName(Player? player) => player == this.Player ? "me" : player?.Name;
}
