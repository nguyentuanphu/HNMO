// <copyright file="ElementalAdvantage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Calculates how the elements of attacker and defender change the elemental damage.
/// It stands alone, so that the calculation of the Season 9 systems can take its place.
/// </summary>
public static class ElementalAdvantage
{
    /// <summary>Gets the factor.</summary>
    /// <param name="attacker">The element of the attacker.</param>
    /// <param name="defender">The element of the defender.</param>
    /// <param name="advantagePercent">The percentage which an advantage adds. A disadvantage costs half of it.</param>
    /// <param name="damageMultiplier">The general factor.</param>
    /// <returns>The factor.</returns>
    public static double GetMultiplier(PentagramElement attacker, PentagramElement defender, int advantagePercent, double damageMultiplier)
    {
        var factor = 1.0;
        if (IsStronger(attacker, defender))
        {
            factor = 1 + (advantagePercent / 100.0);
        }
        else if (IsStronger(defender, attacker))
        {
            factor = 1 - (advantagePercent / 200.0);
        }

        return factor * damageMultiplier;
    }

    private static bool IsStronger(PentagramElement one, PentagramElement other) => (one, other) is
        (PentagramElement.Fire, PentagramElement.Darkness)
        or (PentagramElement.Darkness, PentagramElement.Wind)
        or (PentagramElement.Wind, PentagramElement.Earth)
        or (PentagramElement.Earth, PentagramElement.Water)
        or (PentagramElement.Water, PentagramElement.Fire);
}
