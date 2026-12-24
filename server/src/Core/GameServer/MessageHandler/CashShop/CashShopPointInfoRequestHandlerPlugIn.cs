// <copyright file="CashShopPointInfoRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CashShop;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks for the coins.</summary>
[PlugIn]
[Guid("B287730A-7743-43EE-82CD-9EC468BF65F2")]
[BelongsToGroup(CashShopGroupHandlerPlugIn.GroupKey)]
public class CashShopPointInfoRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly CashShopActions _actions = new();

    /// <inheritdoc />
    public override byte Key => CashShopPointInfoRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CashShopPointInfoRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._actions.ShowPointsAsync(player);
}
