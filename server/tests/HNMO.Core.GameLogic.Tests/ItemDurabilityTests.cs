// <copyright file="ItemDurabilityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the maximum durability.
/// </summary>
[TestFixture]
internal class ItemDurabilityTests
{
    /// <summary>GL-DROP-007, and the levels between its samples.</summary>
    /// <param name="level">The item level.</param>
    /// <param name="expected">The maximum durability of the excellent item.</param>
    [TestCase(0, 95)]
    [TestCase(1, 96)]
    [TestCase(2, 97)]
    [TestCase(3, 98)]
    [TestCase(4, 99)]
    [TestCase(5, 101)]
    [TestCase(6, 103)]
    [TestCase(7, 105)]
    [TestCase(8, 107)]
    [TestCase(9, 109)]
    [TestCase(10, 112)]
    [TestCase(11, 116)]
    [TestCase(12, 121)]
    [TestCase(13, 127)]
    [TestCase(14, 134)]
    [TestCase(15, 142)]
    public void TheLevelRaisesTheMaximum(int level, int expected)
    {
        Assert.That(ItemDurability.GetMaximumOfOnePiece(new PricedItem { BaseDurability = 80, Level = level, IsExcellent = true }), Is.EqualTo(expected));
    }

    [TestCase(false, false, 80)]
    [TestCase(true, false, 95)]
    [TestCase(false, true, 100)]
    [TestCase(true, true, 100)]
    public void OnlyTheHigherBonusCounts(bool isExcellent, bool isAncient, int expected)
    {
        var item = new PricedItem { BaseDurability = 80, IsExcellent = isExcellent, IsAncient = isAncient };

        Assert.That(ItemDurability.GetMaximumOfOnePiece(item), Is.EqualTo(expected));
    }

    [TestCase(207, 254)]
    [TestCase(208, 255)]
    [TestCase(209, 255)]
    public void TheMaximumIsLimited(int durability, int expected)
    {
        Assert.That(ItemDurability.GetMaximumOfOnePiece(new PricedItem { BaseDurability = durability, Level = 15 }), Is.EqualTo(expected));
    }

    [Test]
    public void OtherItemsHaveAFixedMaximum()
    {
        Assert.That(ItemDurability.GetMaximumOfOnePiece(new PricedItem { IsWearable = false, BaseDurability = 50, Level = 16 }), Is.EqualTo(1));
        Assert.That(ItemDurability.GetMaximumOfOnePiece(new PricedItem { IsTrainablePet = true, BaseDurability = 50, Level = 60 }), Is.EqualTo(255));
    }

    [Test]
    public void HigherLevelsAreAnError()
    {
        Assert.That(() => ItemDurability.GetMaximumOfOnePiece(new PricedItem { Level = 16 }), Throws.TypeOf<IndexOutOfRangeException>());
    }
}
