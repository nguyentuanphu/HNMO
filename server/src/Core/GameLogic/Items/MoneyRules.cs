// <copyright file="MoneyRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Changes the money of a storage.
/// </summary>
public static class MoneyRules
{
    /// <summary>Adds an amount, unless the result is negative. A result above <see cref="int.MaxValue"/> counts as negative.</summary>
    /// <param name="money">The money of the storage.</param>
    /// <param name="value">The amount.</param>
    /// <returns><c>true</c> if the money changed to the result.</returns>
    public static bool TryAdd(ref int money, int value) => TryChange(ref money, unchecked(money + value));

    /// <summary>Removes an amount, unless the result is negative. A result above <see cref="int.MaxValue"/> counts as negative.</summary>
    /// <param name="money">The money of the storage.</param>
    /// <param name="value">The amount.</param>
    /// <returns><c>true</c> if the money changed to the result.</returns>
    public static bool TryRemove(ref int money, int value) => TryChange(ref money, unchecked(money - value));

    private static bool TryChange(ref int money, int result)
    {
        if (result < 0)
        {
            return false;
        }

        money = result;
        return true;
    }
}
