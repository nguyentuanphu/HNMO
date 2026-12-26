// <copyright file="DuelSpectatorRemovedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows that somebody doesn't watch the duel any more.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelSpectatorRemovedPlugIn_Name), Description = nameof(PlugInResources.DuelSpectatorRemovedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("89DFA45D-FED2-4FAA-BDB0-683EB337629B")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class DuelSpectatorRemovedPlugIn(RemotePlayer player) : IDuelSpectatorRemovedPlugIn
{
    /// <inheritdoc />
    public ValueTask SpectatorRemovedAsync(Player spectator)
        => player.Connection.SendDuelSpectatorRemovedAsync(spectator.Name);
}
