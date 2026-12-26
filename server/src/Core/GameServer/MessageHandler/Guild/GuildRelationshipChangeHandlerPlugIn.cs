// <copyright file="GuildRelationshipChangeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using RelationshipType = HNMO.GameLogic.Views.Guild.GuildRelationshipType;
using RequestType = HNMO.GameLogic.Views.Guild.GuildRelationshipRequestType;

/// <summary>Asks another guild master for an alliance or hostility, or ends it.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildRelationshipChangeHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildRelationshipChangeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F1C3E1D2-7A4B-4E5C-9F6D-2A8B3C4D5E6F")]
public class GuildRelationshipChangeHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly GuildRelationshipChangeAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildRelationshipChangeRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => GuildRelationshipChangeRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        GuildRelationshipChangeRequest message = packet;
        var (type, request) = ((RelationshipType)message.RelationshipType, (RequestType)message.RequestType);
        return message.TargetPlayerId == player.Id && type == RelationshipType.Alliance && request == RequestType.Leave
            ? this._action.RequestLeaveAllianceAsync(player)
            : this._action.RequestAsync(player, message.TargetPlayerId, type, request);
    }
}
