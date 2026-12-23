// <copyright file="JewelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.GameLogic.Consumption;

namespace HNMO.GameLogic.Tests.Consumption;

using static ConsumeOutcome;

/// <summary>Tests the jewels and refine stones.</summary>
[TestFixture]
internal class JewelTests
{
    /// <summary>Worn items can't be upgraded (UPG-BLESS-003).</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="expected">The expected answer.</param>
    [TestCase(0, false)]
    [TestCase(11, false)]
    [TestCase(12, true)]
    [TestCase(20, true)]
    public void WornItemsAreExcluded(byte slot, bool expected) => Assert.That(JewelTargets.IsAllowedSlot(slot), Is.EqualTo(expected));

    /// <summary>The Jewel of Bless works from +0 to +5 and always succeeds, but draws (UPG-BLESS-001, UPG-BLESS-002).</summary>
    /// <param name="level">The item level.</param>
    /// <param name="isAncient">If set to <c>true</c>, the item is ancient.</param>
    /// <param name="outcome">The expected outcome.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(0, false, Succeeded, 1)]
    [TestCase(5, false, Succeeded, 6)]
    [TestCase(6, false, Rejected, 6)]
    [TestCase(3, true, Rejected, 3)]
    public void Bless(int level, bool isAncient, ConsumeOutcome outcome, int expected)
    {
        var random = new ScriptedRandomSource(0.9999);
        Assert.That(ItemLevelUpgrade.Bless.Apply(level, isAncient, true, random), Is.EqualTo((outcome, expected)));
        Assert.That(random.Draws, Is.EqualTo(outcome == Rejected ? Array.Empty<string>() : ["double"]));
    }

    /// <summary>The host can let a jewel add several levels.</summary>
    [Test]
    public void SeveralLevelsAtOnce()
        => Assert.That((ItemLevelUpgrade.Bless with { LevelAmount = 3 }).Apply(2, false, false, new ScriptedRandomSource(0)), Is.EqualTo((Succeeded, 5)));

    /// <summary>The Jewel of Soul has 50 percent, or 75 with luck. A failure takes a level, or all from +7 on (UPG-SOUL-001 to 003).</summary>
    /// <param name="level">The item level.</param>
    /// <param name="hasLuck">If set to <c>true</c>, the item has luck.</param>
    /// <param name="roll">The drawn number.</param>
    /// <param name="outcome">The expected outcome.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(6, true, 0.75, Succeeded, 7)]
    [TestCase(6, true, 0.7501, Failed, 5)]
    [TestCase(6, false, 0.5, Succeeded, 7)]
    [TestCase(6, false, 0.5001, Failed, 5)]
    [TestCase(8, false, 0.5, Succeeded, 9)]
    [TestCase(8, true, 0.7501, Failed, 0)]
    [TestCase(7, false, 0.9, Failed, 0)]
    [TestCase(1, false, 0.9, Failed, 0)]
    [TestCase(0, false, 0.9, Failed, 0)]
    public void Soul(int level, bool hasLuck, double roll, ConsumeOutcome outcome, int expected)
    {
        var random = new ScriptedRandomSource(roll);
        Assert.That(ItemLevelUpgrade.Soul.Apply(level, false, hasLuck, random), Is.EqualTo((outcome, expected)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double" }));
    }

    /// <summary>A rejected Jewel of Soul doesn't draw.</summary>
    [Test]
    public void SoulIsRejected()
    {
        var random = new ScriptedRandomSource();
        Assert.That(ItemLevelUpgrade.Soul.Apply(9, false, true, random), Is.EqualTo((Rejected, 9)));
        Assert.That(ItemLevelUpgrade.Soul.Apply(4, true, true, random), Is.EqualTo((Rejected, 4)));
        Assert.That((ItemLevelUpgrade.Soul with { MinimumLevel = 6 }).Apply(5, false, true, random), Is.EqualTo((Rejected, 5)));
        Assert.That(random.Draws, Is.Empty);
    }

    /// <summary>The rates of the host are limited to 0 and 100 percent. A chance of 0 doesn't draw.</summary>
    [Test]
    public void HostRatesAreLimited()
    {
        var certain = new ScriptedRandomSource(0.99999);
        Assert.That((ItemLevelUpgrade.Soul with { SuccessPercentage = 90 }).Apply(8, false, true, certain), Is.EqualTo((Succeeded, 9)));

        var impossible = new ScriptedRandomSource();
        Assert.That((ItemLevelUpgrade.Soul with { SuccessPercentage = -30 }).Apply(3, false, true, impossible), Is.EqualTo((Failed, 2)));
        Assert.That(impossible.Draws, Is.Empty);
    }

    /// <summary>The Jewel of Life draws for the success and then for the option (UPG-LIFE-001).</summary>
    [Test]
    public void LifeAddsAnOption()
    {
        var single = new ScriptedRandomSource(0.5, 0);
        Assert.That(OptionUpgrade.Life.Add(["a"], single), Is.EqualTo((Succeeded, "a")));
        Assert.That(single.Draws, Is.EqualTo(new[] { "double", "int 0..1" }));

        var several = new ScriptedRandomSource(0.1, 2);
        Assert.That(OptionUpgrade.Life.Add(["a", "b", "c"], several), Is.EqualTo((Succeeded, "c")));
        Assert.That(several.Draws, Is.EqualTo(new[] { "double", "int 0..3" }));

        var failed = new ScriptedRandomSource(0.5001);
        Assert.That(OptionUpgrade.Life.Add(["a"], failed), Is.EqualTo((Failed, (string?)null)));
        Assert.That(failed.Draws, Is.EqualTo(new[] { "double" }));
    }

    /// <summary>An existing option gets one level, or is lost. At the limit the jewel is kept (UPG-LIFE-002, UPG-LIFE-003).</summary>
    /// <param name="level">The level of the option.</param>
    /// <param name="limit">The limit of the server, or 0 for none.</param>
    /// <param name="maximum">The highest defined level.</param>
    /// <param name="roll">The drawn number.</param>
    /// <param name="outcome">The expected outcome.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(3, 7, 7, 0.9, Failed, 0)]
    [TestCase(3, 7, 7, 0.5, Succeeded, 4)]
    [TestCase(4, 4, 7, 0, Rejected, 4)]
    [TestCase(5, 4, 7, 0, Rejected, 5)]
    [TestCase(4, 0, 7, 0.2, Succeeded, 5)]
    [TestCase(4, 0, 4, 0, Rejected, 4)]
    [TestCase(4, 7, 4, 0, Rejected, 4)]
    public void LifeRaisesAnOption(int level, int limit, int maximum, double roll, ConsumeOutcome outcome, int expected)
    {
        var random = new ScriptedRandomSource(roll);
        var rule = OptionUpgrade.Life with { LevelLimit = limit == 0 ? null : limit };
        Assert.That(rule.Raise(level, maximum, random), Is.EqualTo((outcome, expected)));
        Assert.That(random.Draws, Is.EqualTo(outcome == Rejected ? Array.Empty<string>() : ["double"]));
    }

    /// <summary>Ancient items and those with a harmony option are rejected without a draw (UPG-HARMONY-001).</summary>
    [Test]
    public void HarmonyIsRejected()
    {
        var random = new ScriptedRandomSource();
        Assert.That(HarmonyJewel.Apply(false, 9, 100, 100, [new HarmonyCandidate<string>("1", 1, 0)], random), Is.EqualTo((Rejected, (HarmonyCandidate<string>?)null)));
        Assert.That(random.Draws, Is.Empty);
    }

    /// <summary>The options are filtered by item level and requirements, then selected by weight (UPG-HARMONY-002).</summary>
    /// <param name="roll">The second draw.</param>
    /// <param name="expected">The expected option.</param>
    [TestCase(0, "1")]
    [TestCase(29, "1")]
    [TestCase(30, "2")]
    [TestCase(59, "2")]
    [TestCase(60, "6")]
    [TestCase(62, "6")]
    [TestCase(74, "6")]
    public void HarmonySelectsByWeight(int roll, string expected)
    {
        HarmonyCandidate<string>[] candidates = [new("1", 30, 1), new("2", 30, 1), new("4", 20, 6, ReducedRequirement.Agility), new("6", 15, 9), new("7", 10, 10)];
        var random = new ScriptedRandomSource(0.5, roll);
        var (outcome, added) = HarmonyJewel.Apply(true, 9, 120, 0, candidates, random);
        Assert.That(outcome, Is.EqualTo(Succeeded));
        Assert.That(added?.Option, Is.EqualTo(expected));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "int 0..75" }));
    }

    /// <summary>An option which reduces a requirement needs an item with this requirement.</summary>
    /// <param name="strength">The required strength.</param>
    /// <param name="agility">The required agility.</param>
    /// <param name="range">The expected range of the second draw.</param>
    [TestCase(1, 1, 111)]
    [TestCase(0, 1, 101)]
    [TestCase(1, 0, 11)]
    [TestCase(0, 0, 1)]
    public void HarmonyNeedsTheReducedRequirement(int strength, int agility, int range)
    {
        HarmonyCandidate<string>[] candidates = [new("none", 1, 0), new("strength", 10, 0, ReducedRequirement.Strength), new("agility", 100, 0, ReducedRequirement.Agility)];
        var random = new ScriptedRandomSource(0, 0);
        HarmonyJewel.Apply(true, 0, strength, agility, candidates, random);
        Assert.That(random.Draws[1], Is.EqualTo($"int 0..{range}"));
    }

    /// <summary>Without an option which fits, the jewel is kept, and nothing is drawn (BUG-ACTIONS-10, which is repaired here).</summary>
    [Test]
    public void HarmonyFiltersBeforeItDraws()
    {
        var random = new ScriptedRandomSource();
        Assert.That(HarmonyJewel.Apply(true, 0, 0, 0, [new HarmonyCandidate<string>("1", 1, 9)], random), Is.EqualTo((Rejected, (HarmonyCandidate<string>?)null)));
        Assert.That(random.Draws, Is.Empty);
    }

    /// <summary>The host can change the chance.</summary>
    [Test]
    public void HarmonyWithAnotherChance()
        => Assert.That(HarmonyJewel.Apply(true, 0, 0, 0, [new HarmonyCandidate<string>("1", 1, 0)], new ScriptedRandomSource(0.7, 0), 0.7).Outcome, Is.EqualTo(Succeeded));

    /// <summary>A refine stone goes to the next defined level, or back to the lowest one (UPG-REFINE-001).</summary>
    /// <param name="isHigher">If set to <c>true</c>, it is the Higher Refine Stone.</param>
    /// <param name="level">The level of the option.</param>
    /// <param name="roll">The drawn number.</param>
    /// <param name="outcome">The expected outcome.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(true, 12, 0.8001, Failed, 9)]
    [TestCase(true, 12, 0.8, Succeeded, 13)]
    [TestCase(true, 9, 0.1, Succeeded, 11)]
    [TestCase(false, 11, 0.2, Succeeded, 12)]
    [TestCase(false, 11, 0.2001, Failed, 9)]
    [TestCase(true, 13, 0, Rejected, 13)]
    [TestCase(true, null, 0, Rejected, null)]
    public void RefineStones(bool isHigher, int? level, double roll, ConsumeOutcome outcome, int? expected)
    {
        var random = new ScriptedRandomSource(roll);
        Assert.That((isHigher ? RefineStone.Higher : RefineStone.Lower).Apply(level, [12, 13, 9, 11], random), Is.EqualTo((outcome, expected)));
        Assert.That(random.Draws, Is.EqualTo(outcome == Rejected ? Array.Empty<string>() : ["double"]));
    }
}
