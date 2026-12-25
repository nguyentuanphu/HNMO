// <copyright file="AttackAreaWhenPressedTrapIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

/// <summary>
/// The behaviour of a trap which hits everybody around it as soon as somebody stands on it.
/// </summary>
/// <param name="trap">The trap.</param>
public sealed class AttackAreaWhenPressedTrapIntelligence(Trap trap) : TrapIntelligenceBase(trap)
{
    /// <inheritdoc />
    protected override async ValueTask CheckAsync()
    {
        var targets = await this.GetTargetsAsync().ConfigureAwait(false);
        if (targets.All(x => x.Position != this.Trap.Position))
        {
            return;
        }

        targets.RemoveAll(x => !this.CanReach(x, this.Trap.Definition.AttackRange));
        if (targets is [var first, ..])
        {
            await this.ShowSkillAsync(first).ConfigureAwait(false);
            await this.AttackAsync(targets).ConfigureAwait(false);
        }
    }
}
