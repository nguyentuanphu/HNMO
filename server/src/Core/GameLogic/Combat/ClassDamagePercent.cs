// <copyright file="ClassDamagePercent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Changes the damage by the percentage which the host set for the class of the attacker.
/// Assumption: monsters have no class, so their damage stays as it is. A pet counts as its player.
/// It stands alone, so that the rate settings of the server can take its place.
/// </summary>
/// <param name="PercentPvp">The percentage against players, from 10 to 500.</param>
/// <param name="PercentPvm">The percentage against everybody else, from 10 to 500.</param>
public sealed record ClassDamagePercent(int PercentPvp, int PercentPvm) : IDamageAdjustment
{
    /// <inheritdoc />
    public int Adjust(int damage, Attack attack)
    {
        if (attack.AttackingPlayer is null)
        {
            return damage;
        }

        var percent = Math.Clamp(attack.IsPvp ? this.PercentPvp : this.PercentPvm, 10, 500);
        return percent == 100 ? damage : Math.Max(1, (int)Math.Round(damage * (percent / 100.0)));
    }
}
