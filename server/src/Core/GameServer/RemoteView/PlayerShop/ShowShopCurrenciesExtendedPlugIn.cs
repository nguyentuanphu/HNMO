// <copyright file="ShowShopCurrenciesExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.PlayerShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows an extended client what items of shops can be paid with.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowShopCurrenciesExtendedPlugIn_Name), Description = nameof(PlugInResources.ShowShopCurrenciesExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("ED74E1F8-85EC-42E8-BC03-07CB7221E767")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ShowShopCurrenciesExtendedPlugIn(RemotePlayer player) : IShowShopCurrenciesPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowShopCurrenciesAsync(IReadOnlyCollection<ItemDefinition> priceItems, IReadOnlyCollection<CashShopCoinType> coinTypes)
    {
        List<ushort> types = [.. priceItems.Select(PlayerShopPriceEncoding.GetPriceItemType), .. coinTypes.Select(PlayerShopPriceEncoding.GetPriceItemType)];
        return player.Connection.SendPacketAsync(PlayerShopPriceTypesExtendedRef.GetRequiredSize(types.Count), bytes =>
        {
            var packet = new PlayerShopPriceTypesExtendedRef(bytes) { Count = (byte)types.Count };
            for (var i = 0; i < types.Count; i++)
            {
                var entry = packet[i];
                entry.PriceItemType = types[i];
            }
        });
    }
}
