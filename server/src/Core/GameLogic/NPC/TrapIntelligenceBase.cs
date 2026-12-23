// <copyright file="TrapIntelligenceBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

/// <summary>
/// The behaviour of a trap: after each attack delay it hits all its targets.
/// </summary>
/// <remarks>
/// Unconfirmed: it also hits the invisible. Not here yet: traps which only hit those in their lane.
/// </remarks>
/// <param name="trap">The trap.</param>
public abstract class TrapIntelligenceBase(Trap trap) : INpcIntelligence
{
    /// <summary>Gets the trap.</summary>
    protected Trap Trap => trap;

    /// <inheritdoc />
    public async ValueTask<TimeSpan> ActAsync()
    {
        var targets = trap.CurrentMap.GetAttackablesInRange(trap.Position, trap.Definition.AttackRange)
            .Where(x => x is { Kind: CombatantKind.Player, IsAlive: true, IsTeleporting: false, IsInSafezone: false } && this.IsTarget(x))
            .ToList();
        foreach (var target in targets)
        {
            await trap.AttackAsync(target).ConfigureAwait(false);
        }

        return trap.Definition.AttackDelay;
    }

    /// <inheritdoc />
    public void RegisterHit(ICombatant attacker)
    {
        // A trap can't be attacked.
    }

    /// <inheritdoc />
    public void Forget()
    {
        // A trap remembers nothing.
    }

    /// <summary>Determines whether the trap hits a player within its range.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if it does.</returns>
    protected abstract bool IsTarget(IAttackable player);
}
