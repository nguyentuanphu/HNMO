// <copyright file="ShowDuelScoreUpdatePlugIn.cs" company="HNMO">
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
/// Shows the points of a duel.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowDuelScoreUpdatePlugIn_Name), Description = nameof(PlugInResources.ShowDuelScoreUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("328E366D-B801-4780-B65D-B250C388E6B0")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class ShowDuelScoreUpdatePlugIn(RemotePlayer player) : IShowDuelScoreUpdatePlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateScoreAsync(DuelRoom duelRoom)
        => player.Connection.SendDuelScoreAsync(duelRoom.Requester.GetId(player), duelRoom.Opponent.GetId(player), (byte)duelRoom.Score.Requester, (byte)duelRoom.Score.Opponent);
}
