// <copyright file="SetBonusesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the options of complete and partial sets.
/// </summary>
[TestFixture]
internal class SetBonusesTests
{
    private static readonly ItemSet<string>[] LevelSets = [.. Enumerable.Range(10, 6).Select(level => ArmorSet(level, $"+{level}"))];

    private static readonly ItemSet<string> Ancient = new()
    {
        CountDistinct = true,
        Size = 4,
        MinimumItemCount = 2,
        Options = [(3, "third"), (1, "first"), (2, "second"), (4, "fourth")],
    };

    /// <summary>The example of the correction B9, and its neighbours.</summary>
    /// <param name="levels">The levels of the five pieces.</param>
    /// <param name="expected">The option.</param>
    [TestCase(new[] { 10, 11, 12, 11, 11 }, "+10")]
    [TestCase(new[] { 11, 11, 12, 11, 11 }, "+11")]
    [TestCase(new[] { 15, 15, 15, 15, 15 }, "+15")]
    [TestCase(new[] { 9, 15, 15, 15, 15 }, null)]
    [TestCase(new[] { 15, 15, 15, 15 }, null)]
    public void OnlyTheHighestLevelOfAnArmorSetApplies(int[] levels, string? expected)
    {
        var result = SetBonuses<string>.Find([.. levels.Select((level, i) => new SetPiece<string>(i, level, LevelSets, []))]);

        Assert.That(result.Options, Is.EqualTo(expected is null ? [] : new[] { expected }));
        Assert.That(result.HasCompleteArmorSet, Is.EqualTo(expected is not null));
    }

    /// <summary>Without a set level, higher items don't hide the set.</summary>
    [Test]
    public void ASetWithoutLevelAppliesInAdditionToTheOneWithLevel()
    {
        var result = SetBonuses<string>.Find(Pieces(5, 13, [ArmorSet(0, "rate"), .. LevelSets], []));

        Assert.That(result.Options, Is.EqualTo(new[] { "rate", "+13" }));
        Assert.That(result.HasCompleteArmorSet, Is.True);
    }

    /// <summary>The set with a level is only hidden by higher items if it needs all pieces.</summary>
    [Test]
    public void APartialSetWithLevelIsNotHidden()
    {
        var set = new ItemSet<string> { AlwaysApplies = true, Size = 5, MinimumItemCount = 2, SetLevel = 10, Options = [(1, "a"), (2, "b")] };

        Assert.That(SetBonuses<string>.Find(Pieces(5, 15, [set], [])).Options, Is.EqualTo(new[] { "a", "b" }));
        Assert.That(SetBonuses<string>.Find(Pieces(2, 15, [set], [])).Options, Is.EqualTo(new[] { "a" }));
        Assert.That(SetBonuses<string>.Find(Pieces(5, 9, [set], [])).Options, Is.Empty);
    }

    [TestCase(1, new string[0])]
    [TestCase(2, new[] { "first" })]
    [TestCase(3, new[] { "first", "second" })]
    [TestCase(4, new[] { "third", "first", "second", "fourth" })]
    [TestCase(5, new[] { "first", "second", "third", "fourth" })]
    public void APartialSetGivesTheFirstOptionsByNumber(int count, string[] expected)
    {
        var result = SetBonuses<string>.Find(Pieces(count, 0, [], [Ancient]));

        Assert.That(result.Options, Is.EqualTo(expected));
        Assert.That(result.HasCompleteArmorSet, Is.False);
    }

    [TestCase(true, new[] { "first" })]
    [TestCase(false, new[] { "first", "second" })]
    public void ItemsOfTheSameKindCanCountOnce(bool countDistinct, string[] expected)
    {
        var set = new ItemSet<string> { CountDistinct = countDistinct, Size = 4, MinimumItemCount = 2, Options = Ancient.Options };
        var ring = new SetPiece<string>("ring", 0, [], [set]);

        Assert.That(SetBonuses<string>.Find([ring, ring, ring with { Kind = "helm" }]).Options, Is.EqualTo(expected));
    }

    [Test]
    public void ASetOnlyAppliesIfItAlwaysDoesOrTheItemBelongsToIt()
    {
        var others = Pieces(4, 0, [Ancient], []);
        Assert.That(SetBonuses<string>.Find(others).Options, Is.Empty);
        Assert.That(SetBonuses<string>.Find([others[0], others[1] with { AssignedSets = [Ancient] }, others[2] with { AssignedSets = [Ancient] }]).Options, Is.EqualTo(new[] { "first" }));
    }

    [Test]
    public void SetsWhichAlwaysApplyComeFirstAndEachSetCountsOnce()
    {
        var rate = ArmorSet(0, "rate");
        var pieces = Pieces(4, 0, [], [Ancient, rate]).Append(new("last", 0, [rate], [Ancient])).ToList();

        Assert.That(SetBonuses<string>.Find(pieces).Options, Is.EqualTo(new[] { "rate", "first", "second", "third", "fourth" }));
    }

    [Test]
    public void WithoutItemsThereIsNothing()
    {
        Assert.That(SetBonuses<string>.Find([]).Options, Is.Empty);
        Assert.That(SetBonuses<string>.Find([]).HasCompleteArmorSet, Is.False);
    }

    private static ItemSet<string> ArmorSet(int level, string option)
        => new() { AlwaysApplies = true, Size = 5, MinimumItemCount = 5, SetLevel = level, Options = [(1, option)] };

    private static SetPiece<string>[] Pieces(int count, int level, ItemSet<string>[] possible, ItemSet<string>[] assigned)
        => [.. Enumerable.Range(0, count).Select(kind => new SetPiece<string>(kind, level, possible, assigned))];
}
