// <copyright file="ItemDurabilityFactorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests how much of its effect a damaged item keeps.
/// </summary>
[TestFixture]
internal class ItemDurabilityFactorTests
{
    /// <summary>GL-DROP-008. At exactly 30 % of 100 the single precision threshold lies just above the durability.</summary>
    /// <param name="durability">The durability.</param>
    /// <param name="expected">The factor.</param>
    [TestCase(0, 0f)]
    [TestCase(0.01, 0.5f)]
    [TestCase(19, 0.5f)]
    [TestCase(19.99, 0.5f)]
    [TestCase(20, 0.7f)]
    [TestCase(29, 0.7f)]
    [TestCase(30, 0.7f)]
    [TestCase(30.5, 0.8f)]
    [TestCase(49, 0.8f)]
    [TestCase(49.99, 0.8f)]
    [TestCase(50, 1f)]
    [TestCase(100, 1f)]
    [TestCase(250, 1f)]
    public void ADamagedItemKeepsAPartOfItsEffect(double durability, float expected)
    {
        Assert.That(FactorOf(100, durability), Is.EqualTo(expected).Within(1e-7f));
    }

    [Test]
    public void TheFactorsAreDifferencesInSinglePrecision()
    {
        Assert.That(new[] { FactorOf(100, 10), FactorOf(100, 25), FactorOf(100, 40) }, Is.EqualTo(new[] { 1f - 0.5f, 1f - 0.3f, 1f - 0.2f }));
    }

    [Test]
    public void ExactlyThirtyPercentDependsOnTheMaximum()
    {
        var lower = Enumerable.Range(1, 25).Select(i => i * 10).Where(maximum => FactorOf(maximum, maximum / 10 * 3) < 0.75f);

        Assert.That(lower, Is.EqualTo(new[] { 50, 90, 100, 170, 180, 190, 200, 210 }));
    }

    [Test]
    public void TheMaximumIncludesLevelAndBonus()
    {
        var item = new EquippedItem { BaseDurability = 80, Level = 9, IsExcellent = true };

        // The maximum is 80 + 14 + 15 = 109.
        Assert.That(ItemDurability.GetCurrentFactor(item with { Durability = 54 }), Is.EqualTo(0.8f).Within(1e-7f));
        Assert.That(ItemDurability.GetCurrentFactor(item with { Durability = 54.5 }), Is.EqualTo(1f));
    }

    [Test]
    public void PetsAndTransformationRingsHaveTheirFullEffectUntilTheyAreBroken()
    {
        var item = new EquippedItem { BaseDurability = 100, Slot = EquipmentSlots.Ring1Slot, Durability = 1 };
        EquippedItem[] exceptions =
        [
            item with { Slot = EquipmentSlots.PetSlot },
            item with { IsTrainablePet = true },
            item with { IsTransformationRing = true },
        ];

        Assert.That(ItemDurability.GetCurrentFactor(item), Is.EqualTo(0.5f));
        Assert.That(exceptions.Select(ItemDurability.GetCurrentFactor), Is.All.EqualTo(1f));
        Assert.That(exceptions.Select(exception => ItemDurability.GetCurrentFactor(exception with { Durability = 0 })), Is.All.Zero);
    }

    private static float FactorOf(int maximum, double durability)
        => ItemDurability.GetCurrentFactor(new EquippedItem { BaseDurability = maximum, Durability = durability });
}
