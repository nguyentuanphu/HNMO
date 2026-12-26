// <copyright file="ItemPriceSetResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether an item of the own shop has its price.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemPriceSetResponsePlugIn_Name), Description = nameof(PlugInResources.ItemPriceSetResponsePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F83DAF12-28CB-47BC-BB23-7F8EBA21C97C")]
public class ItemPriceSetResponsePlugIn(RemotePlayer player) : IItemPriceSetResponsePlugIn
{
    /// <inheritdoc />
    public ValueTask ItemPriceSetResponseAsync(byte itemSlot, ItemPriceResult result)
        => player.Connection.SendPlayerShopSetItemPriceResponseAsync(itemSlot, result.ToClient(PlayerShopSetItemPriceResponse.ItemPriceSetResult.Failed));
}
