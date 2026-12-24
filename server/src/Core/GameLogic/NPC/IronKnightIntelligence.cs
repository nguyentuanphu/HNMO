// <copyright file="IronKnightIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.World;

/// <summary>Decides for an Iron Knight, which sometimes stabs instead of its usual attack.</summary>
/// <param name="monster">The Iron Knight.</param>
/// <remarks>A stab hurts as much as the usual attack. Unconfirmed: without a way to stab it attacks as usual, and nothing is drawn.</remarks>
public class IronKnightIntelligence(Monster monster) : BasicMonsterIntelligence(monster)
{
    /// <inheritdoc />
    protected override async ValueTask AttackAsync(IAttackable target)
    {
        if (!this.CanStab(target) || !this.Monster.Random.NextRandomBool(RaklionPlugIn.GetStabChance(this.Monster.CurrentMap.GameContext)))
        {
            await base.AttackAsync(target).ConfigureAwait(false);
            return;
        }

        this.Monster.TurnTo(target);
        await this.Monster.CurrentMap.NotifyAsync(
            this.Monster,
            x => x.ShowAsync<IRaklionEventViewPlugIn>(view => view.ShowIronKnightStabAsync(this.Monster, target))).ConfigureAwait(false);
        await this.Monster.HitAsync(target).ConfigureAwait(false);
    }

    private bool CanStab(IAttackable target)
        => target.Kind == CombatantKind.Player
            && !this.Monster.IsInSafezone
            && this.Monster.CurrentMap.Terrain.HasLineOfSight(this.Monster.Position, target.Position);
}
