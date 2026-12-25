// <copyright file="AreaTrapIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

/// <summary>
/// The behaviour of a trap which hits all players within its range.
/// </summary>
/// <param name="trap">The trap.</param>
public sealed class AreaTrapIntelligence(Trap trap) : TrapIntelligenceBase(trap)
{
    /// <inheritdoc />
    protected override ValueTask CheckAsync()
        => this.AttackAsync(this.Trap.CurrentMap.GetAttackablesInRange(this.Trap.Position, this.Trap.Definition.AttackRange)
            .Where(x => x is { Kind: CombatantKind.Player, IsAlive: true, IsTeleporting: false, IsInSafezone: false })
            .ToList());
}
