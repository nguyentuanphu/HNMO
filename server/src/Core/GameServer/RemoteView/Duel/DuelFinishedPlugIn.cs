// <copyright file="DuelFinishedPlugIn.cs" company="HNMO">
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
/// Shows who has won.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelFinishedPlugIn_Name), Description = nameof(PlugInResources.DuelFinishedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0DA9F6D1-3DC2-4A75-BA9C-BB77C2A7EB62")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class DuelFinishedPlugIn(RemotePlayer player) : IDuelFinishedPlugIn
{
    /// <inheritdoc />
    public ValueTask DuelFinishedAsync(Player winner, Player loser)
        => player.Connection.SendDuelFinishedAsync(winner.Name, loser.Name);
}
