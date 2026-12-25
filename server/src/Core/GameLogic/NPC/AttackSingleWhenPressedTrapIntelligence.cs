// <copyright file="AttackSingleWhenPressedTrapIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

/// <summary>
/// The behaviour of a trap which only hits those who stand on it, even in a safezone.
/// </summary>
/// <param name="trap">The trap.</param>
public sealed class AttackSingleWhenPressedTrapIntelligence(Trap trap) : TrapIntelligenceBase(trap)
{
    /// <inheritdoc />
    protected override async ValueTask CheckAsync()
        => await this.AttackAsync((await this.GetTargetsAsync().ConfigureAwait(false)).Where(x => x.Position == this.Trap.Position)).ConfigureAwait(false);
}
