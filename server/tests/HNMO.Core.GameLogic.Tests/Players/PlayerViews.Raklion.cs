// <copyright file="PlayerViews.Raklion.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Views.World;

/// <summary>What the client is told about the hatchery of Raklion.</summary>
internal sealed partial class PlayerViews : IRaklionEventViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowStateInfoAsync(RaklionState state, SelupanState selupanState, bool canEnter, TimeSpan remainingTime)
        => this.Write($"raklion info {state} {selupanState} {canEnter} {remainingTime.TotalSeconds}");

    /// <inheritdoc />
    public ValueTask ShowCurrentStateAsync(RaklionState state) => this.Write($"raklion now {state}");

    /// <inheritdoc />
    public ValueTask ShowStateChangeAsync(RaklionState state) => this.Write($"raklion {state}");

    /// <inheritdoc />
    public ValueTask ShowSelupanStateAsync(SelupanState selupanState) => this.Write($"selupan {selupanState}");

    /// <inheritdoc />
    public ValueTask ShowBattleResultAsync(bool success) => this.Write($"raklion won {success}");

    /// <inheritdoc />
    public ValueTask ShowSelupanSkillAsync(IAttacker selupan, IAttackable? target, SelupanSkill skill) => this.Write($"selupan uses {skill}{(target is null ? string.Empty : $" on {this.NameOf(target)}")}");

    /// <inheritdoc />
    public ValueTask ShowIronKnightStabAsync(IAttacker ironKnight, IAttackable target) => this.Write("stab");
}
