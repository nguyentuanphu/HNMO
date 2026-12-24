// <copyright file="CastleSiegeDefenseRepairHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Repairs a structure of the castle.</summary>
[PlugIn]
[Guid("2FDCA492-97D6-4972-B094-D94A71871717")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeDefenseRepairHandlerPlugIn : CastleSiegeSeniorPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleSiegeDefenseRepairRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleSiegeDefenseRepairRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        CastleSiegeDefenseRepairRequest request = packet;
        return siege.RepairStructureAsync(player, request.NpcNumber, request.NpcIndex);
    }
}
