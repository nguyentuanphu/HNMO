// <copyright file="ShowGuildJoinRequestPlugIn.cs" company="HNMO">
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

/// <summary>
/// Shows the guild master who wants to join.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildJoinRequestPlugIn_Name), Description = nameof(PlugInResources.ShowGuildJoinRequestPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("521FF03D-C8AD-44D9-A23D-8F98C4C174AE")]
public class ShowGuildJoinRequestPlugIn(RemotePlayer player) : IShowGuildJoinRequestPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGuildJoinRequestAsync(Player requester)
        => player.Connection.SendGuildJoinRequestAsync(requester.GetId(player));
}
