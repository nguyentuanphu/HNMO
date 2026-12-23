// <copyright file="TradeMoneyAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Trade;

/// <summary>Changes the money which a player offers.</summary>
public class TradeMoneyAction
{
    /// <summary>Changes the offer. Then both have to agree again.</summary>
    /// <param name="player">The player.</param>
    /// <param name="moneyAmount">The whole offer.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: nothing is shown if the player doesn't have so much, or if it's more than anybody can have.</remarks>
    public ValueTask TradeMoneyAsync(Player player, uint moneyAmount) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.TradingPartner is not Player partner
            || (player.PlayerState.CurrentState != PlayerState.TradeOpened && player.PlayerState.CurrentState != PlayerState.TradeButtonPressed)
            || !player.TryChangeOffer(moneyAmount))
        {
            return;
        }

        await BaseTradeAction.ResetAgreementAsync(player, partner).ConfigureAwait(false);
        player.Show<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync());
        player.Show<IRequestedTradeMoneyHasBeenSetPlugIn>(x => x.RequestedTradeMoneyHasBeenSetAsync());
        partner.Show<ISetTradeMoneyPlugIn>(x => x.SetTradeMoneyAsync(moneyAmount));
    });
}
