// <copyright file="GuildJoinResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows whether the player may join a guild.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildJoinResponsePlugIn_Name), Description = nameof(PlugInResources.GuildJoinResponsePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4A8BD97C-A544-4CAC-B8CD-2E73945BCFDC")]
public class GuildJoinResponsePlugIn(RemotePlayer player) : IGuildJoinResponsePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGuildJoinResponseAsync(GuildRequestAnswerResult response)
        => player.Connection.SendGuildJoinResponseAsync(response.ToPacketValue<GuildJoinResponse.GuildJoinRequestResult>());
}
