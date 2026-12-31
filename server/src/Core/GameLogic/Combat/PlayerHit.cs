// <copyright file="PlayerHit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Calculates what a hit does to a player.
/// </summary>
public static class PlayerHit
{
    /// <summary>Applies a hit.</summary>
    /// <param name="realm">The realm. Only Season 9 has scroll effects.</param>
    /// <param name="hit">The hit.</param>
    /// <param name="vitals">The values of the player before the hit.</param>
    /// <param name="scrolls">The active scroll effects.</param>
    /// <param name="isInChaosCastle">Whether the player is in a chaos castle event, which shows no burst.</param>
    /// <returns>The values after the hit.</returns>
    public static PlayerHitResult Apply(RealmKind realm, HitInfo hit, PlayerVitals vitals, ScrollEffects scrolls = default, bool isInChaosCastle = false)
    {
        var activeScrolls = realm == RealmKind.SeasonNine ? scrolls : default;
        var healthLoss = activeScrolls.AbsorbsHealthDamage ? 0 : hit.HealthDamage;
        var difference = (double)vitals.Shield - hit.ShieldDamage;
        var remainder = difference >= int.MaxValue ? int.MaxValue : difference <= int.MinValue + 1 ? int.MinValue + 1 : (int)difference;
        var showsBurst = false;
        if (remainder < 0)
        {
            healthLoss += (uint)-remainder;
            showsBurst = vitals.Shield > 0 && !isInChaosCastle && healthLoss > vitals.MaximumHealth * vitals.BurstRatio;
        }

        float shield = Math.Max(0, remainder);
        if (activeScrolls.ShieldBurnPercent is { } percent)
        {
            shield = Math.Max(0, shield - GetShieldBurn(shield, percent));
        }

        return new(healthLoss, shield, vitals.Mana - hit.ManaToll, showsBurst);
    }

    /// <summary>Gets how much shield the shield burn of Season 9 takes.</summary>
    /// <param name="shield">The current shield.</param>
    /// <param name="percent">The percentage; at least 1 and at most 100 count.</param>
    /// <returns>The amount, rounded up.</returns>
    public static int GetShieldBurn(float shield, int percent) => (int)Math.Ceiling(shield * Math.Clamp(percent, 1, 100) / 100.0);
}
