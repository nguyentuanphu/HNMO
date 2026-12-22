// <copyright file="GuildTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

/// <summary>Tests the order and limits of guild members (analyzer-interfaces-startup 5.4).</summary>
[TestFixture]
internal class GuildTests
{
    /// <summary>GLD-01.</summary>
    [Test]
    public void MembersAreSortedByPositionAndName()
    {
        GuildListEntry[] entries =
        [
            Entry("zara", GuildPosition.NormalMember), Entry("beta", GuildPosition.BattleMaster), Entry("Alpha", GuildPosition.BattleMaster), Entry(null, GuildPosition.BattleMaster),
            Entry("vice", GuildPosition.AssistantMaster), Entry("boss", GuildPosition.GuildMaster), Entry("guest", GuildPosition.Undefined),
        ];
        Assert.That(entries.Order(GuildPositionComparer.Instance).Select(entry => entry.PlayerName), Is.EqualTo(new[] { "boss", "vice", null, "Alpha", "beta", "zara", "guest" }));
    }

    /// <summary>Unknown positions are the last ones and have the same rank as no position.</summary>
    [Test]
    public void PositionsAreRanked()
    {
        GuildPosition[] positions = [GuildPosition.NormalMember, (GuildPosition)77, GuildPosition.BattleMaster, GuildPosition.GuildMaster, GuildPosition.AssistantMaster];
        Assert.That(positions.Order(GuildPositionComparer.Instance), Is.EqualTo(new[] { GuildPosition.GuildMaster, GuildPosition.AssistantMaster, GuildPosition.BattleMaster, GuildPosition.NormalMember, (GuildPosition)77 }));
        Assert.That(GuildPositionComparer.Instance.Compare(GuildPosition.Undefined, (GuildPosition)77), Is.Zero);
    }

    [Test]
    public void MissingEntriesComeFirst()
    {
        var comparer = GuildPositionComparer.Instance;
        var entry = Entry("a", GuildPosition.GuildMaster);
        Assert.That(comparer.Compare(null, entry), Is.EqualTo(-1));
        Assert.That(comparer.Compare(entry, null), Is.EqualTo(1));
        Assert.That(comparer.Compare(null, (GuildListEntry?)null), Is.Zero);
        Assert.That(comparer.Compare(entry, entry), Is.Zero);
        Assert.That(comparer.Compare(Entry("a", GuildPosition.GuildMaster), Entry("A", GuildPosition.GuildMaster)), Is.Zero);
        Assert.That(comparer.Compare(Entry("a_", GuildPosition.GuildMaster), Entry("ab", GuildPosition.GuildMaster)), Is.Positive, "The characters are compared by their numbers and not by a language.");
        Assert.That(new FriendViewItem(), Has.Property("CharacterName").Empty.And.Property("FriendName").Empty);
    }

    /// <summary>The first cases are GLD-02. The division cuts towards zero.</summary>
    /// <param name="level">The total level of the guild master.</param>
    /// <param name="expected">The expected number of battle masters.</param>
    [TestCase(0, 1)]
    [TestCase(1, 1)]
    [TestCase(199, 1)]
    [TestCase(200, 2)]
    [TestCase(399, 2)]
    [TestCase(400, 3)]
    [TestCase(800, 5)]
    [TestCase(-199, 1)]
    [TestCase(-200, 0)]
    [TestCase(int.MaxValue, 10_737_419)]
    public void LevelOfTheMasterLimitsBattleMasters(int level, int expected) => Assert.That(GuildRoleLimits.MaxBattleMasterCount(level), Is.EqualTo(expected));

    private static GuildListEntry Entry(string? name, GuildPosition position) => new() { PlayerName = name, PlayerPosition = position };
}
