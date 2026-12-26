// <copyright file="ShowGuildRelationshipRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using GuildRelationshipRequestType = HNMO.GameLogic.Views.Guild.GuildRelationshipRequestType;
using GuildRelationshipType = HNMO.GameLogic.Views.Guild.GuildRelationshipType;

/// <summary>
/// Asks a guild master about the relation to another guild.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildRelationshipRequestPlugIn_Name), Description = nameof(PlugInResources.ShowGuildRelationshipRequestPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F7A8B9C0-D1E2-4F3A-4B5C-6D7E8F9A0B1C")]
public class ShowGuildRelationshipRequestPlugIn(RemotePlayer player) : IShowGuildRelationshipRequestPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowRequestAsync(Player requestingGuildMaster, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType)
        => player.Connection.SendGuildRelationshipRequestAsync(
            relationshipType.ToPacketValue<Network.Packets.ServerToClient.GuildRelationshipType>(),
            requestType.ToPacketValue<Network.Packets.ServerToClient.GuildRelationshipRequestType>(),
            requestingGuildMaster.GetId(player));
}
