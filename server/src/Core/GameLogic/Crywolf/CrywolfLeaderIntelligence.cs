// <copyright file="CrywolfLeaderIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.GameLogic.NPC;
using HNMO.Pathfinding;

/// <summary>A dark elf, who looks after its group with each step of the fight, and then does what the others do.</summary>
/// <param name="monster">The leader.</param>
/// <param name="settings">The settings.</param>
/// <param name="getStage">Gets what the army does.</param>
/// <param name="getDestination">Gets the place to which it wants to go; <c>null</c> if it stands still.</param>
/// <param name="reviveAsync">Brings back a dead member, if it's time.</param>
/// <remarks>
/// Stunned or asleep it does nothing. The time until the next one goes on meanwhile, so that the first step afterwards can bring a member back.
/// Frozen it can do everything but walk.
/// </remarks>
internal sealed class CrywolfLeaderIntelligence(
    Monster monster,
    CrywolfEventDefinition settings,
    Func<CrywolfArmyStage> getStage,
    Func<Monster, Point?> getDestination,
    Func<Monster, ValueTask> reviveAsync)
    : CrywolfMonsterIntelligence(monster, settings, getStage, getDestination)
{
    private readonly Func<CrywolfArmyStage> _getStage = getStage;

    /// <inheritdoc />
    public override async ValueTask<TimeSpan> ActAsync()
    {
        if (this._getStage() != CrywolfArmyStage.Wait && this.Monster.CanAttack)
        {
            await reviveAsync(this.Monster).ConfigureAwait(false);
        }

        return await base.ActAsync().ConfigureAwait(false);
    }
}
