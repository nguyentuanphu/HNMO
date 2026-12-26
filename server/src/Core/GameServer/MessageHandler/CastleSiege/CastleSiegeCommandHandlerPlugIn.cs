// <copyright file="CastleSiegeCommandHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Sends a command to the own side. The other clients can't bear unknown teams or commands, so those are dropped.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeCommandHandlerPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeCommandHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("DF41BA2B-8C50-4783-8332-8AC58ABF1FFD")]
[BelongsToGroup(CastleSiegeGroupHandlerPlugIn.GroupKey)]
public class CastleSiegeCommandHandlerPlugIn : CastleSiegePacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CastleGuildCommand.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CastleGuildCommand.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet)
    {
        CastleGuildCommand request = packet;
        return siege.SendCommandAsync(player, request.Team, request.PositionX, request.PositionY, (CastleSiegeCommandType)request.Command);
    }
}
