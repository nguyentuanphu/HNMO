// <copyright file="ItemSoldByPlayerShopPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the seller who has bought an item of its shop.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Guid("9594F5DB-53B3-491F-A99C-11554C077942")]
public class ItemSoldByPlayerShopPlugIn(RemotePlayer player) : IItemSoldByPlayerShopPlugIn
{
    /// <inheritdoc />
    public ValueTask ItemSoldByPlayerShopAsync(byte slot, Player buyer) => player.Connection.SendPlayerShopItemSoldToPlayerAsync(slot, buyer.Name);
}
