// <copyright file="TimetablePageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames.Doppelganger;
using HNMO.GameLogic.MiniGames.ImperialGuardian;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Tests for the timetable with its week calendar.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class TimetablePageTests
{
    // As the game stores it: the monsters of a phase are references, and the lists have their own ids.
    private const string KanturuText = """
        {
          "$id": "1",
          "Phases": { "$id": "2", "$values": [ { "$id": "3", "Name": "Phase 1", "KillTarget": 40, "CountedMonsters": { "$id": "4", "$values": [ { "$ref": "00000600-0162-0000-0000-000000000000" } ] } } ] },
          "TaskDuration": "06:00:00",
          "Timetable": { "$id": "5", "$values": [ "03:00:30", "11:00:00" ] },
          "SomethingNew": 7
        }
        """;

    private const string DoppelgangerText = """
        {
          "$id": "1",
          "HerdMonsters": { "$id": "2", "$values": [ { "$ref": "00000600-0215-0000-0000-000000000000" } ] },
          "InterimChestMonsters": { "$id": "3", "$values": [ { "$ref": "00000600-0216-0000-0000-000000000000" } ] },
          "IceWalker": { "$ref": "00000600-0217-0000-0000-000000000000" },
          "FinalRewardChest": { "$ref": "00000600-0218-0000-0000-000000000000" },
          "SomethingNew": 42
        }
        """;

    private readonly Dictionary<Type, PlugInConfiguration> _rows = [];
    private readonly List<string> _errors = [];
    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private GameConfiguration _game = null!;
    private AdminWriteSettings _writeSettings = null!;

    /// <summary>
    /// Sets up the page.
    /// </summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._rows.Clear();
        if (!JsonConverterRegistry.Converters.Any(converter => converter is LocalizedStringJsonConverter))
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        this._game = setup.CreateNew<GameConfiguration>();
        var temple = setup.CreateNew<MiniGameDefinition>();
        temple.Type = MiniGameType.IllusionTemple;
        this._game.MiniGameDefinitions.Add(temple);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        foreach (var (type, isActive, settings) in new (Type Type, bool IsActive, object? Settings)[]
                 {
                     (typeof(GoldenInvasionPlugIn), true, InvasionConfigurationDefaults.Golden),
                     (typeof(RedDragonInvasionPlugIn), true, InvasionConfigurationDefaults.RedDragon),
                     (typeof(KanturuStartPlugIn), true, null),
                     (typeof(IllusionTempleStartPlugIn), true, IllusionTempleStartConfiguration.Default),
                     (typeof(S6EventsPlugIn), false, new S6EventsConfiguration()),
                     (typeof(TimetablePlugIn), false, new TimetableConfiguration()),
                     (typeof(WorldBossesPlugIn), true, new WorldBossesConfiguration
                     {
                         Bosses =
                         [
                             new WorldBossDefinition { Id = "fixed", NameEn = "Fixed Boss", MonsterNumber = 9999, ScheduleKind = WorldBossScheduleKind.FixedTimes, FixedTimes = "20:00;12:00" },
                             new WorldBossDefinition { Id = "every", NameEn = "Every Boss", MonsterNumber = 44, ScheduleKind = WorldBossScheduleKind.EveryHours, EveryHours = 6 },
                         ],
                     }),
                 })
        {
            var row = setup.CreateNew<PlugInConfiguration>();
            row.TypeId = type.GUID;
            row.IsActive = isActive;
            row.CustomConfiguration = KanturuText;
            if (settings is not null)
            {
                row.SetConfiguration(settings, null);
            }

            this._game.PlugInConfigurations.Add(row);
            this._rows.Add(type, row);
        }

        manager.RegisterPlugIn<IPeriodicTaskPlugIn, GoldenInvasionPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, RedDragonInvasionPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, KanturuStartPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, IllusionTempleStartPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, WorldBossesPlugIn>();
        manager.RegisterPlugIn<IPlayerStateChangedPlugIn, TimetablePlugIn>();
        await setup.SaveChangesAsync().ConfigureAwait(false);
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._game);
        this._writeSettings = new AdminWriteSettings { ReadOnly = false };
        var writes = new PluginWriteOperations(provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), this._writeSettings);
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(source.Object);
        this._context.Services.AddSingleton(writes);
        this._errors.Clear();
        var toasts = new Mock<IToastService>();
        toasts.Setup(toast => toast.ShowError(It.IsAny<string>(), It.IsAny<string?>())).Callback<string, string?>((message, _) => this._errors.Add(message));
        this._context.Services.AddSingleton(toasts.Object);
        this._context.Services.AddSingleton(Mock.Of<ILogger<Timetable>>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Restores the culture and disposes the test context.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>Saving without a change writes nothing, not even in another form.</summary>
    [Test]
    public void SavingWithoutAChangeWritesNothing()
    {
        var before = this.Stored();
        var cut = this.Open();
        cut.Find("#timetable-save").Click();
        Assert.That(this.Stored(), Is.EqualTo(before));
    }

    /// <summary>A picture dragged to another hour keeps its minute, and only this one time is changed.</summary>
    [Test]
    public void DraggingMovesOnlyThisTime()
    {
        var before = this.Stored();
        var cut = this.Open();
        cut.Find("#event-event-kanturu");
        Chip(cut, "03:00, Kanturu").DragStart();
        cut.FindAll(".week-calendar__table tbody tr")[7].QuerySelectorAll("td")[2].Drop();
        Assert.That(this.Stored(), Is.EqualTo(before), "nothing is saved before the host saves");
        cut.Find("#timetable-save").Click();

        var after = this.Stored();
        Assert.That(after.Keys.Where(type => after[type] != before[type]), Is.EqualTo(new[] { typeof(KanturuStartPlugIn) }));
        var expected = JsonNode.Parse(KanturuText.Replace("\"03:00:30\"", "\"07:00:00\"", StringComparison.Ordinal));
        Assert.That(JsonNode.DeepEquals(JsonNode.Parse(this._rows[typeof(KanturuStartPlugIn)].CustomConfiguration!), expected), Is.True, after[typeof(KanturuStartPlugIn)]);
    }

    /// <summary>The arrow keys move a time by 15 minutes; the button takes the move back.</summary>
    [Test]
    public void KeysMoveAndUndoTakesBack()
    {
        var before = this.Stored();
        var cut = this.Open();
        Chip(cut, "01:30, Red Dragon Invasion").KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        Assert.That(cut.Find(".week-calendar__message").TextContent, Does.Contain("01:45 instead of 01:30"));
        cut.FindAll(".week-calendar__bar button").Single(button => button.TextContent == "Undo the move").Click();
        Chip(cut, "01:30, Red Dragon Invasion");
        cut.Find("#timetable-save").Click();
        Assert.That(this.Stored(), Is.EqualTo(before));
    }

    /// <summary>A boss which comes every few hours can't be moved by single times; one with fixed times can.</summary>
    [Test]
    public void OnlyFixedTimesOfABossMove()
    {
        var cut = this.Open();
        var every = Chip(cut, "06:00, Every Boss");
        Assert.That(every.GetAttribute("draggable"), Is.EqualTo("false"));
        every.KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        Assert.That(cut.Find(".week-calendar__message").TextContent, Does.Contain("every 6 hours"));

        Chip(cut, "12:00, Fixed Boss").KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        cut.Find("#timetable-save").Click();
        var saved = PlugInSettings.Parse<WorldBossesConfiguration>(this._rows[typeof(WorldBossesPlugIn)].CustomConfiguration)!;
        Assert.That(saved.Bosses.Select(boss => (boss.FixedTimes, boss.MonsterNumber, boss.EveryHours)), Is.EqualTo(new[] { ("11:45, 20:00", (short)9999, 4), ("20:00", (short)44, 6) }));
    }

    /// <summary>The host changes the prize of the Illusion Temple; only that is saved, and the original prize comes back on demand.</summary>
    [Test]
    public void ThePrizeOfTheTempleIsSaved()
    {
        var before = this.Stored();
        var cut = this.Open();
        const string prize = "#event-illusiontemple-prize";
        cut.Find("#event-event-illusiontemple").TriggerEvent("ontoggle", EventArgs.Empty);
        Assert.That(cut.Find(prize + "-sum").TextContent, Is.EqualTo("Each winner draws once: 58 % for an item, 42 % for the Zen alone."));
        cut.Find(prize + "-zen").Change("1000");
        Assert.That(cut.FindAll(prize + " .edit-row"), Has.Count.EqualTo(6));
        cut.FindAll(prize + " .edit-row")[5].TriggerEvent("ontoggle", EventArgs.Empty);
        cut.FindAll(prize + " .prize-bag__item button").First(button => button.TextContent == "Remove").Click();
        cut.FindAll(prize + " .prize-bag__chance input").Single().Change("45");
        Assert.That(cut.Find(prize + "-sum").TextContent, Is.EqualTo("Every winner gets one item."));
        cut.Find("#timetable-save").Click();

        var after = this.Stored();
        Assert.That(after.Keys.Where(type => after[type] != before[type]), Is.EqualTo(new[] { typeof(IllusionTempleStartPlugIn) }));
        var saved = this.Prize();
        Assert.That((saved.Zen, saved.Groups[5].Chance, saved.Groups[5].Items.Count, saved.Groups[5].Items[0].Number), Is.EqualTo((1000, 45d, 4, (short)14)));

        cut.Find(prize + "-original").Click();
        cut.Find("#timetable-save").Click();
        saved = this.Prize();
        Assert.That((saved.Zen, saved.Groups[5].Chance, saved.Groups.Sum(group => group.Items.Count)), Is.EqualTo((300_000, 3d, 87)));
    }

    /// <summary>Turning one event on doesn't turn on the others of the same plug-in, which were off as well.</summary>
    [Test]
    public void TurningOneEventOnLeavesTheOthersOff()
    {
        var cut = this.Open();
        cut.Find("#on-event-lms").Change(true);
        cut.Find("#timetable-save").Click();
        var row = this._rows[typeof(S6EventsPlugIn)];
        var saved = PlugInSettings.Parse<S6EventsConfiguration>(row.CustomConfiguration)!;
        Assert.That((row.IsActive, saved.Enabled, saved.LmsEnabled), Is.EqualTo((true, true, true)));
        Assert.That(new[] { saved.LorenDeepEnabled, saved.CherryBlossomEnabled, saved.LuckyCoinEnabled, saved.XMasEnabled, saved.MiningEnabled, saved.MuRummyEnabled }, Is.All.False);
    }

    /// <summary>A save which fails leaves the stored settings alone: an event which is switched off again before the next save stays off.</summary>
    /// <param name="switchOffAgain">Whether the host switches the event off again after the failed save.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void AFailedSaveCanBeRepeated(bool switchOffAgain)
    {
        var cut = this.Open();
        cut.Find("#on-event-lms").Change(true);
        var limit = this._writeSettings.MaxPanelPluginConfigurationLength;
        this._writeSettings.MaxPanelPluginConfigurationLength = 1;
        cut.Find("#timetable-save").Click();
        Assert.That(this._errors, Has.Count.EqualTo(1));
        Assert.That(this._rows[typeof(S6EventsPlugIn)].IsActive, Is.False);

        this._writeSettings.MaxPanelPluginConfigurationLength = limit;
        if (switchOffAgain)
        {
            cut.Find("#on-event-lms").Change(false);
        }

        cut.Find("#timetable-save").Click();
        Assert.That(this._errors, Has.Count.EqualTo(1));
        Assert.That(this._rows[typeof(S6EventsPlugIn)].IsActive, Is.EqualTo(!switchOffAgain));
        if (!switchOffAgain)
        {
            var saved = PlugInSettings.Parse<S6EventsConfiguration>(this._rows[typeof(S6EventsPlugIn)].CustomConfiguration)!;
            Assert.That((saved.Enabled, saved.LmsEnabled), Is.EqualTo((true, true)));
            Assert.That(new[] { saved.LorenDeepEnabled, saved.CherryBlossomEnabled, saved.LuckyCoinEnabled, saved.XMasEnabled, saved.MiningEnabled, saved.MuRummyEnabled }, Is.All.False);
        }
    }

    /// <summary>What was saved elsewhere after the page was opened stays; only the changed time is written.</summary>
    [Test]
    public void ChangesSavedElsewhereStay()
    {
        var cut = this.Open();
        Chip(cut, "03:00, Kanturu").KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        Chip(cut, "12:00, Fixed Boss").KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        var kanturu = this._rows[typeof(KanturuStartPlugIn)];
        kanturu.CustomConfiguration = KanturuText.Replace("\"SomethingNew\": 7", "\"SomethingNew\": 8", StringComparison.Ordinal).Replace("06:00:00", "05:00:00", StringComparison.Ordinal);
        var bosses = this._rows[typeof(WorldBossesPlugIn)];
        var elsewhere = PlugInSettings.Parse<WorldBossesConfiguration>(bosses.CustomConfiguration)!;
        elsewhere.Bosses.ElementAt(0).DespawnMinutes = 77;
        elsewhere.Bosses.ElementAt(1).EveryHours = 8;
        bosses.SetConfiguration(elsewhere, null);

        cut.Find("#timetable-save").Click();

        Assert.That(this._errors, Is.Empty);
        var expected = JsonNode.Parse(kanturu.CustomConfiguration!)!;
        Assert.That((int)expected["SomethingNew"]!, Is.EqualTo(8));
        Assert.That((string?)expected["TaskDuration"], Is.EqualTo("05:00:00"));
        Assert.That(expected["Timetable"]!["$values"]!.ToJsonString(), Is.EqualTo("[\"03:15:00\",\"11:00:00\"]"));
        var saved = PlugInSettings.Parse<WorldBossesConfiguration>(bosses.CustomConfiguration)!;
        Assert.That((saved.Bosses.ElementAt(0).FixedTimes, saved.Bosses.ElementAt(0).DespawnMinutes, saved.Bosses.ElementAt(1).EveryHours), Is.EqualTo(("11:45, 20:00", 77, 8)));
    }

    /// <summary>The same value changed elsewhere isn't overwritten: the host is told so, and the input stays. Everything else is saved.</summary>
    /// <param name="language">The language.</param>
    /// <param name="expected">The start of the message.</param>
    [TestCase("en", "Not saved: World bosses.")]
    [TestCase("vi", "Chưa lưu: Boss thế giới.")]
    public void TheSameValueChangedElsewhereIsRefused(string language, string expected)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var cut = this.Open();
        Chip(cut, language == "vi" ? "03:00, Tháp Tinh Luyện Kanturu" : "03:00, Kanturu").KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        Chip(cut, "12:00, Fixed Boss").KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        cut.Find("#on-boss-every").Change(!cut.Find("#on-boss-every").HasAttribute("checked"));
        cut.Find("#tt-show-bosses").Change(false);
        var bosses = this._rows[typeof(WorldBossesPlugIn)];
        var elsewhere = PlugInSettings.Parse<WorldBossesConfiguration>(bosses.CustomConfiguration)!;
        elsewhere.Bosses.ElementAt(0).FixedTimes = "09:00";
        bosses.SetConfiguration(elsewhere, null);
        var before = bosses.CustomConfiguration;

        for (var i = 0; i < 2; i++)
        {
            cut.Find("#timetable-save").Click();
            Assert.That(bosses.CustomConfiguration, Is.EqualTo(before));
            Assert.That(this._errors, Has.Count.EqualTo(i + 1));
            Assert.That(this._errors[i], Does.StartWith(expected));
            Chip(cut, "11:45, Fixed Boss");
        }

        Assert.That(this._rows[typeof(KanturuStartPlugIn)].CustomConfiguration, Does.Contain("03:15:00"));
        Assert.That(PlugInSettings.Parse<TimetableConfiguration>(this._rows[typeof(TimetablePlugIn)].CustomConfiguration)!.ShowWorldBosses, Is.False);
    }

    /// <summary>Another boss in the same place of the list never gets the times of the moved one.</summary>
    [Test]
    public void AnotherOrderOfTheBossesIsRefused()
    {
        var cut = this.Open();
        Chip(cut, "12:00, Fixed Boss").KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        var bosses = this._rows[typeof(WorldBossesPlugIn)];
        var elsewhere = PlugInSettings.Parse<WorldBossesConfiguration>(bosses.CustomConfiguration)!;
        elsewhere.Bosses = elsewhere.Bosses.Reverse().ToList();
        bosses.SetConfiguration(elsewhere, null);
        var before = bosses.CustomConfiguration;
        cut.Find("#timetable-save").Click();
        Assert.That(this._errors, Has.Count.EqualTo(1));
        Assert.That(bosses.CustomConfiguration, Is.EqualTo(before));
    }

    /// <summary>Times of a boss which the game can't read stay until the host enters a new one, and that one is saved.</summary>
    [Test]
    public void UnreadableTimesOfABossCanBeReplaced()
    {
        var row = this._rows[typeof(WorldBossesPlugIn)];
        row.CustomConfiguration = row.CustomConfiguration!.Replace("20:00;12:00", "at noon", StringComparison.Ordinal);
        var cut = this.Open();
        cut.Find("#on-boss-every").Change(!cut.Find("#on-boss-every").HasAttribute("checked"));
        cut.Find("#timetable-save").Click();
        Assert.That(PlugInSettings.Parse<WorldBossesConfiguration>(row.CustomConfiguration)!.Bosses.ElementAt(0).FixedTimes, Is.EqualTo("at noon"));

        cut.Find("#event-boss-fixed").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.FindAll("#event-boss-fixed .daily-times button").Last().Click();
        cut.Find("#event-boss-fixed .daily-times input").Change("18:30");
        cut.Find("#timetable-save").Click();
        Assert.That(this._errors, Is.Empty);
        Assert.That(PlugInSettings.Parse<WorldBossesConfiguration>(row.CustomConfiguration)!.Bosses.ElementAt(0).FixedTimes, Is.EqualTo("18:30"));
    }

    /// <summary>Two events at the same time are named above the calendar.</summary>
    [Test]
    public void EventsAtTheSameTimeAreNamed()
    {
        var cut = this.Open();
        Assert.That(cut.Find(".week-calendar__clashes").TextContent, Does.Contain("start together at 12:00"));
        Assert.That(cut.FindAll(".week-calendar__clashes li").Select(item => item.TextContent), Has.None.Contains("01:30"));
    }

    /// <summary>A line of the host is saved in the form the game reads.</summary>
    [Test]
    public void OwnLinesAreSaved()
    {
        var cut = this.Open();
        cut.FindAll("#timetable-own button").Last().Click();
        cut.Find("#timetable-own .daily-times input").Change("19:15");
        cut.Find("#timetable-players-on").Change(true);
        cut.Find("#timetable-save").Click();
        var row = this._rows[typeof(TimetablePlugIn)];
        var entry = PlugInSettings.Parse<TimetableConfiguration>(row.CustomConfiguration)!.CustomEntries.Single();
        Assert.That((row.IsActive, entry.Id, entry.ScheduleTimes, entry.NameEn), Is.EqualTo((true, "custom-1", "19:15", "Special Event")));
    }

    /// <summary>Editing ExtraPrize on Kanturu saves ExtraPrize while preserving existing $ref references and unknown fields.</summary>
    [Test]
    public void ExtraPrizeOnKanturuSavesAndPreservesReferences()
    {
        var cut = this.Open();
        cut.Find("#event-event-kanturu").TriggerEvent("ontoggle", EventArgs.Empty);
        Assert.That(cut.FindAll("#event-kanturu-extra-prize-recipients"), Is.Empty, "Kanturu has no separate winner choice.");
        cut.Find("#event-kanturu-extra-prize-enabled").Change(true);
        cut.Find("#event-kanturu-extra-prize-zen").Change("45000");
        cut.Find("#timetable-save").Click();

        Assert.That(this._errors, Is.Empty);
        var savedNode = JsonNode.Parse(this._rows[typeof(KanturuStartPlugIn)].CustomConfiguration!)!;
        Assert.Multiple(() =>
        {
            Assert.That((int)savedNode["SomethingNew"]!, Is.EqualTo(7), "Unedited JSON fields must stay preserved.");
            Assert.That(savedNode["Phases"]!["$values"]![0]!["CountedMonsters"]!["$values"]![0]!["$ref"]?.GetValue<string>(), Is.EqualTo("00000600-0162-0000-0000-000000000000"));
            Assert.That((bool)savedNode["ExtraPrize"]!["Enabled"]!, Is.True);
            Assert.That((int)savedNode["ExtraPrize"]!["Zen"]!, Is.EqualTo(45_000));
            Assert.That((int)savedNode["ExtraPrize"]!["Recipients"]!, Is.EqualTo((int)ExtraEventPrizeRecipients.AllFinishers));
        });
    }

    /// <summary>Active Doppelganger and Imperial Guardian definitions render in Other events with finisher-only ExtraPrize and no timetable clashes.</summary>
    [Test]
    public async Task DoppelgangerAndImperialGuardianRenderAndSaveInOtherEventsAsync()
    {
        var provider = this._context.Services.GetRequiredService<IPersistenceContextProvider>();
        using (var setup = provider.CreateNewContext())
        {
            var dg = setup.CreateNew<MiniGameDefinition>();
            dg.Type = MiniGameType.Doppelganger;
            dg.GameLevel = 1;
            this._game.MiniGameDefinitions.Add(dg);

            var ig = setup.CreateNew<MiniGameDefinition>();
            ig.Type = MiniGameType.ImperialGuardian;
            ig.GameLevel = 1;
            this._game.MiniGameDefinitions.Add(ig);

            var dgRow = setup.CreateNew<PlugInConfiguration>();
            dgRow.TypeId = typeof(DoppelgangerFeaturePlugIn).GUID;
            dgRow.IsActive = true;
            dgRow.CustomConfiguration = DoppelgangerText;
            this._game.PlugInConfigurations.Add(dgRow);
            this._rows[typeof(DoppelgangerFeaturePlugIn)] = dgRow;

            var igRow = setup.CreateNew<PlugInConfiguration>();
            igRow.TypeId = typeof(ImperialGuardianFeaturePlugIn).GUID;
            igRow.IsActive = true;
            igRow.SetConfiguration(new ImperialGuardianEventDefinition(), null);
            this._game.PlugInConfigurations.Add(igRow);
            this._rows[typeof(ImperialGuardianFeaturePlugIn)] = igRow;

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        // Re-register managers cleanly using a fresh PluginWriteOperations containing Doppelganger and ImperialGuardian.
        var source = this._context.Services.GetRequiredService<IDataSource<GameConfiguration>>();
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, GoldenInvasionPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, RedDragonInvasionPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, KanturuStartPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, IllusionTempleStartPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, WorldBossesPlugIn>();
        manager.RegisterPlugIn<IPlayerStateChangedPlugIn, TimetablePlugIn>();
        manager.RegisterPlugIn<IFeaturePlugIn, DoppelgangerFeaturePlugIn>();
        manager.RegisterPlugIn<IFeaturePlugIn, ImperialGuardianFeaturePlugIn>();
        var writes = new PluginWriteOperations(provider, source, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), this._writeSettings);
        using var localContext = new BunitContext();
        localContext.JSInterop.Mode = JSRuntimeMode.Loose;
        localContext.Services.AddSingleton(provider);
        localContext.Services.AddSingleton(source);
        localContext.Services.AddSingleton(writes);
        localContext.Services.AddSingleton(Mock.Of<IToastService>());
        localContext.Services.AddSingleton(Mock.Of<ILogger<Timetable>>());
        localContext.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var cut = localContext.Render<Timetable>();
        cut.WaitForState(() => cut.FindAll("#timetable-save").Count == 1, TimeSpan.FromSeconds(10));

        Assert.That(cut.FindAll("#timetable-other-events #event-event-doppelganger"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#timetable-other-events #event-event-imperialguardian"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#week-only").TextContent, Does.Not.Contain("Doppelganger"));

        cut.Find("#event-event-doppelganger").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find("#event-doppelganger-extra-prize-enabled").Change(true);
        cut.Find("#event-doppelganger-extra-prize-zen").Change("88000");

        cut.Find("#event-event-imperialguardian").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find("#event-imperialguardian-extra-prize-enabled").Change(true);
        cut.Find("#event-imperialguardian-extra-prize-zen").Change("99000");

        cut.Find("#timetable-save").Click();

        var savedDgRaw = this._rows[typeof(DoppelgangerFeaturePlugIn)].CustomConfiguration!;
        var savedDgJson = JsonNode.Parse(savedDgRaw)!.AsObject();
        var originalDgJson = JsonNode.Parse(DoppelgangerText)!.AsObject();
        var savedDg = PlugInSettings.Parse<DoppelgangerEventDefinition>(savedDgRaw)!;
        var savedIg = PlugInSettings.Parse<ImperialGuardianEventDefinition>(this._rows[typeof(ImperialGuardianFeaturePlugIn)].CustomConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That(savedDg.ExtraPrize.Enabled, Is.True);
            Assert.That(savedDg.ExtraPrize.Zen, Is.EqualTo(88_000));
            Assert.That(JsonNode.DeepEquals(savedDgJson["HerdMonsters"], originalDgJson["HerdMonsters"]), Is.True, savedDgRaw);
            Assert.That(JsonNode.DeepEquals(savedDgJson["InterimChestMonsters"], originalDgJson["InterimChestMonsters"]), Is.True, savedDgRaw);
            Assert.That(JsonNode.DeepEquals(savedDgJson["IceWalker"], originalDgJson["IceWalker"]), Is.True, savedDgRaw);
            Assert.That(JsonNode.DeepEquals(savedDgJson["FinalRewardChest"], originalDgJson["FinalRewardChest"]), Is.True, savedDgRaw);
            Assert.That(savedDgJson["SomethingNew"]?.GetValue<int>(), Is.EqualTo(42), savedDgRaw);
            Assert.That(savedIg.ExtraPrize.Enabled, Is.True);
            Assert.That(savedIg.ExtraPrize.Zen, Is.EqualTo(99_000));
        });
    }

    /// <summary>Verifies Arena hides all ExtraPrize boxes and Classic hides inactive mini-games.</summary>
    [Test]
    public void ArenaHidesExtraPrizes_AndClassicHidesInactiveEvents()
    {
        EventScheduleBook.IsArenaForTests.Value = true;
        try
        {
            var arenaCut = this.Open();
            arenaCut.Find("#event-event-kanturu").TriggerEvent("ontoggle", EventArgs.Empty);
            Assert.That(arenaCut.FindAll(".extra-prize"), Is.Empty, "Arena must show no ExtraPrize box.");
        }
        finally
        {
            EventScheduleBook.IsArenaForTests.Value = null;
        }

        // Deactivate IllusionTemple MiniGameDefinition + plugin switch (simulating Classic 0.97d) and verify it hides cleanly.
        this._game.MiniGameDefinitions.Single(d => d.Type == MiniGameType.IllusionTemple).IsActive = false;
        this._rows[typeof(IllusionTempleStartPlugIn)].IsActive = false;
        var classicCut = this.Open();
        Assert.That(classicCut.FindAll("#event-event-illusiontemple"), Is.Empty, "Inactive Classic mini-game must stay hidden.");
    }

    private static AngleSharp.Dom.IElement Chip(IRenderedComponent<Timetable> cut, string title) =>
        cut.FindAll(".week-chip").First(chip => chip.GetAttribute("title")!.StartsWith(title, StringComparison.Ordinal));

    private HNMO.GameLogic.MiniGames.PrizeBag Prize() =>
        PlugInSettings.Parse<IllusionTempleStartConfiguration>(this._rows[typeof(IllusionTempleStartPlugIn)].CustomConfiguration)!.WinnerPrize;

    private Dictionary<Type, string> Stored() => this._rows.ToDictionary(row => row.Key, row => row.Value.IsActive + row.Value.CustomConfiguration);

    private IRenderedComponent<Timetable> Open()
    {
        var cut = this._context.Render<Timetable>();
        cut.WaitForState(() => this._errors.Count > 0 || cut.FindAll("#timetable-save").Count == 1, TimeSpan.FromSeconds(10));
        Assert.That(this._errors, Is.Empty);
        return cut;
    }
}
