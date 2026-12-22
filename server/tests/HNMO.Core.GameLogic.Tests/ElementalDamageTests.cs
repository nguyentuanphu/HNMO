// <copyright file="ElementalDamageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the additional damage of pentagrams.
/// </summary>
[TestFixture]
internal class ElementalDamageTests
{
    /// <summary>GL-COMBAT-024.</summary>
    [Test]
    public void AdvantageBetweenPlayers()
    {
        var clash = new PentagramClash(PentagramElement.Fire, new Options((0, 300), (140, 10)), PentagramElement.Darkness, new Options((50, 100), (90, 5)));

        Assert.That(ElementalDamage.GetMultiplier(clash, true), Is.EqualTo(1.2017499999999999));
        Assert.That(ElementalDamage.Get(clash, true), Is.EqualTo(240));
    }

    /// <summary>GL-COMBAT-025.</summary>
    [Test]
    public void DisadvantageAgainstAMonster()
    {
        var clash = new PentagramClash(PentagramElement.Darkness, new Options((0, 400), (140, 10)), PentagramElement.Fire, null);

        Assert.That(ElementalDamage.GetMultiplier(clash, false), Is.EqualTo(0.925));
        Assert.That(ElementalDamage.Get(clash, false), Is.EqualTo(370));
    }

    [Test]
    public void EachElementBeatsExactlyOneOther()
    {
        var stronger = new Dictionary<PentagramElement, PentagramElement>
        {
            [PentagramElement.Fire] = PentagramElement.Darkness,
            [PentagramElement.Darkness] = PentagramElement.Wind,
            [PentagramElement.Wind] = PentagramElement.Earth,
            [PentagramElement.Earth] = PentagramElement.Water,
            [PentagramElement.Water] = PentagramElement.Fire,
        };
        foreach (var attacker in Enum.GetValues<PentagramElement>())
        {
            foreach (var defender in Enum.GetValues<PentagramElement>())
            {
                var expected = 1.0;
                if (attacker != PentagramElement.Undefined && defender != PentagramElement.Undefined)
                {
                    expected = stronger[attacker] == defender ? 1.2 : stronger[defender] == attacker ? 0.9 : 1.0;
                }

                Assert.That(ElementalAdvantage.GetMultiplier(attacker, defender, 20, 2), Is.EqualTo(expected * 2), $"{attacker} against {defender}");
            }
        }
    }

    /// <summary>The numbers of the options count from the element of the other side.</summary>
    [TestCase(false, 300)]
    [TestCase(true, 600)]
    public void OptionsAgainstElements(bool isPvp, int expected)
    {
        // Wind is 4 and earth is 3. Everything that isn't meant here is so large that it would show.
        var attacker = new Options((0, 200), (20, 300), (120, 100), (12, 20), (112, 80), (13, 5000), (11, 5000), (140, isPvp ? 0 : 5000));
        var defender = new Options((50, 50), (70, 70), (170, 80), (63, 10), (163, 40), (62, 5000), (64, 5000), (90, isPvp ? 20 : 100), (190, isPvp ? 5 : 100));
        var clash = new PentagramClash(PentagramElement.Wind, attacker, PentagramElement.Earth, defender) { AdvantagePercent = 100 };

        // Between players (600 - 200) x 2 x 2 x 0.5 x 0.75, otherwise (200 - 50) x 2 x 2 x 0.5.
        Assert.That(ElementalDamage.Get(clash, isPvp), Is.EqualTo(expected));
    }

    [Test]
    public void DefenseCanTakeEverythingButNeverTurnsItAround()
    {
        var attacker = new Options((0, 100));

        Assert.That(ElementalDamage.Get(new(PentagramElement.Fire, attacker, PentagramElement.Fire, new Options((50, 100))), false), Is.Zero);
        Assert.That(ElementalDamage.Get(new(PentagramElement.Fire, attacker, PentagramElement.Fire, new Options((60, 150))), false), Is.Zero);
        Assert.That(ElementalDamage.Get(new(PentagramElement.Fire, attacker, PentagramElement.Fire, new Options((90, 150))), true), Is.Zero);
        Assert.That(ElementalDamage.Get(new(PentagramElement.Undefined, attacker, PentagramElement.Fire, null), false), Is.Zero);
    }

    /// <summary>Without an element of the defender, no option against an element counts.</summary>
    [Test]
    public void DefenderWithoutElement()
    {
        var clash = new PentagramClash(PentagramElement.Fire, new Options((0, 100), (9, 100), (10, 100), (109, 100)), PentagramElement.Undefined, new Options((60, 100)));

        Assert.That(ElementalDamage.Get(clash, false), Is.EqualTo(100));
    }

    [TestCase(1, 0)]
    [TestCase(3, 2)]
    [TestCase(5, 2)]
    [TestCase(7, 4)]
    public void HalvesAreRoundedToTheEvenNeighbour(int attack, int expected)
    {
        var clash = new PentagramClash(PentagramElement.Fire, new Options((0, attack)), PentagramElement.Fire, null) { DamageMultiplier = 0.5 };

        Assert.That(ElementalDamage.Get(clash, false), Is.EqualTo(expected));
    }

    private sealed class Options(params (int Index, int Value)[] values) : IPentagramOptions
    {
        public int GetSum(int optionIndex) => values.Where(option => option.Index == optionIndex).Sum(option => option.Value);
    }
}
