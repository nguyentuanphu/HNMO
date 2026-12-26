// <copyright file="ShowGuildWarDeclaredPlugIn.cs" company="HNMO">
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
/// Shows that a war between guilds begins.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildWarDeclaredPlugIn_Name), Description = nameof(PlugInResources.ShowGuildWarDeclaredPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("50393D5D-01F2-43F8-B5D7-243D91B905BC")]
public class ShowGuildWarDeclaredPlugIn(RemotePlayer player) : IShowGuildWarDeclaredPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowDeclaredAsync()
        => player.GuildWarContext is { } war
            ? player.Connection.SendGuildWarDeclaredAsync(war.EnemyGuildName, war.WarType.ToPacketValue<GuildWarType>(), (byte)war.Team)
            : default;
}
