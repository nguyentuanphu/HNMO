// <copyright file="EnterImperialGuardianTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;

/// <summary>Tests for the entrance to the fortress of the Imperial Guardian.</summary>
[TestFixture]
internal class EnterImperialGuardianTests : MiniGameTestBase
{
    private const MiniGameType Type = MiniGameType.ImperialGuardian;
    private const string Weekdays = "14:102+0";
    private const string Sundays = "14:109+0";

    private ImperialGuardianEventDefinition Settings
    {
        get
        {
            var plugIn = new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<ImperialGuardianFeaturePlugIn>()!;
            return plugIn.Configuration ??= new();
        }
    }

    /// <summary>Makes the seven days, with the maps 69 to 72.</summary>
    [SetUp]
    public void SetUpDays()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ImperialGuardianFeaturePlugIn>();
        this.Settings.IsPartyRequired = true;
        var first = this.Get(Type, 1);
        for (byte day = 2; day <= 7; day++)
        {
            var map = new GameMap(new Persistence.BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = (short)(day == 7 ? 72 : 69 + ((day - 1) % 3)), TerrainData = this.World.FirstMap.Definition.TerrainData });
            this.World.Configuration.MiniGameDefinitions.Add(new Persistence.BasicModel.MiniGameDefinition
            {
                Id = Guid.NewGuid(), Type = Type, GameLevel = day, MapCreationPolicy = first.MapCreationPolicy, MaximumPlayerCount = 5, AllowParty = true, Entrance = Players.PlayerWorld.Gate(map, 60, 60, 60, 60),
                MinimumCharacterLevel = 150, MaximumCharacterLevel = 400, MinimumSpecialCharacterLevel = 150, MaximumSpecialCharacterLevel = 400,
            });
        }
    }

    /// <summary>ELT-27 to ELT-29, and what follows from them.</summary>
    /// <param name="day">The day of January 2026, whose fifth one is a Monday.</param>
    /// <param name="level">The level.</param>
    /// <param name="hasParty">Whether the player has a party.</param>
    /// <param name="ticket">The ticket.</param>
    /// <param name="uses">How often it can be used.</param>
    /// <param name="expected">The answer, or the map.</param>
    /// <param name="left">What is left of the ticket.</param>
    [TestCase(5, 200, false, Weekdays, 1, "PartyRequired 1", 1, TestName = "ELT-27")]
    [TestCase(9, 150, true, Weekdays, 1, "map 70", 0, TestName = "ELT-28")]
    [TestCase(11, 300, true, Weekdays, 5, "MissingTicket 7", 5, TestName = "ELT-29")]
    [TestCase(11, 300, true, Sundays, 5, "map 72", 4)]
    [TestCase(5, 300, true, Sundays, 1, "MissingTicket 1", 1)]
    [TestCase(8, 300, true, "14:102+3", 2, "map 69", 1)]
    [TestCase(10, 300, true, Weekdays, 1, "map 71", 0)]
    [TestCase(5, 300, true, Weekdays, 0, "MissingTicket 1", 0)]
    [TestCase(5, 149, true, Weekdays, 1, "CharacterLevelTooLow 1", 1)]
    [TestCase(5, 149, true, Sundays, 1, "MissingTicket 1", 1)]
    [TestCase(5, 149, false, Sundays, 1, "PartyRequired 1", 1)]
    public async Task VectorsAsync(int day, int level, bool hasParty, string ticket, double uses, string expected, double left)
    {
        foreach (var realm in new[] { RealmKind.SeasonSix, RealmKind.SeasonNine })
        {
            this.World.Realm = realm;
            this.SetDay(day);
            await this.PrepareAsync(level, hasParty).ConfigureAwait(false);
            await this.AddTicketAsync(20, ticket, uses).ConfigureAwait(false);
            var log = await this.AskAsync().ConfigureAwait(false);
            if (expected.StartsWith("map", StringComparison.Ordinal))
            {
                Assert.That($"map {this.Player.CurrentMiniGame?.Map.Definition.Number}", Is.EqualTo(expected), string.Join(", ", log));
                Assert.That(log, Does.Contain(left == 0 ? "removed 20" : $"durability {left} by use"));
            }
            else
            {
                Assert.That((log[^1], this.Player.CurrentMiniGame), Is.EqualTo(($"guardian enter {expected} 0 Sun 0", (MiniGameContext?)null)));
                Assert.That(log, Has.Length.EqualTo(expected.StartsWith("Character", StringComparison.Ordinal) ? 2 : 1));
            }

            Assert.That(this.Player.Inventory!.GetItem(20)?.Durability ?? 0, Is.EqualTo(left));
            await this.RenewPlayerAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The first check is whether there is a game today; Classic and the Arena have none.</summary>
    /// <param name="reason">Why there is none.</param>
    [TestCase("inactive")]
    [TestCase("missing")]
    [TestCase("Classic")]
    [TestCase("Arena")]
    public async Task NotOpenAsync(string reason)
    {
        this.SetDay(5);
        var definition = (Persistence.BasicModel.MiniGameDefinition)this.Get(Type, 1);
        definition.IsActive = reason != "inactive";
        definition.GameLevel = reason == "missing" ? (byte)9 : (byte)1;
        this.World.Realm = Enum.TryParse<RealmKind>(reason, out var realm) ? realm : RealmKind.SeasonSix;
        this.SetLevel(20);
        Assert.That(await this.AskAsync().ConfigureAwait(false), Is.EqualTo(new[] { "guardian enter NotOpen 1 0 Sun 0" }));
    }

    /// <summary>The general checks come last, and answer in their own way. The ticket stays.</summary>
    /// <param name="maximum">The number of players which the game can have.</param>
    /// <param name="level">The level of the player.</param>
    /// <param name="state">The state of the game.</param>
    /// <param name="answer">The answer.</param>
    [TestCase(0, 200, MiniGameState.Open, EnterResult.Full)]
    [TestCase(5, 401, MiniGameState.Open, EnterResult.CharacterLevelTooHigh)]
    [TestCase(5, 200, MiniGameState.Playing, EnterResult.NotOpen)]
    [TestCase(5, 200, MiniGameState.Closed, EnterResult.NotOpen)]
    public async Task GeneralChecksAsync(int maximum, int level, MiniGameState state, EnterResult answer)
    {
        this.SetDay(5);
        this.Get(Type, 1).MaximumPlayerCount = maximum;
        this.Run(Type, 1).Set(state);
        await this.PrepareAsync(level, true).ConfigureAwait(false);
        await this.AddTicketAsync(20, Weekdays).ConfigureAwait(false);
        Assert.That((await this.AskAsync().ConfigureAwait(false))[^1], Is.EqualTo($"ImperialGuardian {answer}"));
        Assert.That((this.Player.CurrentMiniGame, this.Player.Inventory!.GetItem(20)!.Durability), Is.EqualTo(((MiniGameContext?)null, 1d)));
    }

    /// <summary>Without the window of its NPC, or within a mini game, nothing happens.</summary>
    [Test]
    public async Task IgnoredAsync()
    {
        this.SetDay(5);
        await this.PrepareAsync(200, true).ConfigureAwait(false);
        await this.AddTicketAsync(20, Weekdays, 5).ConfigureAwait(false);
        Assert.That(await this.AskAsync(null).ConfigureAwait(false), Is.Empty);
        Assert.That(await this.AskAsync(NpcWindow.LugardDoppelgangerEntry).ConfigureAwait(false), Is.Empty);
        await new GameLogic.PlayerActions.CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        await this.AskAsync().ConfigureAwait(false);
        Assert.That(this.Player.CurrentMiniGame, Is.Not.Null);
        Assert.That(await this.AskAsync(null).ConfigureAwait(false), Is.Empty);
        Assert.That(this.Player.Inventory!.GetItem(20)!.Durability, Is.EqualTo(4));
    }

    /// <summary>The settings can fix the day and let players in alone. They only matter while the feature is on, but the event is there without it.</summary>
    /// <param name="isOn">Whether the feature is on.</param>
    /// <param name="expected">The answer, or the map.</param>
    [TestCase(true, 72)]
    [TestCase(false, null)]
    public async Task SettingsAsync(bool isOn, int? expected)
    {
        this.SetDay(5);
        (this.Settings.FixedDay, this.Settings.IsPartyRequired) = (7, false);
        if (!isOn)
        {
            this.World.PlugInManager.DeactivatePlugIn<ImperialGuardianFeaturePlugIn>();
        }

        this.SetLevel(200);
        await this.AddTicketAsync(20, Sundays).ConfigureAwait(false);
        var log = await this.AskAsync().ConfigureAwait(false);
        Assert.That((int?)this.Player.CurrentMiniGame?.Map.Definition.Number, Is.EqualTo(expected));
        Assert.That(log.Contains("guardian enter PartyRequired 1 0 Sun 0"), Is.EqualTo(!isOn));
    }

    /// <summary>The day changes at midnight in the time zone of the server.</summary>
    /// <param name="hours">The difference of the time zone.</param>
    /// <param name="fixedDay">The day of the settings.</param>
    /// <param name="expected">The day, on a Sunday at 20:00 UTC.</param>
    [TestCase(0, 0, 7)]
    [TestCase(3, 0, 7)]
    [TestCase(4, 0, 1)]
    [TestCase(0, 3, 3)]
    [TestCase(0, 7, 7)]
    [TestCase(0, 8, 7)]
    public async Task DayAsync(int hours, byte fixedDay, int expected)
    {
        this.World.Clock.Shift = new DateTime(2026, 1, 11, 20, 0, 0, DateTimeKind.Utc) - this.World.Clock.UtcNow;
        var context = new GameContext(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock)
        {
            ServerTimeZone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(hours), null, null),
        };
        await using (context.ConfigureAwait(false))
        {
            Assert.That(EnterImperialGuardianAction.GetDay(context, new() { FixedDay = fixedDay }), Is.EqualTo(expected));
        }
    }

    private void SetDay(int day) => this.World.Clock.Shift += new DateTime(2026, 1, day, 12, 0, 0, DateTimeKind.Utc) - TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 1, day, 12, 0, 0, DateTimeKind.Utc)) - this.World.Clock.UtcNow;

    private async Task PrepareAsync(int level, bool hasParty)
    {
        this.SetLevel(level);
        if (hasParty)
        {
            this.World.PartyManager.CreateParty(this.Player, (await this.EnterAsync("B").ConfigureAwait(false)).Player);
        }
    }

    private async Task<string[]> AskAsync(NpcWindow? window = NpcWindow.JerintGaionEvententry)
    {
        if (window is { } opened)
        {
            await this.TalkAsync(opened).ConfigureAwait(false);
        }

        this.Views.TakeLog();
        await new EnterImperialGuardianAction().TryEnterAsync(this.Player).ConfigureAwait(false);
        return this.Views.TakeLog();
    }
}
