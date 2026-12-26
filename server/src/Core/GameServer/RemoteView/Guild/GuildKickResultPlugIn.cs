// <copyright file="GuildKickResultPlugIn.cs" company="HNMO">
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
/// Shows how the removal of a member ended.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildKickResultPlugIn_Name), Description = nameof(PlugInResources.GuildKickResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0E91E131-12C4-4ADD-9439-FEBB7D444083")]
public class GuildKickResultPlugIn(RemotePlayer player) : IGuildKickResultPlugIn
{
    /// <inheritdoc />
    public ValueTask GuildKickResultAsync(GuildKickSuccess successCode) => player.Connection.SendGuildKickResponseAsync(successCode switch
    {
        GuildKickSuccess.KickSucceeded => GuildKickResponse.GuildKickSuccess.KickSucceeded,
        GuildKickSuccess.GuildDisband => GuildKickResponse.GuildKickSuccess.GuildDisband,
        GuildKickSuccess.FailedBecausePlayerIsNotGuildMaster => GuildKickResponse.GuildKickSuccess.KickFailedBecausePlayerIsNotGuildMaster,
        _ => GuildKickResponse.GuildKickSuccess.Failed,
    });
}
