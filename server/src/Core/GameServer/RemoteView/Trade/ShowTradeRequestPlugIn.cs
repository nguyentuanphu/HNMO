// <copyright file="ShowTradeRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Trade;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows who wants to trade.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowTradeRequestPlugIn_Name), Description = nameof(PlugInResources.ShowTradeRequestPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2E6E8C0E-8220-46E3-931A-630D596178CA")]
public class ShowTradeRequestPlugIn(RemotePlayer player) : IShowTradeRequestPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowTradeRequestAsync(ITrader requester) => player.Connection.SendTradeRequestAsync(requester.Name);
}
