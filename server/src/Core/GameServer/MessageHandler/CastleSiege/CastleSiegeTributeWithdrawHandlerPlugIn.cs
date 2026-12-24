// <copyright file="CastleSiegeTributeWithdrawHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Takes money out of the treasury.</summary>
[PlugIn]
[Guid("79B23122-5450-4CEB-AA6F-9FD879BCCB0C")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeTributeWithdrawHandlerPlugIn : CastleSiegeSeniorPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeTaxMoneyWithdraw.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeTaxMoneyWithdraw.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        CastleSiegeTaxMoneyWithdraw request = packet;
        return siege.WithdrawAsync(player, request.Amount);
    }
}
