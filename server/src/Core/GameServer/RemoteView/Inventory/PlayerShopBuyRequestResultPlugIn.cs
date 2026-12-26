// <copyright file="PlayerShopBuyRequestResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether the player has bought an item of another player.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: a missing currency is sent as 10, which has no name in the packet, and without an item its slot and its bytes are 0.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopBuyRequestResultPlugIn_Name), Description = nameof(PlugInResources.PlayerShopBuyRequestResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3B2498F2-3AE8-4700-8A61-1FFE49822CAF")]
public class PlayerShopBuyRequestResultPlugIn(RemotePlayer player) : IPlayerShopBuyRequestResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowResultAsync(IIdentifiable? seller, ItemBuyResult result, Item? item) => player.Connection.SendPlayerShopBuyResultAsync(
        (PlayerShopBuyResult.ResultKind)result,
        seller.GetId(player),
        item is null ? default : player.ItemSerializer.GetData(item),
        item?.ItemSlot ?? 0);
}
