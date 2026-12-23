// <copyright file="WarpAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Brings a player to a place of the warp list.</summary>
public class WarpAction
{
    /// <summary>Pays the price and goes to the place, if the player may.</summary>
    /// <param name="player">The player.</param>
    /// <param name="warpInfo">The entry of the list.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the money comes back if there is no free tile.</remarks>
    public async ValueTask WarpToAsync(Player player, WarpInfo warpInfo)
    {
        if (warpInfo.Gate is not { Map: { } map } gate
            || player.SelectedCharacter is null
            || await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Warp).ConfigureAwait(false))
        {
            return;
        }

        var refusal = player.GameContext.WarpRules.GetRefusal(player, map);
        if (refusal is null)
        {
            var args = new WarpGateEnteringArgs(player, gate);
            if (player.GameContext.PlugInManager.GetPlugInPoint<IWarpGateEnteringPlugIn>() is { } plugIn)
            {
                await plugIn.WarpGateEnteringAsync(args).ConfigureAwait(false);
            }

            if (args.Cancel)
            {
                return;
            }

            refusal = player.GetLevelRefusal(warpInfo.LevelRequirement);
        }

        if (refusal is not null)
        {
            player.ShowMessage(refusal);
            return;
        }

        // Unconfirmed: a negative price costs nothing.
        var price = Math.Max(0, WarpCosts.GetPrice(warpInfo.Costs, player.IsOutlaw, player.GameContext.WarpRules.IsBattleZone(map)));
        if (price > int.MaxValue || !player.TryRemoveMoney((int)price))
        {
            player.ShowMessage(string.Format(CultureInfo.InvariantCulture, PlayerMessage.NotEnoughMoneyToProceed, price));
            return;
        }

        if (!await player.WarpToAsync(gate).ConfigureAwait(false))
        {
            player.TryRemoveMoney(-(int)price);
        }
    }
}
