// <copyright file="CastleSiegeGateOperateHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Opens or closes a gate of the castle.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeGateOperateHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeGateOperateHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8B4ADE95-4BA9-4425-99AA-B2DBA03ACD88")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeGateOperateHandlerPlugIn : CastleSiegePacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => ToggleCastleGateRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => ToggleCastleGateRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        ToggleCastleGateRequest request = packet;
        return siege.Battle.OperateGateAsync(player, request.GateId, request.IsOpen);
    }

    /// <inheritdoc />
    protected override ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet)
    {
        ToggleCastleGateRequest request = packet;
        var (isOpen, gateId) = (request.IsOpen, request.GateId);
        return player.InvokeViewPlugInAsync<ICastleSiegeNpcOperationResultPlugIn>(x => x.ShowGateOperationResultAsync(CastleSiegeNpcOperationResult.Failed, isOpen, gateId));
    }
}
