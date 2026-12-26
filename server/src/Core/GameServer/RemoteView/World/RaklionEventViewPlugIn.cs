// <copyright file="RaklionEventViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the event in the hatchery of Raklion.</summary>
/// <remarks>Unconfirmed: a state without the fight against Selupan has 0 as its detail, and the seconds are rounded up.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.RaklionEventViewPlugIn_Name), Description = nameof(PlugInResources.RaklionEventViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3E9B5C71-2A84-4D0F-B6E1-8C47F2A9D035")]
public class RaklionEventViewPlugIn(RemotePlayer player) : IRaklionEventViewPlugIn
{
    private const ushort StabSkill = 33;

    /// <inheritdoc />
    public ValueTask ShowStateInfoAsync(RaklionState state, SelupanState selupanState, bool canEnter, TimeSpan remainingTime)
        => player.Connection.SendRaklionStateInfoAsync((RaklionStateInfo.RaklionState)state, (byte)selupanState, canEnter, Math.Ceiling(remainingTime.TotalSeconds).ToInteger());

    /// <inheritdoc />
    public ValueTask ShowCurrentStateAsync(RaklionState state) => player.Connection.SendRaklionCurrentStateAsync((RaklionCurrentState.RaklionState)state, 0);

    /// <inheritdoc />
    public ValueTask ShowStateChangeAsync(RaklionState state) => player.Connection.SendRaklionStateChangeAsync((RaklionStateChange.RaklionState)state, 0);

    /// <inheritdoc />
    public ValueTask ShowSelupanStateAsync(SelupanState selupanState)
        => player.Connection.SendRaklionStateChangeAsync(RaklionStateChange.RaklionState.DetailState, (byte)selupanState);

    /// <inheritdoc />
    public ValueTask ShowBattleResultAsync(bool success)
        => player.Connection.SendRaklionBattleResultAsync(success ? RaklionBattleResult.BattleResult.Success : RaklionBattleResult.BattleResult.Failure);

    /// <inheritdoc />
    public ValueTask ShowSelupanSkillAsync(IAttacker selupan, IAttackable? target, SelupanSkill skill)
        => player.Connection.SendMonsterSkillAnimationAsync((ushort)skill, selupan.GetId(player), (target ?? (IIdentifiable)selupan).GetId(player));

    /// <inheritdoc />
    public ValueTask ShowIronKnightStabAsync(IAttacker ironKnight, IAttackable target)
        => player.Connection.SendMonsterSkillAnimationAsync(StabSkill, ironKnight.GetId(player), target.GetId(player));
}
