// <copyright file="AttackAreaTargetInDirectionTrapIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

/// <summary>
/// The behaviour of a trap which hits everybody who stands in the direction it looks to.
/// </summary>
/// <param name="trap">The trap.</param>
public sealed class AttackAreaTargetInDirectionTrapIntelligence(Trap trap) : TrapIntelligenceBase(trap)
{
    /// <inheritdoc />
    protected override async ValueTask CheckAsync()
    {
        var targets = await this.GetTargetsAsync().ConfigureAwait(false);
        targets.RemoveAll(x => this.Trap.Position.GetDirectionTo(x.Position) != this.Trap.Rotation || !this.CanReach(x, this.Trap.Definition.AttackRange));
        if (targets.Count > 0)
        {
            await this.AttackAsync(targets).ConfigureAwait(false);
            await this.ShowSkillAsync(null).ConfigureAwait(false);
        }
    }
}
