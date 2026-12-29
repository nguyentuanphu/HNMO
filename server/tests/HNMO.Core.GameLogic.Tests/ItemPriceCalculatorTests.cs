// <copyright file="ItemPriceCalculatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// Tests the prices of items.
/// </summary>
[TestFixture]
internal class ItemPriceCalculatorTests
{
    private const long Limit = 3_000_000_000;

    /// <summary>GL-DROP-013.</summary>
    [Test]
    public void AutomaticPriceOfArmor()
    {
        var calculator = new ItemPriceCalculator();
        var item = new PricedItem { DropLevel = 50, Level = 9, IsExcellent = true, BaseDurability = 80, Durability = 109, HasLuck = true };
        var full = item with { OptionLevel = 4, ExcellentOptionCount = 1 };

        Assert.That(calculator.CalculateBasePrice(full), Is.EqualTo(721_727));
        Assert.That(calculator.CalculateBuyingPrice(item), Is.EqualTo(902_158));
        Assert.That(calculator.CalculateBuyingPrice(full), Is.EqualTo(11_908_484));
        Assert.That(calculator.CalculateFinalBuyingPrice(full), Is.EqualTo(11_908_400));
        Assert.That(calculator.CalculateSellingPrice(full), Is.EqualTo(3_969_400));
    }

    /// <summary>All prices of a simple, half worn item (NPC-PRICE-SELL-REPAIR-001 of the actions).</summary>
    [Test]
    public void AllPricesOfAWornItem()
    {
        var calculator = new ItemPriceCalculator();
        var worn = new PricedItem { DropLevel = 20, Durability = 25, BaseDurability = 50, IsWearable = true };

        Assert.That(calculator.CalculateFinalBuyingPrice(worn), Is.EqualTo(3100));
        Assert.That(calculator.CalculateSellingPrice(worn with { Durability = 50 }), Is.EqualTo(1000));
        Assert.That(calculator.CalculateSellingPrice(worn), Is.EqualTo(720));
        Assert.That(calculator.CalculateRepairPrice(worn, true), Is.EqualTo(260));
        Assert.That(calculator.CalculateRepairPrice(worn, false), Is.EqualTo(660));
    }

    /// <summary>GL-DROP-014.</summary>
    [Test]
    public void AutomaticPriceOfWings()
    {
        var calculator = new ItemPriceCalculator();
        var item = new PricedItem { DropLevel = 100, Level = 15, IsWing = true, IsExcellent = true, ExcellentOptionCount = 2, BaseDurability = 200, Durability = 255 };

        Assert.That(calculator.CalculateBasePrice(item), Is.EqualTo(1_850_373_125));
        Assert.That(calculator.CalculateBuyingPrice(item), Is.EqualTo(3_000_000_000));
        Assert.That(calculator.CalculateSellingPrice(item), Is.EqualTo(1_000_000_000));
    }

    [TestCase(4, 0)]
    [TestCase(5, 4)]
    [TestCase(6, 10)]
    [TestCase(7, 25)]
    [TestCase(8, 45)]
    [TestCase(9, 65)]
    [TestCase(10, 95)]
    [TestCase(11, 135)]
    [TestCase(12, 185)]
    [TestCase(13, 245)]
    [TestCase(14, 305)]
    [TestCase(15, 365)]
    [TestCase(16, 0)]
    public void HighLevelsRaiseTheAutomaticPrice(int level, int raise)
    {
        long dropLevel = 40 + (3 * level) + raise;

        Assert.That(new ItemPriceCalculator().CalculateBasePrice(new PricedItem { DropLevel = 40, Level = level }), Is.EqualTo(((dropLevel + 40) * dropLevel * dropLevel / 8) + 100));
    }

    [Test]
    public void HugeDropLevelsReachTheLimit()
    {
        Assert.That(new ItemPriceCalculator().CalculateBasePrice(new PricedItem { DropLevel = 1_000_000 }), Is.EqualTo(Limit));
        Assert.That(new ItemPriceCalculator().CalculateBasePrice(new PricedItem { DropLevel = 1_000_000, IsWing = true, Level = 15 }), Is.EqualTo(Limit));
    }

    /// <summary>GL-DROP-029: the drop level of a formula leaves out the raise of high levels, the automatic price doesn't.</summary>
    [Test]
    public void AFormulaGetsTheRaisedDropLevel()
    {
        var formulas = new Formulas(1234);
        var item = new PricedItem
        {
            DropLevel = 50,
            Level = 9,
            IsExcellent = true,
            Durability = 12.5,
            BaseDurability = 30,
            Value = 7,
            OptionLevel = 2,
            OptionCount = 5,
            HealthRecoveryOptionLevel = 3,
            PriceDefinition = new ItemPriceRule { BasePriceFormula = "a formula" },
        };

        Assert.That(new ItemPriceCalculator(formulas).CalculateBasePrice(item), Is.EqualTo(1234));
        Assert.That(formulas.Calls.Single(), Is.EqualTo(("a formula", new ItemPriceVariables(9, 13, 30, 7, 102, 2, 5, 3, 721_727))));
    }

    [Test]
    public void AFixedPriceComesBeforeTheFormulaAndThatBeforeTheAutomaticPrice()
    {
        var formulas = new Formulas(-7_000_000_000);
        var calculator = new ItemPriceCalculator(formulas);
        var both = new ItemPriceRule { PricePerLevel = new Dictionary<int, long> { [2] = 500, [3] = 7_000_000_000 }, BasePriceFormula = "x" };

        Assert.That(calculator.CalculateBasePrice(new PricedItem { Level = 2, PriceDefinition = both }), Is.EqualTo(500));
        Assert.That(calculator.CalculateBasePrice(new PricedItem { Level = 3, PriceDefinition = both }), Is.EqualTo(Limit));
        Assert.That(formulas.Calls, Is.Empty);
        Assert.That(calculator.CalculateBasePrice(new PricedItem { Level = 1, PriceDefinition = both }), Is.EqualTo(-Limit));
        Assert.That(calculator.CalculateBasePrice(new PricedItem { DropLevel = 10, PriceDefinition = new ItemPriceRule { BasePriceFormula = " " } }), Is.EqualTo(725));
        Assert.That(() => new ItemPriceCalculator().CalculateBasePrice(new PricedItem { PriceDefinition = both }), Throws.InvalidOperationException);
    }

    [TestCase(ItemPriceQuantityScaling.None, 12.2, 40, false, 1000)]
    [TestCase(ItemPriceQuantityScaling.PerPiece, 12.2, 40, false, 13_000)]
    [TestCase(ItemPriceQuantityScaling.PerPiece, 300, 40, false, 255_000)]
    [TestCase(ItemPriceQuantityScaling.PerPiece, 0, 40, false, 0)]
    [TestCase(ItemPriceQuantityScaling.ByFillRatio, 12.2, 40, false, 325)]
    [TestCase(ItemPriceQuantityScaling.ByFillRatio, 12.2, 7, false, 1857)]
    [TestCase(ItemPriceQuantityScaling.ByFillRatio, 12, 0, false, 1000)]
    [TestCase(ItemPriceQuantityScaling.None, 12, 1, true, 12_000)]
    [TestCase(ItemPriceQuantityScaling.None, 12, 0, true, 12_000)]
    [TestCase(ItemPriceQuantityScaling.None, 12, 2, true, 1000)]
    [TestCase(ItemPriceQuantityScaling.None, 12, 1, false, 1000)]
    [TestCase(ItemPriceQuantityScaling.None, 1, 1, true, 1000)]
    [TestCase(ItemPriceQuantityScaling.None, 0, 1, true, 1000)]
    [TestCase(ItemPriceQuantityScaling.PerPiece, 12, 1, true, 12_000)]
    public void TheDurabilityScalesThePrice(ItemPriceQuantityScaling quantity, double durability, int baseDurability, bool isStackable, long expected)
    {
        var item = Priced(1000, ItemPriceModifiers.All, quantity) with { Durability = durability, BaseDurability = baseDurability, IsStackable = isStackable };

        Assert.That(new ItemPriceCalculator().CalculateBuyingPrice(item), Is.EqualTo(expected));
    }

    /// <summary>A stack without a durability of its kind of item scales by its durability.</summary>
    [Test]
    public void AStackWithoutBaseDurabilityHasNoFillRatio()
    {
        var item = Priced(1000, ItemPriceModifiers.All, ItemPriceQuantityScaling.ByFillRatio) with { Durability = 12, IsStackable = true };

        Assert.That(new ItemPriceCalculator().CalculateBuyingPrice(item), Is.EqualTo(12_000));
    }

    [Test]
    public void QuantitiesReachTheLimit()
    {
        var item = Priced(Limit, ItemPriceModifiers.All, ItemPriceQuantityScaling.PerPiece) with { Durability = 255, BaseDurability = 100 };

        Assert.That(new ItemPriceCalculator().CalculateBuyingPrice(item), Is.EqualTo(Limit));
    }

    [TestCase(ItemPriceModifiers.Skill, 2527)]
    [TestCase(ItemPriceModifiers.Luck, 1263)]
    [TestCase(ItemPriceModifiers.Option, 2426)]
    [TestCase(ItemPriceModifiers.WingOption, 1578)]
    [TestCase(ItemPriceModifiers.Excellent, 8088)]
    [TestCase(ItemPriceModifiers.None, 1011)]
    public void EachModifierCanBeEnabled(ItemPriceModifiers modifiers, long expected)
    {
        var item = Priced(1011, modifiers) with { HasSkill = true, HasLuck = true, OptionLevel = 2, WingOptionCount = 2, ExcellentOptionCount = 3 };

        Assert.That(new ItemPriceCalculator().CalculateBuyingPrice(item), Is.EqualTo(expected));
    }

    [TestCase(0, 1000)]
    [TestCase(1, 1600)]
    [TestCase(2, 2400)]
    [TestCase(3, 3800)]
    [TestCase(4, 6600)]
    [TestCase(5, 12_200)]
    [TestCase(1000, Limit)]
    [TestCase(5000, Limit)]
    public void EachOptionLevelRaisesThePrice(int level, long expected)
    {
        Assert.That(new ItemPriceCalculator().CalculateBuyingPrice(Priced(1000) with { OptionLevel = level }), Is.EqualTo(expected));
    }

    /// <summary>The factor of the option isn't exact, so some prices are 1 lower than with exact fractions.</summary>
    [Test]
    public void TheOptionFactorIsADouble()
    {
        var calculator = new ItemPriceCalculator();

        Assert.That(calculator.CalculateBuyingPrice(Priced(90) with { OptionLevel = 2 }), Is.EqualTo(215));
        Assert.That(calculator.CalculateFinalBuyingPrice(new PricedItem { DropLevel = 120, HasLuck = true, OptionLevel = 2 }), Is.EqualTo(864_200));
    }

    [Test]
    public void TheGuardianOptionIsAppliedLastAndAlways()
    {
        var item = Priced(1000, ItemPriceModifiers.None) with { HasGuardianOption = true };

        Assert.That(new ItemPriceCalculator().CalculateBuyingPrice(item), Is.EqualTo(1160));
        Assert.That(new ItemPriceCalculator().CalculateBuyingPrice(Priced(11) with { HasGuardianOption = true, ExcellentOptionCount = 1 }), Is.EqualTo(25));
    }

    [TestCase(0, 0)]
    [TestCase(99, 99)]
    [TestCase(100, 100)]
    [TestCase(109, 100)]
    [TestCase(999, 990)]
    [TestCase(1000, 1000)]
    [TestCase(1099, 1000)]
    [TestCase(-1234, -1234)]
    public void PricesAreRoundedDown(long price, long expected)
    {
        Assert.That(new ItemPriceCalculator().CalculateFinalBuyingPrice(Priced(price)), Is.EqualTo(expected));
    }

    /// <summary>GL-DROP-015, and items for which the durability doesn't matter.</summary>
    /// <param name="durability">The durability.</param>
    /// <param name="isPet">Whether the item is a pet.</param>
    /// <param name="isWearable">Whether the item can be worn.</param>
    /// <param name="rounding">The kind of rounding.</param>
    /// <param name="expected">The selling price.</param>
    [TestCase(25, false, true, ItemPriceRounding.Default, 55_000)]
    [TestCase(0, false, true, ItemPriceRounding.Default, 40_000)]
    [TestCase(99.5, false, true, ItemPriceRounding.Default, 99_700)]
    [TestCase(100, false, true, ItemPriceRounding.Default, 100_000)]
    [TestCase(200, false, true, ItemPriceRounding.Default, 100_000)]
    [TestCase(25, true, true, ItemPriceRounding.Default, 100_000)]
    [TestCase(0, false, false, ItemPriceRounding.Default, 100_000)]
    [TestCase(25, false, true, ItemPriceRounding.Tens, 100_000)]
    public void DamagedItemsSellForLess(double durability, bool isPet, bool isWearable, ItemPriceRounding rounding, long expected)
    {
        var item = new PricedItem
        {
            Durability = durability,
            BaseDurability = 100,
            IsTrainablePet = isPet,
            IsWearable = isWearable,
            PriceDefinition = new ItemPriceRule { PricePerLevel = new Dictionary<int, long> { [0] = 300_000 }, SellingPriceRounding = rounding },
        };

        Assert.That(new ItemPriceCalculator().CalculateSellingPrice(item), Is.EqualTo(expected));
    }

    /// <summary>The loss counts from the maximum with level and bonus, and its share has single precision.</summary>
    /// <param name="price">The buying price.</param>
    /// <param name="level">The item level.</param>
    /// <param name="baseDurability">The durability of this kind of item.</param>
    /// <param name="durability">The durability.</param>
    /// <param name="expected">The selling price.</param>
    [TestCase(900_000, 15, 100, 100, 231_100)]
    [TestCase(6_955_644, 12, 82, 18, 1_130_900)]
    [TestCase(8_032_972, 11, 98, 130, 2_629_700)]
    [TestCase(745_126, 9, 96, 45, 153_000)]
    public void DamagedExcellentItemsWithALevelSellForLess(long price, int level, int baseDurability, double durability, long expected)
    {
        var item = Priced(price, level: level) with { Level = level, IsExcellent = true, BaseDurability = baseDurability, Durability = durability };

        Assert.That(new ItemPriceCalculator().CalculateSellingPrice(item), Is.EqualTo(expected));
    }

    [TestCase(ItemPriceRounding.Default, 3700)]
    [TestCase(ItemPriceRounding.Tens, 3790)]
    public void SellingPricesAreRounded(ItemPriceRounding rounding, long expected)
    {
        var item = new PricedItem
        {
            IsWearable = false,
            PriceDefinition = new ItemPriceRule { PricePerLevel = new Dictionary<int, long> { [0] = 11_398 }, SellingPriceRounding = rounding },
        };

        Assert.That(new ItemPriceCalculator().CalculateSellingPrice(item), Is.EqualTo(expected));
    }

    /// <summary>GL-DROP-016, and the prices of pets, damaged and undamaged items.</summary>
    /// <param name="price">The buying price.</param>
    /// <param name="isPet">Whether the item is a pet.</param>
    /// <param name="durability">The durability.</param>
    /// <param name="merchant">The price of a merchant.</param>
    /// <param name="inventory">The price in the inventory.</param>
    [TestCase(900_000, false, 0, 53_800, 134_500)]
    [TestCase(900_000, false, 50, 19_200, 48_000)]
    [TestCase(900_000, false, 49.1, 19_200, 48_000)]
    [TestCase(900_000, false, 100, 1, 2)]
    [TestCase(900_000, true, 0, 175_300, 438_300)]
    [TestCase(900_000, true, 255, 1, 2)]
    [TestCase(300_638_100, false, 0, 4_206_600, 10_516_700)]
    [TestCase(3_000_000_000, false, 0, 11_879_300, 29_698_400)]
    [TestCase(3_000_000_000, true, 0, 16_970_500, 42_426_400)]
    public void RepairPrices(long price, bool isPet, double durability, long merchant, long inventory)
    {
        var item = Priced(price) with { IsTrainablePet = isPet, Durability = durability, BaseDurability = 100 };

        Assert.That(new ItemPriceCalculator().CalculateRepairPrice(item, true), Is.EqualTo(merchant));
        Assert.That(new ItemPriceCalculator().CalculateRepairPrice(item, false), Is.EqualTo(inventory));
    }

    /// <summary>The price is rounded at each step, the maximum includes level and bonus, and the roots have single precision.</summary>
    /// <param name="price">The buying price before rounding.</param>
    /// <param name="level">The item level.</param>
    /// <param name="isAncient">Whether the item is an ancient one instead of an excellent one.</param>
    /// <param name="baseDurability">The durability of this kind of item.</param>
    /// <param name="durability">The durability.</param>
    /// <param name="npcDiscount">Whether a merchant repairs it.</param>
    /// <param name="expected">The repair price.</param>
    [TestCase(1_662_573, 15, true, 105, 54, false, 104_400)]
    [TestCase(2_706_417, 5, false, 81, 16, false, 185_000)]
    [TestCase(2_823_853, 9, false, 57, 1, true, 89_500)]
    [TestCase(1_471_147, 1, true, 43, 36, false, 60_700)]
    [TestCase(1196, 10, false, 103, 23, false, 510)]
    [TestCase(2997, 1, false, 26, 23, false, 580)]
    public void RepairPricesOfItemsWithLevelAndBonus(long price, int level, bool isAncient, int baseDurability, double durability, bool npcDiscount, long expected)
    {
        var item = Priced(price, level: level) with
        {
            Level = level,
            IsAncient = isAncient,
            IsExcellent = !isAncient,
            BaseDurability = baseDurability,
            Durability = durability,
        };

        Assert.That(new ItemPriceCalculator().CalculateRepairPrice(item, npcDiscount), Is.EqualTo(expected));
    }

    [Test]
    public void ItemsWithoutDurabilityAreRepairedForFree()
    {
        Assert.That(new ItemPriceCalculator().CalculateRepairPrice(Priced(900_000), false), Is.Zero);
    }

    /// <summary>Compares the prices of random items with exact fractions, and checks what must always hold.</summary>
    [Test]
    public void RandomPrices()
    {
        var input = new Random(22);
        var calculator = new ItemPriceCalculator();
        for (var round = 0; round < 50_000; round++)
        {
            var item = new PricedItem
            {
                DropLevel = input.Next(0, 200),
                Level = input.Next(0, 16),
                IsExcellent = input.Next(2) == 0,
                IsWing = input.Next(4) == 0,
                HasSkill = input.Next(2) == 0,
                HasLuck = input.Next(2) == 0,
                HasGuardianOption = input.Next(4) == 0,
                WingOptionCount = input.Next(0, 3),
                ExcellentOptionCount = input.Next(0, 4),
                BaseDurability = input.Next(1, 200),
            };
            item = item with { Durability = input.Next(0, ItemDurability.GetMaximumOfOnePiece(item) + 1) };

            var price = (decimal)calculator.CalculateBasePrice(item);
            decimal[] factors =
            [
                item.HasSkill ? 1.5m : 0,
                item.HasLuck ? 0.25m : 0,
                .. Enumerable.Repeat(0.25m, item.WingOptionCount),
                .. Enumerable.Repeat(1m, item.ExcellentOptionCount),
                item.HasGuardianOption ? 0.16m : 0,
            ];
            foreach (var factor in factors)
            {
                price = Math.Min(Limit, price + decimal.Floor(price * factor));
            }

            Assert.That(calculator.CalculateBuyingPrice(item), Is.EqualTo((long)price));
            var final = calculator.CalculateFinalBuyingPrice(item);
            Assert.That(final, Is.InRange(price - 99, price));
            Assert.That(calculator.CalculateSellingPrice(item), Is.InRange((price / 3 * 0.4m) - 101, price / 3));
            Assert.That(calculator.CalculateRepairPrice(item, true), Is.InRange(1, calculator.CalculateRepairPrice(item, false)));
        }
    }

    /// <summary>Repair cost never goes negative when durability exceeds the computed maximum.</summary>
    [Test]
    public void RepairPriceIsClampedNonNegative()
    {
        var calculator = new ItemPriceCalculator();
        var overDurable = new PricedItem { DropLevel = 20, Durability = 200, BaseDurability = 50, IsWearable = true };
        Assert.Multiple(() =>
        {
            Assert.That(calculator.CalculateRepairPrice(overDurable, true), Is.GreaterThanOrEqualTo(0));
            Assert.That(calculator.CalculateRepairPrice(overDurable, false), Is.GreaterThanOrEqualTo(0));
        });
    }

    private static PricedItem Priced(long price, ItemPriceModifiers modifiers = ItemPriceModifiers.All, ItemPriceQuantityScaling quantity = ItemPriceQuantityScaling.None, int level = 0)
    {
        var prices = new Dictionary<int, long> { [level] = price };
        return new PricedItem { PriceDefinition = new ItemPriceRule { PricePerLevel = prices, Modifiers = modifiers, Quantity = quantity } };
    }

    private sealed class Formulas(long result) : IItemPriceFormulaEvaluator
    {
        public List<(string Formula, ItemPriceVariables Variables)> Calls { get; } = [];

        public long Evaluate(string formula, ItemPriceVariables variables)
        {
            this.Calls.Add((formula, variables));
            return result;
        }
    }
}
