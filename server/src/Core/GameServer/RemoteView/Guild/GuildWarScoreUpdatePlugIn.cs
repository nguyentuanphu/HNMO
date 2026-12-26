// <copyright file="GuildWarScoreUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows the points in a war between guilds.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildWarScoreUpdatePlugIn_Name), Description = nameof(PlugInResources.GuildWarScoreUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("24E5E0C1-DAE7-4E34-810D-C622F8F9B70F")]
public class GuildWarScoreUpdatePlugIn(RemotePlayer player) : IGuildWarScoreUpdatePlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateScoreAsync()
    {
        if (player.GuildWarContext is not { } war)
        {
            return default;
        }

        var (first, second) = ((byte)war.Score.FirstGuildScore, (byte)war.Score.SecondGuildScore);
        var (own, enemy) = war.Team == GuildWarTeam.First ? (first, second) : (second, first);
        return player.Connection.SendGuildWarScoreUpdateAsync(own, enemy);
    }
}
