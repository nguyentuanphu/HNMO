// <copyright file="GuardIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.DataModel.Configuration;

/// <summary>
/// The behaviour of a guard: it attacks outlaws and monsters, but no summoned ones.
/// </summary>
/// <remarks>Unconfirmed: apart from its enemies it behaves like any monster, but it also walks through a safezone, and
/// guards don't attack each other.</remarks>
/// <param name="monster">The guard.</param>
public sealed class GuardIntelligence(Monster monster) : BasicMonsterIntelligence(monster)
{
    /// <inheritdoc />
    protected override bool WalksInSafezone => true;

    /// <inheritdoc />
    protected override bool SleepsWithoutObservers => false;

    /// <inheritdoc />
    protected override bool IsEnemy(IAttackable target)
    {
        return target.Kind switch
        {
            CombatantKind.Player => this.Monster.SummonedBy != target && target is IOutlaw { IsOutlaw: true },
            CombatantKind.Monster => target is not NonPlayerCharacter { Definition.ObjectKind: NpcObjectKind.Guard },
            _ => false,
        };
    }
}
