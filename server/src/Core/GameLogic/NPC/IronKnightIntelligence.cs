// <copyright file="IronKnightIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.GameLogic.Views.World;

/// <summary>Decides for an Iron Knight, which sometimes stabs instead of its usual attack.</summary>
/// <param name="monster">The Iron Knight.</param>
/// <remarks>Unconfirmed: a stab hurts as much as the usual attack.</remarks>
public class IronKnightIntelligence(Monster monster) : BasicMonsterIntelligence(monster)
{
    private const int StabChance = 30;

    /// <inheritdoc />
    protected override async ValueTask AttackAsync(IAttackable target)
    {
        if (!this.Monster.Random.NextRandomBool(StabChance))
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
}
