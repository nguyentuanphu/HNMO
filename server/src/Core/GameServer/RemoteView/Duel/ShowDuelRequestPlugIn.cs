// <copyright file="ShowDuelRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Asks the player for a duel.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowDuelRequestPlugIn_Name), Description = nameof(PlugInResources.ShowDuelRequestPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("708847EE-B64F-42A3-BDAC-C4FD2417B6A5")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class ShowDuelRequestPlugIn(RemotePlayer player) : IShowDuelRequestPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowDuelRequestAsync(Player requester)
        => player.Connection.SendDuelStartRequestAsync(requester.GetId(player), requester.Name);
}
