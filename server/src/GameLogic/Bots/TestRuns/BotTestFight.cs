// <copyright file="BotTestFight.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Threading;

/// <summary>
/// One fight between two bots of a test run. While both carry it, they are each other's only target.
/// </summary>
/// <param name="first">The first bot.</param>
/// <param name="second">The second bot.</param>
/// <param name="allowsHealingPotions">If set, they drink their healing potions as they do while hunting.</param>
internal sealed class BotTestFight(BotPlayer first, BotPlayer second, bool allowsHealingPotions)
{
    private long _damageOfFirst;
    private long _damageOfSecond;

    /// <summary>Gets a value indicating whether they may drink healing potions.</summary>
    public bool AllowsHealingPotions => allowsHealingPotions;

    /// <summary>Gets the damage which the first bot did.</summary>
    public long DamageOfFirst => Interlocked.Read(ref this._damageOfFirst);

    /// <summary>Gets the damage which the second bot did.</summary>
    public long DamageOfSecond => Interlocked.Read(ref this._damageOfSecond);

    /// <summary>
    /// Adds the damage of a hit.
    /// </summary>
    /// <param name="attacker">Who hit.</param>
    /// <param name="damage">The damage to health and shield.</param>
    public void AddDamage(BotPlayer attacker, long damage)
    {
        if (ReferenceEquals(attacker, first))
        {
            Interlocked.Add(ref this._damageOfFirst, damage);
        }
        else if (ReferenceEquals(attacker, second))
        {
            Interlocked.Add(ref this._damageOfSecond, damage);
        }
        else
        {
            // Not one of the two.
        }
    }
}
