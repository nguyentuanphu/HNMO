// <copyright file="MixRatesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.GameLogic.Crafting;

namespace HNMO.GameLogic.Tests.Crafting;

/// <summary>Tests the chances and prices of the Chaos Machine.</summary>
[TestFixture]
internal class MixRatesTests
{
    /// <summary>Luck and the talisman add to the chance, up to the maximum (CRAFT-UPG10-001).</summary>
    /// <param name="percentage">The chance of the recipe.</param>
    /// <param name="luck">The bonus of luck.</param>
    /// <param name="talisman">The durability of the talisman.</param>
    /// <param name="maximum">The maximum.</param>
    /// <param name="expected">The expected chance.</param>
    [TestCase(60, 25, 5, 90, 90)]
    [TestCase(60, 25, 4, 90, 89)]
    [TestCase(60, 25, 10, 90, 90)]
    [TestCase(45, 0, 0, 90, 45)]
    [TestCase(45, 0, 10, 0, 55)]
    [TestCase(45, 0, 11, 0, 55)]
    [TestCase(90, 25, 0, 0, 100)]
    public void FixedAdditions(int percentage, int luck, int talisman, int maximum, int expected)
        => Assert.That(MixRates.GetPercentage(percentage, luck, talisman, maximum), Is.EqualTo(expected));

    /// <summary>The prices of the items add to the chance of second and third wings (CRAFT-WINGS2-001). The divisors come from the recipe, the ones here are only examples.</summary>
    [Test]
    public void AdditionsByPrice()
    {
        Assert.That(MixRates.GetPercentageByPrice(25, 90, (40_000_000, 4_000_000), (4_000_000, 40_000)), Is.EqualTo(90));
        Assert.That(MixRates.GetPercentageByPrice(0, 90, (7_999_999, 4_000_000), (79_999, 40_000)), Is.EqualTo(2));
        Assert.That(MixRates.GetPercentageByPrice(1, 40, (120_000_000, 3_000_000)), Is.EqualTo(40));
        Assert.That(MixRates.GetPercentageByPrice(5, 90), Is.EqualTo(5));
        Assert.That(MixRates.GetPercentageByPrice(5, 90, (long.MaxValue, 1)), Is.EqualTo(90));
    }

    /// <summary>The price of the items decides about chance and costs of a chaos weapon (CRAFT-CHAOS-WEAPON-001).</summary>
    /// <param name="total">The sum of the prices.</param>
    /// <param name="percentage">The expected chance.</param>
    /// <param name="price">The expected price.</param>
    [TestCase(1_100_000, 55, 550_000)]
    [TestCase(1_119_999, 55, 550_000)]
    [TestCase(19_999, 0, 0)]
    [TestCase(9_000_000_000, 100, 1_000_000)]
    public void ChaosWeapon(long total, int percentage, int price)
        => Assert.That(MixRates.GetChaosWeapon(total), Is.EqualTo((percentage, price)));

    /// <summary>The chance for a Fenrir has a maximum of 79 percent (CRAFT-FENRIR-001, CRAFT-FENRIR-GOLD-001).</summary>
    /// <param name="total">The sum of the prices.</param>
    /// <param name="expected">The expected chance.</param>
    [TestCase(950_000, 79)]
    [TestCase(799_999, 79)]
    [TestCase(789_999, 78)]
    [TestCase(9_999, 0)]
    [TestCase(9_000_000_000, 79)]
    public void Fenrir(long total, int expected) => Assert.That(MixRates.GetFenrirUpgrade(total), Is.EqualTo(expected));

    /// <summary>The Crywolf event and the talisman add to the chance of tickets (CRAFT-TICKET-BC-001).</summary>
    [Test]
    public void Tickets()
    {
        Assert.That(EventTicket.BloodCastle.GetPercentage(7, 15, 10), Is.EqualTo(100));
        Assert.That(EventTicket.BloodCastle.GetPercentage(7, 0, 0), Is.EqualTo(80));
        Assert.That(EventTicket.BloodCastle.GetPercentage(8, 0, 12), Is.EqualTo(90));
        Assert.That(EventTicket.BloodCastle.GetPrice(7), Is.EqualTo(850_000));
        Assert.That(EventTicket.DevilSquare.GetPercentage(4, 0, 0), Is.EqualTo(80));
        Assert.That(EventTicket.DevilSquare.GetPercentage(5, 15, 0), Is.EqualTo(85));
        Assert.That(EventTicket.DevilSquare.GetPrice(1), Is.EqualTo(100_000));
        Assert.That(EventTicket.IllusionTemple.GetPercentage(6, 15, 0), Is.EqualTo(80));
        Assert.That(EventTicket.IllusionTemple.GetPrice(6), Is.EqualTo(13_000_000));
        Assert.That(new[] { EventTicket.BloodCastle, EventTicket.DevilSquare, EventTicket.IllusionTemple }.Select(ticket => ticket.MaximumLevel), Is.EqualTo(new[] { 8, 7, 6 }));
    }

    /// <summary>The chances and prices of all tickets.</summary>
    [Test]
    public void AllTickets()
    {
        static (int Percentage, int Price)[] Table(EventTicket ticket)
            => Enumerable.Range(1, ticket.MaximumLevel).Select(level => (ticket.GetPercentage(level, 0, 0), ticket.GetPrice(level))).ToArray();

        Assert.That(Table(EventTicket.BloodCastle), Is.EqualTo(new[] { (80, 50_000), (80, 80_000), (80, 150_000), (80, 250_000), (80, 400_000), (80, 600_000), (80, 850_000), (80, 1_050_000) }));
        Assert.That(Table(EventTicket.DevilSquare), Is.EqualTo(new[] { (80, 100_000), (80, 200_000), (80, 400_000), (80, 700_000), (70, 1_100_000), (70, 1_600_000), (70, 2_000_000) }));
        Assert.That(Table(EventTicket.IllusionTemple), Is.EqualTo(new[] { (70, 3_000_000), (70, 5_000_000), (70, 7_000_000), (70, 9_000_000), (70, 11_000_000), (70, 13_000_000) }));
    }

    /// <summary>The prices to take off a harmony option (CRAFT-RESTORE-HARMONY-001).</summary>
    [Test]
    public void RestorePrices()
        => Assert.That(Enumerable.Range(0, 14).Select(HarmonyStones.GetRestorePrice), Is.EqualTo(new[] { 100_000, 110_000, 120_000, 130_000, 140_000, 150_000, 200_000, 220_000, 240_000, 280_000, 320_000, 360_000, 400_000, 500_000 }));
}
