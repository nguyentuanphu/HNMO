// <copyright file="MiniGameOpeningStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.MiniGames;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Tests which mini game fits to a player, and what it's told about the opening.</summary>
[TestFixture]
internal sealed class MiniGameOpeningStateTests : MiniGameTestBase
{
    /// <summary>Sets the language back.</summary>
    [TearDown]
    public void ResetCulture() => PlayerMessage.Culture = null;

    /// <summary>ELT-06, ELT-07, ELT-13, ELT-16 and the end of ELT-26 of the vectors: which mini games a realm has.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="expected">The mini games.</param>
    [TestCase(RealmKind.SeasonSix, "BloodCastle 12345678, DevilSquare 1234567, ChaosCastle 1234567, IllusionTemple 123456, Kanturu 0, Doppelganger 1, ImperialGuardian 1")]
    [TestCase(RealmKind.SeasonNine, "BloodCastle 12345678, DevilSquare 1234567, ChaosCastle 1234567, IllusionTemple 123456, Kanturu 0, Doppelganger 1, ImperialGuardian 1")]
    [TestCase(RealmKind.Classic, "BloodCastle 123456, DevilSquare 1234")]
    [TestCase(RealmKind.Arena, "BloodCastle 12345678, DevilSquare 1234567, ChaosCastle 1234567, IllusionTemple 123456, Kanturu 0, Doppelganger 1, ImperialGuardian 1")]
    public void Availability(RealmKind realm, string expected)
    {
        this.World.Realm = realm;
        var all = this.World.Configuration.MiniGameDefinitions;
        Assert.That(string.Join(", ", all.Where(x => x.IsAvailable(this.World)).GroupBy(x => x.Type).Select(x => $"{x.Key} {string.Concat(x.Select(y => y.GameLevel))}")), Is.EqualTo(expected));
        Assert.That(all.All(x => x.IsAvailable()), Is.True);
        foreach (var definition in all)
        {
            definition.IsActive = false;
        }

        Assert.That(all.Any(x => x.IsAvailable() || x.IsAvailable(this.World)), Is.False);
    }

    /// <summary>The highest level which fits is selected, or else the one of the client.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="type">The type.</param>
    /// <param name="percent">By how much the class needs lower levels.</param>
    /// <param name="level">The level of the character.</param>
    /// <param name="requested">The level which the client names.</param>
    /// <param name="expected">The selected level; -1 for none.</param>
    [TestCase(RealmKind.SeasonSix, MiniGameType.ChaosCastle, 0, 119, 1, 2)]
    [TestCase(RealmKind.SeasonSix, MiniGameType.ChaosCastle, 0, 120, 1, 3)]
    [TestCase(RealmKind.SeasonSix, MiniGameType.ChaosCastle, 33, 119, 1, 3)]
    [TestCase(RealmKind.SeasonSix, MiniGameType.ChaosCastle, 31, 100, 1, 3)]
    [TestCase(RealmKind.SeasonSix, MiniGameType.ChaosCastle, 30, 100, 1, 2)]
    [TestCase(RealmKind.SeasonSix, MiniGameType.ChaosCastle, 0, 14, 5, 5)]
    [TestCase(RealmKind.SeasonSix, MiniGameType.ChaosCastle, 0, 14, 9, -1)]
    [TestCase(RealmKind.SeasonSix, MiniGameType.BloodCastle, 0, 400, 1, 8)]
    [TestCase(RealmKind.SeasonNine, MiniGameType.BloodCastle, 0, 331, 7, 8)]
    [TestCase(RealmKind.Classic, MiniGameType.BloodCastle, 0, 331, 6, 6)]
    [TestCase(RealmKind.Classic, MiniGameType.BloodCastle, 0, 331, 7, -1)]
    [TestCase(RealmKind.Classic, MiniGameType.ChaosCastle, 0, 20, 1, -1)]
    [TestCase(RealmKind.Arena, MiniGameType.BloodCastle, 0, 20, 1, 1)]
    public void SuitableLevel(RealmKind realm, MiniGameType type, int percent, int level, byte requested, int expected)
    {
        this.World.Realm = realm;
        this.World.Class.LevelWarpRequirementReductionPercent = percent;
        this.SetLevel(level);
        Assert.That(this.Player.GetSuitableMiniGameDefinition(type, requested)?.GameLevel ?? -1, Is.EqualTo(expected));
    }

    /// <summary>The player is told when the mini game opens and how many players are in it.</summary>
    /// <param name="minutes">The time; less than zero if it isn't known.</param>
    /// <param name="isRunning">Whether the game runs, with one player.</param>
    /// <param name="text">What the client is told.</param>
    [TestCase(12, false, "BloodCastle opens in 12, 0 players")]
    [TestCase(0, true, "BloodCastle opens in 0, 1 players")]
    [TestCase(-1, false, "BloodCastle opens in ?, 0 players")]
    public async Task TimeAsync(int minutes, bool isRunning, string text)
    {
        this.SetLevel(100);
        this.Start(MiniGameType.BloodCastle).Time = minutes < 0 ? null : TimeSpan.FromMinutes(minutes);
        if (isRunning)
        {
            await this.Run(MiniGameType.BloodCastle, 2).TryEnterAsync(this.Player).ConfigureAwait(false);
        }

        this.Views.TakeLog();
        await new MiniGameOpeningStateRequestAction().HandleRequestAsync(this.Player, MiniGameType.BloodCastle, 1).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { text }));
    }

    /// <summary>Without a timetable, or without the mini game, the player is told why.</summary>
    /// <param name="type">The type.</param>
    /// <param name="hasDefinition">Whether there is the mini game, but no timetable.</param>
    /// <param name="culture">The language.</param>
    /// <param name="key">The text.</param>
    [TestCase(MiniGameType.BloodCastle, false, "en", "EventMapCreatedOnEntranceWithoutTimetable")]
    [TestCase(MiniGameType.BloodCastle, false, "vi", "EventMapCreatedOnEntranceWithoutTimetable")]
    [TestCase(MiniGameType.DevilSquare, false, "vi", "EventMapCreatedOnEntranceWithoutTimetable")]
    [TestCase(MiniGameType.Doppelganger, true, "en", "EventNotImplementedYet")]
    [TestCase(MiniGameType.Doppelganger, false, "vi", "EventNotImplementedYet")]
    [TestCase(MiniGameType.IllusionTemple, false, "en", "MiniGameNotConfigured")]
    [TestCase(MiniGameType.IllusionTemple, false, "vi", "MiniGameNotConfigured")]
    [TestCase(MiniGameType.ChaosCastle, false, "en", "MiniGameNotConfigured")]
    [TestCase(MiniGameType.ImperialGuardian, true, "en", "MiniGameNotConfigured")]
    public async Task NoTimeAsync(MiniGameType type, bool hasDefinition, string culture, string key)
    {
        PlayerMessage.Culture = CultureInfo.GetCultureInfo(culture);
        foreach (var definition in this.World.Configuration.MiniGameDefinitions)
        {
            definition.IsActive = hasDefinition;
        }

        await new MiniGameOpeningStateRequestAction().HandleRequestAsync(this.Player, type, 1).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"BlueNormal: {PlayerMessage.ResourceManager.GetString(key, PlayerMessage.Culture)}" }));
    }

    /// <summary>The stand-in for the events never has a game.</summary>
    [Test]
    public async Task StandInAsync()
    {
        var definition = this.Get(MiniGameType.BloodCastle, 1);
        Assert.That(await NoMiniGames.Instance.GetOrCreateAsync(definition, this.Player).ConfigureAwait(false), Is.Null);
        Assert.That(NoMiniGames.Instance.TryGetRunningMiniGame(definition, this.Player), Is.Null);
    }
}
