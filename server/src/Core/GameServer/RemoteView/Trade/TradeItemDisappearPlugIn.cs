// <copyright file="TradeItemDisappearPlugIn.cs" company="HNMO">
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

/// <summary>Shows that the other player has taken an item back.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.TradeItemDisappearPlugIn_Name), Description = nameof(PlugInResources.TradeItemDisappearPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5AC9569B-3C5A-468E-BF48-1E67F81281C5")]
public class TradeItemDisappearPlugIn(RemotePlayer player) : ITradeItemDisappearPlugIn
{
    /// <inheritdoc />
    public ValueTask TradeItemDisappearAsync(byte fromSlot, Item item) => player.Connection.SendTradeItemRemovedAsync(fromSlot);
}
