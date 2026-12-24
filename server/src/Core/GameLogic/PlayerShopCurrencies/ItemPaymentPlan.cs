// <copyright file="ItemPaymentPlan.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

/// <summary>Chooses the items with which a price is paid exactly.</summary>
public static class ItemPaymentPlan
{
    /// <summary>Chooses the items. For each amount the first way counts which leads to it, in the order of the items.</summary>
    /// <param name="worths">What each item is worth, and whether a part of it can be taken.</param>
    /// <param name="price">The price.</param>
    /// <param name="parts">The numbers of the chosen items, and what is taken of each one.</param>
    /// <returns>Whether it's possible.</returns>
    public static ShopPaymentResult Choose(IReadOnlyList<(int Worth, bool CanSplit)> worths, int price, out IReadOnlyList<(int Index, int Amount)> parts)
    {
        parts = [];
        if (worths.Sum(x => (long)x.Worth) < price)
        {
            return ShopPaymentResult.LackOfCurrency;
        }

        // The last part with which each sum was reached first. Nothing is needed for 0.
        var ways = new (int Index, int Amount)?[price + 1];
        ways[0] = (-1, 0);
        for (var index = 0; index < worths.Count && ways[price] is null; index++)
        {
            var (worth, canSplit) = worths[index];
            int? before = null;
            for (var sum = 0; sum <= price; sum++)
            {
                if (ways[sum] is { } way && way.Index < index)
                {
                    before = sum;
                }
                else if (ways[sum] is null)
                {
                    var amount = canSplit ? sum - (before ?? sum - worth - 1) : worth;
                    if (amount <= worth && amount <= sum && ways[sum - amount] is { } previous && previous.Index < index)
                    {
                        ways[sum] = (index, amount);
                    }
                }
            }
        }

        if (ways[price] is null)
        {
            return ShopPaymentResult.ExactAmountNotPayable;
        }

        var chosen = new List<(int Index, int Amount)>();
        for (var sum = price; sum > 0; sum -= chosen[^1].Amount)
        {
            chosen.Add(ways[sum]!.Value);
        }

        chosen.Reverse();
        parts = chosen;
        return ShopPaymentResult.Success;
    }
}
