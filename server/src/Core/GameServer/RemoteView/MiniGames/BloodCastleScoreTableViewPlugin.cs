// <copyright file="BloodCastleScoreTableViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the result of a game in the Blood Castle.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.BloodCastleScoreTableViewPlugin_Name), Description = nameof(PlugInResources.BloodCastleScoreTableViewPlugin_Description), ResourceType = typeof(PlugInResources))]
[Guid("C7F02F66-987A-42EC-A994-E5F1E8606900")]
public class BloodCastleScoreTableViewPlugin(RemotePlayer player) : IBloodCastleScoreTableViewPlugin
{
    /// <inheritdoc />
    public ValueTask ShowScoreTableAsync(bool success, string playerName, int totalScore, int bonusExp, int bonusMoney)
        => player.Connection.SendBloodCastleScoreAsync(success, playerName, totalScore.ToInteger(), bonusExp.ToInteger(), bonusMoney.ToInteger());
}
