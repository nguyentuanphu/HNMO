// <copyright file="ShowDuelRequestResultPlugIn.cs" company="HNMO">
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
using DuelStartResultType = HNMO.Network.Packets.ServerToClient.DuelStartResult.DuelStartResultType;

/// <summary>
/// Shows what became of the question for a duel.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowDuelRequestResultPlugIn_Name), Description = nameof(PlugInResources.ShowDuelRequestResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3A389377-71BC-4EEB-922E-00B343DF1893")]
public class ShowDuelRequestResultPlugIn(RemotePlayer player) : IShowDuelRequestResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowDuelRequestResultAsync(GameLogic.Views.Duel.DuelStartResult result, Player opponent) => player.Connection.SendDuelStartResultAsync(
        result switch
        {
            GameLogic.Views.Duel.DuelStartResult.Success => DuelStartResultType.Success,
            GameLogic.Views.Duel.DuelStartResult.Refused => DuelStartResultType.Refused,
            GameLogic.Views.Duel.DuelStartResult.FailedByTooLowLevel => DuelStartResultType.FailedByTooLowLevel,
            GameLogic.Views.Duel.DuelStartResult.FailedByNoFreeRoom => DuelStartResultType.FailedByNoFreeRoom,
            GameLogic.Views.Duel.DuelStartResult.FailedByNotEnoughMoney => DuelStartResultType.FailedByNotEnoughMoney,
            _ => DuelStartResultType.FailedByError,
        },
        opponent.GetId(player),
        opponent.Name);
}
