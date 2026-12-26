// <copyright file="GuildRelationshipChangeResponseHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Answers another guild master who wants to change the relation of the guilds.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildRelationshipChangeResponseHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildRelationshipChangeResponseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A2B3C4D5-E6F7-4A8B-9C0D-1E2F3A4B5C6D")]
public class GuildRelationshipChangeResponseHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly GuildRelationshipChangeAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildRelationshipChangeResponse.Code;

    /// <inheritdoc />
    protected override int MinimumLength => GuildRelationshipChangeResponse.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        GuildRelationshipChangeResponse message = packet;
        return this._action.ProcessResponseAsync(player, (RelationshipType)message.RelationshipType, (RequestType)message.RequestType, message.Response);
    }
}
