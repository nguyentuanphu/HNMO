// <copyright file="ItemPaymentPlanTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlayerShopCurrencies;

using HNMO.GameLogic.PlayerShopCurrencies;

/// <summary>Tests which items pay a price.</summary>
[TestFixture]
internal sealed class ItemPaymentPlanTests
{
    /// <summary>CUR-DP-01 and CUR-DP-02, and what happens with stacks.</summary>
    /// <param name="items">What the items are worth. A stack, of which a part can be taken, has an s.</param>
    /// <param name="price">The price.</param>
    /// <param name="expected">The numbers of the items and what is taken, or the result.</param>
    [TestCase("10 20 1s 1s 1s 30", 23, "1:20 2:1 3:1 4:1")]
    [TestCase("30 10", 15, "ExactAmountNotPayable")]
    [TestCase("1s", 2, "LackOfCurrency")]
    [TestCase("", 1, "LackOfCurrency")]
    [TestCase("5s 5s", 7, "0:5 1:2")]
    [TestCase("5s 10", 13, "0:3 1:10")]
    [TestCase("5s 10 3s", 16, "0:5 1:10 2:1")]
    [TestCase("10 10 10 30", 30, "0:10 1:10 2:10")]
    [TestCase("30 7s", 7, "1:7")]
    [TestCase("255s", 254, "0:254")]
    [TestCase("10 5s", 5, "1:5")]
    public void Choose(string items, int price, string expected)
    {
        var worths = items.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => (int.Parse(x.TrimEnd('s'), null), x.EndsWith('s'))).ToList();
        var result = ItemPaymentPlan.Choose(worths, price, out var parts);
        Assert.That(result == ShopPaymentResult.Success ? string.Join(' ', parts.Select(x => $"{x.Index}:{x.Amount}")) : result.ToString(), Is.EqualTo(expected));
        Assert.That(parts.Count > 0, Is.EqualTo(result == ShopPaymentResult.Success));
    }

    /// <summary>Whatever the items are: it's found out whether a price can be paid, exactly that is paid, and at most one stack is split.</summary>
    [Test]
    public void AllPrices()
    {
        var random = new Random(82);
        for (var round = 0; round < 300; round++)
        {
            var worths = Enumerable.Range(0, random.Next(1, 7)).Select(_ => random.Next(2) == 0 ? (random.Next(1, 4) * 10, false) : (random.Next(1, 8), true)).ToList();
            var possible = new HashSet<int> { 0 };
            foreach (var (worth, canSplit) in worths)
            {
                possible.UnionWith(possible.SelectMany(x => canSplit ? Enumerable.Range(x, worth + 1) : [x + worth]).ToList());
            }

            var total = worths.Sum(x => x.Item1);
            for (var price = 1; price <= total + 1; price++)
            {
                var result = ItemPaymentPlan.Choose(worths, price, out var parts);
                Assert.That(result, Is.EqualTo(price > total ? ShopPaymentResult.LackOfCurrency : possible.Contains(price) ? ShopPaymentResult.Success : ShopPaymentResult.ExactAmountNotPayable));
                if (result == ShopPaymentResult.Success)
                {
                    Assert.That(parts.Sum(x => x.Amount), Is.EqualTo(price));
                    Assert.That(parts.Select(x => x.Index), Is.Ordered.Ascending.And.Unique);
                    Assert.That(parts.Where(x => x.Amount != worths[x.Index].Item1).Select(x => worths[x.Index].Item2), Is.EqualTo(new[] { true }).Or.Empty);
                }
            }
        }
    }
}
