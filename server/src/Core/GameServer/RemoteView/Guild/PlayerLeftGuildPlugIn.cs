// <copyright file="PlayerLeftGuildPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows that a player isn't in a guild any more.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("E37868E8-6FDF-41FB-AA7F-01E6F569F5C0")]
public class PlayerLeftGuildPlugIn(RemotePlayer player) : IPlayerLeftGuildPlugIn
{
    /// <inheritdoc />
    public ValueTask PlayerLeftGuildAsync(Player formerMember)
        => player.Connection.SendGuildMemberLeftGuildAsync(formerMember.GetId(player), formerMember.GuildStatus?.Position == GuildPosition.GuildMaster);
}
