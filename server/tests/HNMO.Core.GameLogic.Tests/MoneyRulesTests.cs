// <copyright file="MoneyRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests adding and removing the money of a storage.
/// </summary>
[TestFixture]
internal class MoneyRulesTests
{
    [TestCase(100, 50, true, 150)]
    [TestCase(100, -100, true, 0)]
    [TestCase(100, -101, false, 100)]
    [TestCase(int.MaxValue, 0, true, int.MaxValue)]
    [TestCase(int.MaxValue, 1, false, int.MaxValue)]
    [TestCase(0, int.MinValue, false, 0)]
    public void MoneyIsAddedUnlessTheResultIsNegative(int money, int value, bool expected, int result)
    {
        Assert.That(MoneyRules.TryAdd(ref money, value), Is.EqualTo(expected));
        Assert.That(money, Is.EqualTo(result));
    }

    [TestCase(100, 100, true, 0)]
    [TestCase(100, 101, false, 100)]
    [TestCase(100, -5, true, 105)]
    [TestCase(int.MaxValue, -1, false, int.MaxValue)]
    [TestCase(0, int.MinValue, false, 0)]
    public void MoneyIsRemovedUnlessTheResultIsNegative(int money, int value, bool expected, int result)
    {
        Assert.That(MoneyRules.TryRemove(ref money, value), Is.EqualTo(expected));
        Assert.That(money, Is.EqualTo(result));
    }
}
