// <copyright file="BloodCastleStateViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows how far a game in the Blood Castle is.</summary>
/// <remarks>The level of the item is sent plus 1. Unconfirmed: the seconds are rounded up.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.BloodCastleStateViewPlugIn_Name), Description = nameof(PlugInResources.BloodCastleStateViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("75A44740-FEE8-447A-BBA4-081A2410E408")]
public class BloodCastleStateViewPlugIn(RemotePlayer player) : IBloodCastleStateViewPlugin
{
    /// <inheritdoc />
    public ValueTask UpdateStateAsync(BloodCastleStatus status, TimeSpan remainingTime, int maxMonster, int curMonster, IIdentifiable? questItemOwner, Item? questItem)
        => player.Connection.SendBloodCastleStateAsync(
            status switch
            {
                BloodCastleStatus.Started => BloodCastleState.Status.BloodCastleStarted,
                BloodCastleStatus.GateNotDestroyed => BloodCastleState.Status.BloodCastleGateNotDestroyed,
                BloodCastleStatus.GateDestroyed => BloodCastleState.Status.BloodCastleGateDestroyed,
                _ => BloodCastleState.Status.BloodCastleEnded,
            },
            remainingTime.ToSeconds().ToShort(),
            maxMonster.ToShort(),
            curMonster.ToShort(),
            questItemOwner?.GetId(player) ?? CastleStates.NoBloodCastleOwner,
            questItem is null ? CastleStates.NoItem : (byte)(questItem.Level + 1));
}
