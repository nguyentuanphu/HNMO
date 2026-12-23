// <copyright file="SetTradeMoneyPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Trade;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Trade;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the money which the other player offers.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Guid("CA421B33-4AC2-4496-A8A3-11B740CDED8C")]
public class SetTradeMoneyPlugIn(RemotePlayer player) : ISetTradeMoneyPlugIn
{
    /// <inheritdoc />
    public ValueTask SetTradeMoneyAsync(uint moneyAmount) => player.Connection.SendTradeMoneyUpdateAsync(moneyAmount);
}
