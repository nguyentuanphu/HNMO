// <copyright file="ShowGuildRelationshipChangeResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using GuildRelationshipRequestType = HNMO.GameLogic.Views.Guild.GuildRelationshipRequestType;
using GuildRelationshipType = HNMO.GameLogic.Views.Guild.GuildRelationshipType;

/// <summary>
/// Shows how a change of the relation between guilds ended.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildRelationshipChangeResultPlugIn_Name), Description = nameof(PlugInResources.ShowGuildRelationshipChangeResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E6F7A8B9-C0D1-4E2F-3A4B-5C6D7E8F9A0B")]
public class ShowGuildRelationshipChangeResultPlugIn(RemotePlayer player) : IGuildRelationshipChangeResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowResultAsync(GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType, GuildRelationshipChangeResultType resultType, ushort? guildMasterId)
        => player.Connection.SendGuildRelationshipChangeResultAsync(
            relationshipType.ToPacketValue<Network.Packets.ServerToClient.GuildRelationshipType>(),
            requestType.ToPacketValue<Network.Packets.ServerToClient.GuildRelationshipRequestType>(),
            resultType.ToPacketValue<Network.Packets.ServerToClient.GuildRelationshipChangeResult.GuildRelationshipChangeResultType>(),
            guildMasterId ?? 0);

    /// <inheritdoc />
    public ValueTask ShowRemoveResultAsync(bool result, GuildRelationshipType relationshipType = GuildRelationshipType.Alliance, GuildRelationshipRequestType requestType = GuildRelationshipRequestType.Leave)
        => player.Connection.SendRemoveAllianceGuildResultAsync(
            result,
            requestType.ToPacketValue<Network.Packets.ServerToClient.GuildRelationshipRequestType>(),
            relationshipType.ToPacketValue<Network.Packets.ServerToClient.GuildRelationshipType>());
}
