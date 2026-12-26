// <copyright file="RequestedTradeMoneyHasBeenSetPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Trade;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that the offered money was accepted.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.RequestedTradeMoneyHasBeenSetPlugIn_Name), Description = nameof(PlugInResources.RequestedTradeMoneyHasBeenSetPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D07BC23A-E4EC-462B-96D6-B2DA739664D0")]
public class RequestedTradeMoneyHasBeenSetPlugIn(RemotePlayer player) : IRequestedTradeMoneyHasBeenSetPlugIn
{
    /// <inheritdoc />
    public ValueTask RequestedTradeMoneyHasBeenSetAsync() => player.Connection.SendTradeMoneySetResponseAsync();
}
