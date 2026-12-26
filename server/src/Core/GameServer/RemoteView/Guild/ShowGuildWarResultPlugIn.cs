// <copyright file="ShowGuildWarResultPlugIn.cs" company="HNMO">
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
/// Shows how a war between guilds ended.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildWarResultPlugIn_Name), Description = nameof(PlugInResources.ShowGuildWarResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("991247B9-D4A3-466D-A7CE-2621843CA94F")]
public class ShowGuildWarResultPlugIn(RemotePlayer player) : IShowGuildWarResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowResultAsync(string hostileGuildName, GuildWarResult result)
        => player.Connection.SendGuildWarEndedAsync(result.ToPacketValue<GuildWarEnded.GuildWarResult>(), hostileGuildName);
}
