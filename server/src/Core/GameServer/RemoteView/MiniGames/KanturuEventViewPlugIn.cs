// <copyright file="KanturuEventViewPlugIn.cs" company="HNMO">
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

/// <summary>Shows the event in Kanturu.</summary>
/// <remarks>Unconfirmed: the attack of Maya has no class of a monster, because the specification doesn't name one.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.KanturuEventViewPlugIn_Name), Description = nameof(PlugInResources.KanturuEventViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A3F1C8D2-5E94-4B7A-8C31-D6F2E0A49B15")]
public class KanturuEventViewPlugIn(RemotePlayer player) : IKanturuEventViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowStateInfoAsync(KanturuState state, byte detailState, bool canEnter, int userCount, TimeSpan remainTime)
        => player.Connection.SendKanturuStateInfoAsync(state.ToPacketValue<KanturuStateInfo.StateType>(), detailState, canEnter, userCount.ToByte(), remainTime.ToSeconds().ToInteger());

    /// <inheritdoc />
    public ValueTask ShowEnterResultAsync(bool success)
        => player.Connection.SendKanturuEnterResultAsync(success ? KanturuEnterResult.EnterResult.Success : KanturuEnterResult.EnterResult.Failed);

    /// <inheritdoc />
    public ValueTask ShowStateChangeAsync(KanturuState state, byte detailState)
        => player.Connection.SendKanturuStateChangeAsync(state.ToPacketValue<KanturuStateChange.StateType>(), detailState);

    /// <inheritdoc />
    public ValueTask ShowBattleResultAsync(bool victory)
        => player.Connection.SendKanturuBattleResultAsync(victory ? KanturuBattleResult.BattleResult.Victory : KanturuBattleResult.BattleResult.Failure);

    /// <inheritdoc />
    public ValueTask ShowTimeLimitAsync(TimeSpan timeLimit) => player.Connection.SendKanturuTimeLimitAsync(timeLimit.TotalMilliseconds.ToInteger());

    /// <inheritdoc />
    public ValueTask ShowMonsterUserCountAsync(int monsterCount, int userCount) => player.Connection.SendKanturuMonsterUserCountAsync(monsterCount.ToByte(), userCount.ToByte());

    /// <inheritdoc />
    public ValueTask ShowMayaWideAreaAttackAsync(bool isStorm)
        => player.Connection.SendKanturuMayaWideAreaAttackAsync(0, 0, isStorm ? KanturuMayaWideAreaAttack.AttackType.Storm : KanturuMayaWideAreaAttack.AttackType.Rain);
}
