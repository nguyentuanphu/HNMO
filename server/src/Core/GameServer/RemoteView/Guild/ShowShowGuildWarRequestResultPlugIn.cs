// <copyright file="ShowShowGuildWarRequestResultPlugIn.cs" company="HNMO">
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
/// Shows what became of the question for a war.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowShowGuildWarRequestResultPlugIn_Name), Description = nameof(PlugInResources.ShowShowGuildWarRequestResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7DDF834C-218B-4F35-B66C-54579BE485D5")]
public class ShowShowGuildWarRequestResultPlugIn(RemotePlayer player) : IShowShowGuildWarRequestResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowResultAsync(GameLogic.Views.Guild.GuildWarRequestResult result)
        => player.Connection.SendGuildWarRequestResultAsync(result.ToPacketValue<Network.Packets.ServerToClient.GuildWarRequestResult.RequestResult>());
}
