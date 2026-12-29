// <copyright file="CashShopVersionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;

/// <summary>Tells the client which versions of the shop data are current, when a character comes into the world.</summary>
/// <remarks>Nothing is told in the Arena, where the shop can't be used anyway.</remarks>
[Guid("F93615F5-7924-4CA3-833F-A9040991C4B2")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopVersionPlugIn_Name), Description = nameof(PlugInResources.CashShopVersionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CashShopVersionPlugIn : IPlayerStateChangedPlugIn
{
    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        var context = player.GameContext;
        if (previousState == PlayerState.CharacterSelection
            && currentState == PlayerState.EnteredWorld
            && Seasons.SeasonRegistry.Get(context.Realm).SupportsCashShop
            && CashShopFeaturePlugIn.GetSettings(context) is not null
            && context.Configuration.CashShopConfiguration is { } shop)
        {
            player.Show<ICashShopViewPlugIn>(x => x.ShowVersionsAsync(shop));
        }

        return default;
    }
}
