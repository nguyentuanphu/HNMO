// <copyright file="ShopPriceChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.PlayerShop;

/// <summary>Sets a price in the own store in any possible currency, or lists the prices.</summary>
/// <remarks>The places are counted from 1; 0 lists the prices, too. A price of 0 removes it, and one without a currency is in money.</remarks>
[Guid("A5A3B2CE-7D58-43D6-81F3-804F078F0990")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ShopPriceChatCommandPlugIn_Name), Description = nameof(PlugInResources.ShopPriceChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(ShopPriceChatCommandArgs))]
public class ShopPriceChatCommandPlugIn : ChatCommandPlugInBase<ShopPriceChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/shopprice";

    private readonly SetItemPriceAction _action = new();

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, ShopPriceChatCommandArgs arguments)
    {
        if (arguments.Slot is not { } place || place == 0)
        {
            ShowPrices(player);
            return;
        }

        if (arguments.Amount is not { } amount || amount < 0)
        {
            this.ShowUsage(player);
            return;
        }

        ShopPrice? price = null;
        if (amount > 0)
        {
            var currencies = ShopPrices.GetCurrencies(player.GameContext);
            var index = arguments.Currency is null ? 0 : currencies.ToList().FindIndex(x => x.Aliases.Contains(arguments.Currency, StringComparer.OrdinalIgnoreCase));
            if (index < 0)
            {
                Show(player, () => PlayerMessage.PlayerShopUnknownCurrency, arguments.Currency, string.Join(", ", currencies.Select(x => x.Aliases[0])));
                return;
            }

            price = currencies[index].Price with { Amount = amount };
        }

        var layout = StorageLayout.PersonalShop;
        if (place < 1 || place > layout.SlotCount)
        {
            Show(player, () => PlayerMessage.PlayerShopPriceItemNotFound, place);
            return;
        }

        var slot = (byte)(layout.FirstSlot + place - 1);
        var item = player.ShopStorage?.GetItem(slot);
        switch (await this._action.TrySetPriceAsync(player, slot, price).ConfigureAwait(false))
        {
            case ItemPriceResult.Success when price is { } set:
                player.ShowMessage(() => Format(PlayerMessage.PlayerShopPriceSet, GetName(item), set.Amount, ShopPrices.GetCurrencyName(set)));
                break;
            case ItemPriceResult.Success:
                player.ShowMessage(() => Format(PlayerMessage.PlayerShopPriceRemoved, GetName(item)));
                break;
            case ItemPriceResult.ItemNotFound:
                Show(player, () => PlayerMessage.PlayerShopPriceItemNotFound, place);
                break;
            case ItemPriceResult.CharacterLevelTooLow:
                player.ShowMessage(() => PlayerMessage.PlayerShopPriceLevelTooLow);
                break;
            case ItemPriceResult.ItemIsBlocked:
                player.ShowMessage(() => player.GetText("The price of this item can't be changed now.", "Hiện không thể đổi giá vật phẩm này."));
                break;
            default:
                // The player already knows why.
                break;
        }
    }

    private static string? GetName(Item? item) => item?.Definition?.Name.ToString();

    private static string Format(string format, params object?[] values) => string.Format(System.Globalization.CultureInfo.InvariantCulture, format, values);

    private static void ShowPrices(Player player)
    {
        var items = player.ShopStorage?.Items.OrderBy(x => x.ItemSlot).ToList() ?? [];
        if (items.Count == 0)
        {
            player.ShowMessage(() => PlayerMessage.PlayerShopIsEmpty);
        }

        foreach (var item in items)
        {
            var place = item.ItemSlot - StorageLayout.PersonalShop.FirstSlot + 1;
            player.ShowMessage(() => ShopPrice.Of(item) is { } price
                ? Format(PlayerMessage.PlayerShopPriceListEntry, place, GetName(item), price.Amount, ShopPrices.GetCurrencyName(price))
                : Format(PlayerMessage.PlayerShopPriceListEntryWithoutPrice, place, GetName(item)));
        }
    }

    private void ShowUsage(Player player) => Show(player, () => PlayerMessage.PlayerShopPriceCommandUsage, this.GetUsage());
}
