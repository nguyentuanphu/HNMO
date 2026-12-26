// <copyright file="TradeCancelHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Trade;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Ends a trade.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TradeCancelHandlerPlugIn_Name), Description = nameof(PlugInResources.TradeCancelHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("13C7BA03-0EC2-4F41-BC0A-30FB9A035240")]
public class TradeCancelHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly TradeCancelAction _action = new();

    /// <inheritdoc />
    public override byte Key => TradeCancel.Code;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.CancelTradeAsync(player);
}
