// <copyright file="OpenStoreAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.PlayerStore;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.PlayerShop;

/// <summary>Opens the own store.</summary>
/// <remarks>
/// Unconfirmed: every refusal is answered with the same view, the text for a currency comes after it, and a store which is open can get
/// another name.
/// </remarks>
public class OpenStoreAction
{
    /// <summary>Opens the store.</summary>
    /// <param name="player">The player.</param>
    /// <param name="storeName">The name of the store.</param>
    /// <returns>The task.</returns>
    public async ValueTask OpenStoreAsync(Player player, string storeName)
    {
        void ShowFailure() => player.Show<IPlayerShopOpenedPlugIn>(x => x.PlayerShopOpenFailedAsync());
        if (await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Store, ShowFailure).ConfigureAwait(false))
        {
            return;
        }

        var isOpen = await player.RunPersistenceExclusiveAsync(() => ValueTask.FromResult(TryOpen(player, storeName, ShowFailure))).ConfigureAwait(false);
        if (isOpen)
        {
            await player.ForEachWorldObserverAsync<IPlayerShopOpenedPlugIn>(x => x.PlayerShopOpenedAsync(player), true).ConfigureAwait(false);
        }
    }

    /// <summary>Opens the store again after the character has come into the world, if it was open before.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isStoreOpeningAfterEnterSupported">Whether the client can show that.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: if it isn't possible, the store counts as closed from then on.</remarks>
    public async ValueTask RestoreAfterEnterWorldAsync(Player player, bool isStoreOpeningAfterEnterSupported)
    {
        if (player.SelectedCharacter is not { IsStoreOpened: true } character)
        {
            return;
        }

        if (isStoreOpeningAfterEnterSupported && !string.IsNullOrWhiteSpace(character.StoreName))
        {
            await this.OpenStoreAsync(player, character.StoreName).ConfigureAwait(false);
        }

        await player.RunPersistenceExclusiveAsync(() =>
        {
            character.IsStoreOpened = player.ShopStorage is { StoreOpen: true };
            return default;
        }).ConfigureAwait(false);
    }

    private static bool TryOpen(Player player, string storeName, Action showFailure)
    {
        if (player is not { SelectedCharacter: { } character, ShopStorage: { } store, Attributes: { } attributes })
        {
            return false;
        }

        // Whoever trades, talks to an NPC, is dead or is in a duel can't open it.
        var isBusy = player.PlayerState.CurrentState != PlayerState.EnteredWorld || !player.IsAlive || player.HasOfferedItems || player.DuelRoom is not null;
        var items = store.Items;
        if (items.Any(i => AntiDupe.DuplicateItemDetector.IsItemFrozen(player, i)))
        {
            showFailure();
            player.ShowMessage(() => player.GetText(AntiDupe.DuplicateItemDetector.FrozenMessageEn, AntiDupe.DuplicateItemDetector.FrozenMessageVi));
            return false;
        }

        var result = isBusy
            ? StoreOpeningResult.Refused
            : StoreOpening.Check((int)attributes[Stats.Level], [.. items.Select(x => new StoreItem(x.StorePrice is not null, HasHarmonyOption(x), ShopPrice.Of(x) is not { } price || ShopPrices.IsAllowed(player.GameContext, price)))]);
        if (result == StoreOpeningResult.Allowed)
        {
            (character.StoreName, character.IsStoreOpened, store.StoreOpen) = (storeName, true, true);
            return true;
        }

        showFailure();
        if (result == StoreOpeningResult.CurrencyNotAllowed)
        {
            var refused = items.Select(ShopPrice.Of).OfType<ShopPrice>().First(x => !ShopPrices.IsAllowed(player.GameContext, x));
            player.ShowMessage(() => ShopPrices.GetRefusal(refused));
        }
        else if (!isBusy && result == StoreOpeningResult.Refused)
        {
            if ((int)attributes[Stats.Level] < StoreOpening.MinimumLevel)
            {
                player.ShowMessage(() => PlayerMessage.PersonalStoreMinimumLevel);
            }
            else if (items.Any(x => x.StorePrice is null))
            {
                player.ShowMessage(() => PlayerMessage.PersonalStoreItemNotPriced);
            }
            else if (items.Any(HasHarmonyOption))
            {
                player.ShowMessage(() => PlayerMessage.PersonalStoreHarmonyNotAllowed);
            }
        }

        return false;
    }

    private static bool HasHarmonyOption(Item item) => item.ItemOptions.Any(x => x.ItemOption.GetKind() == ItemOptionKind.Harmony);
}
