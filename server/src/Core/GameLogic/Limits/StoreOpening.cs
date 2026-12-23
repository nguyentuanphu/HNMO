// <copyright file="StoreOpening.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The rule for opening a personal store.</summary>
public static class StoreOpening
{
    /// <summary>The level which a character needs for an own store.</summary>
    public const int MinimumLevel = 6;

    /// <summary>Checks the level of the player and the items. An empty store can be opened.</summary>
    /// <param name="level">The level of the character.</param>
    /// <param name="items">The items in the store.</param>
    /// <returns>The answer.</returns>
    public static StoreOpeningResult Check(int level, IReadOnlyCollection<StoreItem> items)
    {
        if (level < MinimumLevel || items.Any(item => !item.HasPrice || item.HasHarmonyOption))
        {
            return StoreOpeningResult.Refused;
        }

        return items.All(item => item.HasAllowedCurrency) ? StoreOpeningResult.Allowed : StoreOpeningResult.CurrencyNotAllowed;
    }
}
