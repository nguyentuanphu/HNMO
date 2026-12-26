// <copyright file="CastleSiegeMachineUseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Fires with a siege machine.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeMachineUseHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeMachineUseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A65E70D4-4BF9-4A03-A640-7B329FC1582D")]
[BelongsToGroup(CastleSiegeMachineGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeMachineUseHandlerPlugIn : CastleSiegePacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => FireCatapultRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => FireCatapultRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        FireCatapultRequest request = packet;
        return siege.Battle.FireAsync(player, request.CatapultId, request.TargetAreaIndex);
    }
}
