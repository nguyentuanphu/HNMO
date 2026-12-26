// <copyright file="ChaosCastleScoreTableViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the result of a game in the Chaos Castle.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChaosCastleScoreTableViewPlugin_Name), Description = nameof(PlugInResources.ChaosCastleScoreTableViewPlugin_Description), ResourceType = typeof(PlugInResources))]
[Guid("7F45B9E3-F0C0-40DD-B6A9-7B8D7C9A48C0")]
public class ChaosCastleScoreTableViewPlugin(RemotePlayer player) : IChaosCastleScoreTableViewPlugin
{
    /// <inheritdoc />
    public ValueTask ShowScoreTableAsync(bool success, string playerName, int monsterKillCount, int playerKillCount, int bonusExp)
        => player.Connection.SendChaosCastleScoreAsync(success, playerName, monsterKillCount.ToInteger(), bonusExp.ToInteger(), playerKillCount.ToInteger());
}
