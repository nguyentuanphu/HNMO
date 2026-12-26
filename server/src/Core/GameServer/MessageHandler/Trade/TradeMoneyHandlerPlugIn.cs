// <copyright file="TradeMoneyHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Offers money.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TradeMoneyHandlerPlugIn_Name), Description = nameof(PlugInResources.TradeMoneyHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3C18F0CA-4AD8-4E07-A111-0ACBE81256CA")]
public class TradeMoneyHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly TradeMoneyAction _action = new();

    /// <inheritdoc />
    public override byte Key => SetTradeMoney.Code;

    /// <inheritdoc />
    protected override int MinimumLength => SetTradeMoney.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.TradeMoneyAsync(player, ((SetTradeMoney)packet).Amount);
}
