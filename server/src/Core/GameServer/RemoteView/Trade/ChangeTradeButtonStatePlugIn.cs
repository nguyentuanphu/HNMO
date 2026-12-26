// <copyright file="ChangeTradeButtonStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Trade;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the button of the other player.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChangeTradeButtonStatePlugIn_Name), Description = nameof(PlugInResources.ChangeTradeButtonStatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D33144A1-634A-4C7A-9ADD-2086C3B9B0EA")]
public class ChangeTradeButtonStatePlugIn(RemotePlayer player) : IChangeTradeButtonStatePlugIn
{
    /// <inheritdoc />
    public ValueTask ChangeTradeButtonStateAsync(TradeButtonState state)
        => player.Connection.SendTradeButtonStateChangedAsync(state.ToClient(TradeButtonStateChanged.TradeButtonState.Unchecked));
}
