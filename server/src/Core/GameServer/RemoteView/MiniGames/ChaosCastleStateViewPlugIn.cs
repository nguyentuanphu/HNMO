// <copyright file="ChaosCastleStateViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows how far a game in the Chaos Castle is.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChaosCastleStateViewPlugIn_Name), Description = nameof(PlugInResources.ChaosCastleStateViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E7E73888-8B8E-4D06-8D95-1C1CDEDDA9EC")]
public class ChaosCastleStateViewPlugIn(RemotePlayer player) : IChaosCastleStateViewPlugin
{
    /// <inheritdoc />
    public ValueTask UpdateStateAsync(ChaosCastleStatus status, TimeSpan remainingTime, int maxMonster, int curMonster)
        => player.Connection.SendBloodCastleStateAsync(
            status switch
            {
                ChaosCastleStatus.Started => BloodCastleState.Status.ChaosCastleStarted,
                ChaosCastleStatus.Running => BloodCastleState.Status.ChaosCastleRunning,
                ChaosCastleStatus.RunningShrinkingStageOne => BloodCastleState.Status.ChaosCastleStageOne,
                ChaosCastleStatus.RunningShrinkingStageTwo => BloodCastleState.Status.ChaosCastleStageTwo,
                ChaosCastleStatus.RunningShrinkingStageThree => BloodCastleState.Status.ChaosCastleStageThree,
                _ => BloodCastleState.Status.ChaosCastleEnded,
            },
            remainingTime.ToSeconds().ToShort(),
            maxMonster.ToShort(),
            curMonster.ToShort(),
            CastleStates.NoOwner,
            CastleStates.NoItem);
}
