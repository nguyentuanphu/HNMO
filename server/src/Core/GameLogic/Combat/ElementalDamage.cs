// <copyright file="ElementalDamage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Calculates the additional damage of pentagrams.
/// </summary>
public static class ElementalDamage
{
    /// <summary>Gets the additional damage.</summary>
    /// <param name="clash">The pentagrams.</param>
    /// <param name="isPvp">Whether players fight against each other.</param>
    /// <returns>The damage; 0 if the defense is at least as high as the attack.</returns>
    public static int Get(PentagramClash clash, bool isPvp)
    {
        if (clash.AttackerElement == PentagramElement.Undefined)
        {
            return 0;
        }

        var (attacker, defender) = (clash.Attacker, clash.Defender);
        var attack = isPvp ? Sum(attacker, 0, 20, 120) : Sum(attacker, 0);
        var defense = isPvp ? Sum(defender, 50, 70, 170) : Sum(defender, 50);
        return attack > defense ? Math.Max(0, (int)Math.Round((attack - defense) * GetMultiplier(clash, isPvp))) : 0;
    }

    /// <summary>Gets the factor of the difference between attack and defense.</summary>
    /// <param name="clash">The pentagrams.</param>
    /// <param name="isPvp">Whether players fight against each other.</param>
    /// <returns>The factor.</returns>
    public static double GetMultiplier(PentagramClash clash, bool isPvp)
    {
        var (attacker, defender) = (clash.Attacker, clash.Defender);
        var multiplier = ElementalAdvantage.GetMultiplier(clash.AttackerElement, clash.DefenderElement, clash.AdvantagePercent, clash.DamageMultiplier);
        if (clash.DefenderElement != PentagramElement.Undefined)
        {
            var against = (int)clash.DefenderElement - 1;
            multiplier *= 1 + (Sum(attacker, 10 + against, 110 + against) / 100.0);
            if (defender is not null)
            {
                var from = (int)clash.AttackerElement - 1;
                multiplier *= Math.Max(0, 1 - (Sum(defender, 60 + from, 160 + from) / 100.0));
            }
        }

        if (isPvp)
        {
            multiplier *= 1 + (Sum(attacker, 140) / 100.0);
            multiplier *= Math.Max(0, 1 - (Sum(defender, 90, 190) / 100.0));
        }

        return multiplier;
    }

    private static int Sum(IPentagramOptions? pentagram, params ReadOnlySpan<int> optionIndexes)
    {
        var sum = 0;
        foreach (var index in optionIndexes)
        {
            sum += pentagram?.GetSum(index) ?? 0;
        }

        return sum;
    }
}
