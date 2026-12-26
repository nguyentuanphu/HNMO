// <copyright file="BotNatureTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using HNMO.GameLogic.Bots;

/// <summary>
/// Tests of <see cref="BotNature"/>: each bot has its own character.
/// </summary>
[TestFixture]
public class BotNatureTests
{
    private static readonly (string Login, byte Slot)[] Characters = Enumerable.Range(1, 200)
        .SelectMany(account => Enumerable.Range(0, 5).Select(slot => (BotGenerator.GetLoginName(account), (byte)slot)))
        .ToArray();

    /// <summary>
    /// The nature never changes, not even with another version of the program: these values are fixed.
    /// </summary>
    [Test]
    public void StaysTheSame()
    {
        Assert.That(BotNature.Of("bot0001", 0), Is.EqualTo(BotNature.Of("BOT0001", 0)), "the case of the login name doesn't matter");
        BotNature[] expected =
        [
            new(BotNature.Leanings.Fighting, 0),
            new(BotNature.Leanings.Fighting, 1),
            new(BotNature.Leanings.Training, -4),
            new(BotNature.Leanings.Balanced, 0),
            new(BotNature.Leanings.Training, 1),
        ];
        Assert.That(Enumerable.Range(0, 5).Select(slot => BotNature.Of("bot0001", (byte)slot)), Is.EqualTo(expected));
    }

    /// <summary>
    /// The leanings are about equally common, and most bots play at about the usual hours.
    /// </summary>
    [Test]
    public void IsSpreadOverThePopulation()
    {
        var natures = Characters.Select(character => BotNature.Of(character.Login, character.Slot)).ToList();
        Assert.That(natures.GroupBy(nature => nature.Leaning).Select(group => group.Count()), Has.Exactly(4).InRange(180, 320));
        Assert.That(natures.Select(nature => nature.HourShift), Is.All.InRange(-6, 6));
        Assert.That(natures.Count(nature => Math.Abs(nature.HourShift) <= 3), Is.GreaterThan(600));
        Assert.That(natures.Average(nature => nature.HourShift), Is.InRange(-0.5, 0.5));
    }

    /// <summary>
    /// Early in the morning, those come who play late, and at the same time those leave who play early; without the setting,
    /// everybody has the same chance.
    /// </summary>
    /// <param name="ownNature">The setting of the host.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ComesAndGoesAtItsOwnHours(bool ownNature)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        gameContext.ServerTimeZone = TimeZoneInfo.Utc;
        var configuration = new BotConfiguration { OwnNature = ownNature };
        var night = new DateTime(2026, 12, 25, 1, 0, 0, DateTimeKind.Utc);
        double Average(bool isComing) => Enumerable.Range(0, 2000)
            .Select(_ => BotFeaturePlugIn.SelectForPresence(Characters, gameContext, configuration, isComing, night))
            .Average(character => BotNature.Of(character.Login, character.Slot).HourShift);

        var difference = Average(true) - Average(false);
        Assert.That(difference, ownNature ? Is.GreaterThan(2) : Is.InRange(-0.6, 0.6));
    }

    /// <summary>
    /// Nobody is selected from an empty list.
    /// </summary>
    [Test]
    public void NobodyIsLeft()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        Assert.That(BotFeaturePlugIn.SelectForPresence([], gameContext, new BotConfiguration(), true).Login, Is.Null);
    }
}
