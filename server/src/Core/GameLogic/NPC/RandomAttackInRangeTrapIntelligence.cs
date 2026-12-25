// <copyright file="RandomAttackInRangeTrapIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

/// <summary>
/// The behaviour of a trap which has one target and keeps it as long as it can.
/// </summary>
/// <param name="trap">The trap.</param>
/// <remarks>In spite of its name, nothing about it is random.</remarks>
public sealed class RandomAttackInRangeTrapIntelligence(Trap trap) : TrapIntelligenceBase(trap)
{
    private const int RangeMargin = 1;

    private IAttackable? _target;

    /// <inheritdoc />
    public override void Forget() => this._target = null;

    /// <inheritdoc />
    protected override async ValueTask CheckAsync()
    {
        var targets = (await this.GetTargetsAsync().ConfigureAwait(false)).Where(x => x is { IsAlive: true, IsTeleporting: false, IsInSafezone: false }).ToList();
        if (this._target is not { } target || !targets.Contains(target) || !this.IsInSight(target))
        {
            this._target = target = targets.OrderBy(x => !this.IsInSight(x)).ThenBy(x => this.Trap.Position.EuclideanDistanceSquaredTo(x.Position)).FirstOrDefault();
        }

        if (target is not null && this.CanReach(target, this.Trap.Definition.AttackRange + RangeMargin))
        {
            await this.Trap.AttackAsync(target).ConfigureAwait(false);
        }
    }
}
