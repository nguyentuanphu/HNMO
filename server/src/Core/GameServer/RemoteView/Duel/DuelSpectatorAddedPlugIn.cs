// <copyright file="DuelSpectatorAddedPlugIn.cs" company="HNMO">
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
/// Shows that somebody watches the duel.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelSpectatorAddedPlugIn_Name), Description = nameof(PlugInResources.DuelSpectatorAddedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("BB91E97F-E1F9-4152-9AA1-573D917ACD35")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class DuelSpectatorAddedPlugIn(RemotePlayer player) : IDuelSpectatorAddedPlugIn
{
    /// <inheritdoc />
    public ValueTask SpectatorAddedAsync(Player spectator)
        => player.Connection.SendDuelSpectatorAddedAsync(spectator.Name);
}
