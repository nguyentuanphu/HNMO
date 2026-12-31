// <copyright file="MixRates.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crafting;

/// <summary>The chances and prices of the combinations of the Chaos Machine.</summary>
public static class MixRates
{
    private const int MaximumTalismanBonus = 10;
    private const long ChaosWeaponPricePerPercent = 20_000;
    private const int ChaosWeaponCostPerPercent = 10_000;
    private const long FenrirPrice = 1_000_000;
    private const int MaximumFenrirPercentage = 79;

    /// <summary>Gets the chance of a combination with fixed additions.</summary>
    /// <param name="basePercentage">The chance of the recipe, in percent.</param>
    /// <param name="luckBonus">What the luck option of the item adds, or 0 without luck.</param>
    /// <param name="talismanDurability">The durability of the Talisman of Luck. Each piece adds 1 percent, up to 10.</param>
    /// <param name="maximum">The highest chance of the recipe, or 0 for 100 percent.</param>
    /// <returns>The chance in percent.</returns>
    public static int GetPercentage(int basePercentage, int luckBonus, int talismanDurability, int maximum)
        => Math.Min(basePercentage + luckBonus + Math.Min(talismanDurability, MaximumTalismanBonus), maximum > 0 ? maximum : 100);

    /// <summary>Gets the chance of a combination in which the prices of items add to it. Each sum is rounded down on its own.</summary>
    /// <param name="basePercentage">The chance of the recipe, in percent.</param>
    /// <param name="maximum">The highest chance, in percent.</param>
    /// <param name="prices">The sums of prices, each with the price for one percent.</param>
    /// <returns>The chance in percent.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A price per percent is zero or negative.</exception>
    public static int GetPercentageByPrice(int basePercentage, int maximum, params IEnumerable<(long Price, long PricePerPercent)> prices)
    {
        var sum = (long)basePercentage;
        foreach (var (price, pricePerPercent) in prices)
        {
            if (pricePerPercent <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(prices), pricePerPercent, "The price per percent must be greater than zero.");
            }

            sum = Math.Min(maximum, sum + Math.Min(maximum, price / pricePerPercent));
        }

        return (int)sum;
    }

    /// <summary>Gets the chance and the price for a chaos weapon or the first wings.</summary>
    /// <param name="totalPrice">The sum of the old buying prices of all items.</param>
    /// <returns>The chance in percent and the price in Zen.</returns>
    public static (int Percentage, int Price) GetChaosWeapon(long totalPrice)
    {
        var percentage = (int)Math.Clamp(totalPrice / ChaosWeaponPricePerPercent, 0, 100);
        return (percentage, percentage * ChaosWeaponCostPerPercent);
    }

    /// <summary>Gets the chance to upgrade a Horn of Fenrir.</summary>
    /// <param name="totalSellingPrice">The sum of the selling prices of the weapons or armor.</param>
    /// <returns>The chance in percent.</returns>
    public static int GetFenrirUpgrade(long totalSellingPrice) => (int)Math.Min(MaximumFenrirPercentage, totalSellingPrice * 100 / FenrirPrice);
}
