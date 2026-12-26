// <copyright file="PlayerShopBuyRequestResultExtendedPlugIn.cs" company="HNMO">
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

/// <summary>Shows an extended client whether it has bought an item of another player.</summary>
/// <param name="player">The player.</param>
/// <remarks>
/// PARITY-QUIRK-01: The bytes which the item doesn't need are sent as zeros.
/// Unconfirmed: without an item its slot and its bytes are 0.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopBuyRequestResultExtendedPlugIn_Name), Description = nameof(PlugInResources.PlayerShopBuyRequestResultExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("83C89473-5977-4E08-82CF-94BC68C50676")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class PlayerShopBuyRequestResultExtendedPlugIn(RemotePlayer player) : IPlayerShopBuyRequestResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowResultAsync(IIdentifiable? seller, ItemBuyResult result, Item? item)
    {
        var data = player.ItemSerializer.GetPaddedData(item);
        return player.Connection.SendPacketAsync(PlayerShopBuyResultExtendedRef.GetRequiredSize(data.Length), bytes =>
        {
            var packet = new PlayerShopBuyResultExtendedRef(bytes)
            {
                SellerId = seller.GetId(player),
                Result = (PlayerShopBuyResultExtended.ResultKind)result,
                ItemSlot = item?.ItemSlot ?? 0,
            };
            data.Span.CopyTo(packet.ItemData);
        });
    }
}
