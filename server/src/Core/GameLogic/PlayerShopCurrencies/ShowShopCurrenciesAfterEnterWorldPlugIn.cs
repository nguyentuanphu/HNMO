// <copyright file="ShowShopCurrenciesAfterEnterWorldPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.PlayerShop;

/// <summary>Tells the client of a player who comes into the world with what prices can be paid.</summary>
[Guid("C9DF78E0-AC93-42A0-AD0C-2A83165A6522")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowShopCurrenciesAfterEnterWorldPlugIn_Name), Description = nameof(PlugInResources.ShowShopCurrenciesAfterEnterWorldPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ShowShopCurrenciesAfterEnterWorldPlugIn : IPlayerStateChangedPlugIn
{
    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState == PlayerState.CharacterSelection && currentState == PlayerState.EnteredWorld && ShopPrices.GetSettings(player.GameContext) is { } settings)
        {
            await player.InvokeViewPlugInAsync<IShowShopCurrenciesPlugIn>(x => x.ShowShopCurrenciesAsync([.. settings.PriceItems], ShopPrices.GetCoins(settings))).ConfigureAwait(false);
        }
    }
}
