// <copyright file="TrapIntelligenceBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.GameLogic.Views.World;

/// <summary>
/// The behaviour of a trap: after each attack delay it hits all its targets.
/// </summary>
/// <remarks>
/// Unconfirmed: it also hits the invisible. Lane-only traps can filter targets with <see cref="IsInLane"/>.
/// </remarks>
/// <param name="trap">The trap.</param>
public abstract class TrapIntelligenceBase(Trap trap) : INpcIntelligence
{
    /// <summary>Gets the trap.</summary>
    protected Trap Trap => trap;

    /// <inheritdoc />
    public async ValueTask<TimeSpan> ActAsync()
    {
        await this.CheckAsync().ConfigureAwait(false);
        return trap.Definition.AttackDelay;
    }

    /// <inheritdoc />
    public void RegisterHit(ICombatant attacker)
    {
        // A trap can't be attacked.
    }

    /// <inheritdoc />
    public virtual void Forget()
    {
        // Most traps remember nothing.
    }

    /// <summary>Looks for targets and hits them. This happens once per attack delay.</summary>
    /// <returns>The task.</returns>
    protected abstract ValueTask CheckAsync();

    /// <summary>Gets everybody who sees the trap, also those who are dead or being teleported.</summary>
    /// <returns>The targets.</returns>
    /// <remarks>Unconfirmed: nobody is hit while being teleported.</remarks>
    protected async ValueTask<List<IAttackable>> GetTargetsAsync()
        => [.. (await trap.GetObserversAsync().ConfigureAwait(false)).OfType<IAttackable>().Where(x => x.CurrentMap == trap.CurrentMap)];

    /// <summary>Determines whether the trap can hit somebody who isn't at its own place.</summary>
    /// <param name="target">The target.</param>
    /// <param name="range">The range.</param>
    /// <returns><c>true</c>, if the target is in range and not in a safezone, and nothing stands between them.</returns>
    protected bool CanReach(IAttackable target, int range) => !target.IsInSafezone && NpcAttack.IsInRange(trap.Position, target.Position, range) && this.IsInSight(target);

    /// <summary>Determines whether nothing stands between the trap and somebody.</summary>
    /// <param name="target">The target.</param>
    /// <returns><c>true</c>, if the line of sight is clear.</returns>
    protected bool IsInSight(IAttackable target) => trap.CurrentMap.Terrain.HasLineOfSight(trap.Position, target.Position);

    /// <summary>Determines whether <paramref name="target"/> stands within the trap's horizontal or vertical firing lane.</summary>
    /// <param name="target">The target.</param>
    /// <param name="laneHalfWidth">Allowed perpendicular offset in tiles (0 = exact row or column).</param>
    /// <returns><c>true</c> if the target is aligned with the trap's lane.</returns>
    protected bool IsInLane(IAttackable target, int laneHalfWidth = 0)
    {
        var width = Math.Max(0, laneHalfWidth);
        return Math.Abs(target.Position.X - trap.Position.X) <= width
            || Math.Abs(target.Position.Y - trap.Position.Y) <= width;
    }

    /// <summary>Hits some targets.</summary>
    /// <param name="targets">The targets.</param>
    /// <returns>The task.</returns>
    protected async ValueTask AttackAsync(IEnumerable<IAttackable> targets)
    {
        foreach (var target in targets)
        {
            await trap.AttackAsync(target).ConfigureAwait(false);
        }
    }

    /// <summary>Shows the skill of the trap, if it has one.</summary>
    /// <param name="target">The target, if it's shown on somebody.</param>
    /// <returns>The task.</returns>
    protected async ValueTask ShowSkillAsync(IAttackable? target)
    {
        if (trap.Definition.AttackSkill is { } skill)
        {
            await trap.CurrentMap.NotifyAsync(trap, x => x.ShowAsync<IShowSkillAnimationPlugIn>(view => view.ShowSkillAnimationAsync(trap, target, skill, true))).ConfigureAwait(false);
        }
    }
}
