// <copyright file="StoreItemListRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.PlayerStore;

using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.PlayerShop;

/// <summary>Looks at the store of another player.</summary>
public class StoreItemListRequestAction
{
    /// <summary>Shows the items.</summary>
    /// <param name="player">The player who looks.</param>
    /// <param name="requestedPlayer">The player with the store.</param>
    /// <returns>The task.</returns>
    public async ValueTask RequestStoreItemListAsync(Player player, Player requestedPlayer)
    {
        if (await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Store).ConfigureAwait(false))
        {
            return;
        }

        if (requestedPlayer.ShopStorage is not { StoreOpen: true })
        {
            player.ShowMessage(PlayerMessage.PlayerStoreNotOpen);
            return;
        }

        await player.InvokeViewPlugInAsync<IShowShopItemListPlugIn>(x => x.ShowShopItemListAsync(requestedPlayer, false)).ConfigureAwait(false);
    }
}
