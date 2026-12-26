// <copyright file="ShowGuildCreateResultPlugIn.cs" company="HNMO">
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
/// Shows whether a guild was founded.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildCreateResultPlugIn_Name), Description = nameof(PlugInResources.ShowGuildCreateResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("FF6C5A06-4699-461B-9004-756269393C40")]
public class ShowGuildCreateResultPlugIn(RemotePlayer player) : IShowGuildCreateResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGuildCreateResultAsync(GuildCreateErrorDetail errorDetail)
        => player.Connection.SendGuildCreationResultAsync(
            errorDetail == GuildCreateErrorDetail.None,
            errorDetail == GuildCreateErrorDetail.None ? GuildCreationResult.GuildCreationErrorType.None : GuildCreationResult.GuildCreationErrorType.GuildNameAlreadyTaken);
}
