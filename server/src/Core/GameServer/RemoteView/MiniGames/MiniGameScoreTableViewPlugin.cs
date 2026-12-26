// <copyright file="MiniGameScoreTableViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the ranking of a game.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.MiniGameScoreTableViewPlugin_Name), Description = nameof(PlugInResources.MiniGameScoreTableViewPlugin_Description), ResourceType = typeof(PlugInResources))]
[Guid("A4AC1264-7410-4578-A318-E57F3B450DC5")]
public class MiniGameScoreTableViewPlugin(RemotePlayer player) : IMiniGameScoreTableViewPlugin
{
    /// <summary>With greater numbers in the same place, the client shows the result of another game.</summary>
    private const int MaximumScores = 10;

    /// <inheritdoc />
    public ValueTask ShowScoreTableAsync(byte playerRank, IReadOnlyCollection<(string Player, int Score, int BonusExp, int BonusMoney)> scores)
    {
        var shown = scores.Take(MaximumScores).ToArray();
        return player.Connection.SendPacketAsync(MiniGameScoreTableRef.GetRequiredSize(shown.Length), data =>
        {
            var packet = new MiniGameScoreTableRef(data) { PlayerRank = playerRank, ResultCount = (byte)shown.Length };
            for (var i = 0; i < shown.Length; i++)
            {
                var entry = packet[i];
                entry.PlayerName = shown[i].Player;
                entry.TotalScore = shown[i].Score.ToInteger();
                entry.BonusExperience = shown[i].BonusExp.ToInteger();
                entry.BonusMoney = shown[i].BonusMoney.ToInteger();
            }
        });
    }
}
