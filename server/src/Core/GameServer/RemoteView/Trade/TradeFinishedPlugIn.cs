// <copyright file="TradeFinishedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Trade;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows how a trade has ended, and then the inventory.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the inventory is shown after every result.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.TradeFinishedPlugIn_Name), Description = nameof(PlugInResources.TradeFinishedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("EC11FE95-31C6-4A2E-942D-4D10A84830C1")]
public class TradeFinishedPlugIn(RemotePlayer player) : ITradeFinishedPlugIn
{
    /// <inheritdoc />
    public async ValueTask TradeFinishedAsync(TradeResult tradeResult)
    {
        await player.Connection.SendTradeFinishedAsync(tradeResult.ToClient(TradeFinished.TradeResult.Cancelled)).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(x => x.UpdateInventoryListAsync()).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync()).ConfigureAwait(false);
    }
}
