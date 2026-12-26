// <copyright file="ShowGuildWarRequestPlugIn.cs" company="HNMO">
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
/// Asks a guild master for a war.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildWarRequestPlugIn_Name), Description = nameof(PlugInResources.ShowGuildWarRequestPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("128250B3-6CFC-4C89-BF8A-B50C892A78D3")]
public class ShowGuildWarRequestPlugIn(RemotePlayer player) : IShowGuildWarRequestPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowRequestAsync(string requestingGuildName, GameLogic.GuildWar.GuildWarType warType)
        => player.Connection.SendGuildWarRequestAsync(requestingGuildName, warType.ToPacketValue<GuildWarType>());
}
