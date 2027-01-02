// <copyright file="SummonedMonsterIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

/// <summary>The behaviour of a summoned monster: it follows its owner and fights back.</summary>
/// <remarks>Missing in the spec: how it follows, and whether it attacks by itself. Here it stays near, and only defends itself.</remarks>
/// <param name="monster">The monster.</param>
/// <param name="owner">Who summoned it.</param>
public sealed class SummonedMonsterIntelligence(Monster monster, Player owner) : BasicMonsterIntelligence(monster)
{
    private const int NearDistance = 3;

    /// <inheritdoc />
    protected override bool WalksInSafezone => true;

    /// <inheritdoc />
    protected override bool SleepsWithoutObservers => false;

    /// <inheritdoc />
    protected override async ValueTask<TimeSpan> ActWithoutTargetAsync()
    {
        var target = owner.Position;
        var distance = target.EuclideanDistanceTo(this.Monster.Position);
        if (owner.CurrentMap != this.Monster.CurrentMap || distance <= NearDistance)
        {
            return this.Monster.Definition.MoveDelay;
        }

        if (distance <= this.Monster.Definition.ViewRange)
        {
            return await this.StepTowardsAsync(target).ConfigureAwait(false);
        }

        await this.Monster.MoveAsync(target).ConfigureAwait(false);
        return this.Monster.Definition.MoveDelay;
    }
}
