// <copyright file="CloseStoreAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.PlayerStore;

using HNMO.GameLogic.Views.PlayerShop;

/// <summary>Closes the own store.</summary>
/// <remarks>Unconfirmed: nothing is shown if it isn't open.</remarks>
public class CloseStoreAction
{
    /// <summary>Closes the store. A purchase which is just running ends before.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask CloseStoreAsync(Player player)
    {
        if (await player.RunPersistenceExclusiveAsync(() => ValueTask.FromResult(TryClose(player))).ConfigureAwait(false))
        {
            await player.ForEachWorldObserverAsync<IPlayerShopClosedPlugIn>(x => x.PlayerShopClosedAsync(player), true).ConfigureAwait(false);
        }
    }

    private static bool TryClose(Player player)
    {
        if (player is not { SelectedCharacter: { } character, ShopStorage: { StoreOpen: true } store })
        {
            return false;
        }

        store.StoreOpen = false;
        character.IsStoreOpened = false;
        return true;
    }
}
