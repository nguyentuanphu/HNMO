// <copyright file="TradeItemAppearPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Trade;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows an item which the other player offers.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.TradeItemAppearPlugIn_Name), Description = nameof(PlugInResources.TradeItemAppearPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("560D18E7-7D36-47BF-9298-8017454FA7BF")]
public class TradeItemAppearPlugIn(RemotePlayer player) : ITradeItemAppearPlugIn
{
    /// <inheritdoc />
    public ValueTask TradeItemAppearAsync(byte toSlot, Item item)
    {
        var data = player.ItemSerializer.GetData(item);
        return player.Connection.SendPacketAsync(TradeItemAddedRef.GetRequiredSize(data.Length), packet => data.Span.CopyTo(new TradeItemAddedRef(packet) { ToSlot = toSlot }.ItemData));
    }
}
