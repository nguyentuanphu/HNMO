// <copyright file="BotTestRunTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Diagnostics;
using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The quick test run with one bot, with the real game data of every season: the bot hunts in its own world, and nothing of it
/// reaches the settings or the accounts of the server.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BotTestRunTest
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>The computer of the tests is busy; that must not end a run here.</summary>
    [OneTimeSetUp]
    public void IgnoreTheLoad() => BotTestRun.EndsOnLoad = false;

    /// <summary>As before.</summary>
    [OneTimeTearDown]
    public void HeedTheLoad() => BotTestRun.EndsOnLoad = true;

    /// <summary>A bot of a season kills monsters and gains experience in its own world.</summary>
    /// <param name="season">The season.</param>
    /// <param name="classNumber">The class.</param>
    /// <param name="level">The level it starts with.</param>
    [TestCase("s6", 4, 1)]
    [TestCase("s6", 0, 150)]
    [TestCase("classic", 4, 1)]
    public async Task ABotHuntsInItsOwnWorldAsync(string season, int classNumber, int level)
    {
        var (provider, original) = await CreateAsync(season).ConfigureAwait(false);
        var saved = DescribeSaveFolder();
        var recovery = original.RecoveryInterval;
        var copyWatch = Stopwatch.StartNew();
        var copy = await GameConfigurationCopy.CreateAsync(original).ConfigureAwait(false);
        TestContext.Out.WriteLine($"copy: {copyWatch.ElapsedMilliseconds} ms");
        var world = BotTestWorld.Create(copy, new InMemoryPersistenceContextProvider(), 20);
        await using var run = await BotTestRun.StartAsync(world, new BotTestSettings((byte)classNumber, level, null, TimeSpan.FromMinutes(5))).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < Patience && run.Latest is not { Monsters: > 4, Experience: > 0 })
        {
            await Task.Delay(500).ConfigureAwait(false);
        }

        var bot = run.Bots[0].Bot;
        await run.StopAsync().ConfigureAwait(false);

        // What a bot begins while it leaves can't work any more; that isn't a fault.
        BotTestWorld.Failed(bot!, BotTestParts.Shop, "Only because the run is over");
        Assert.That(run.Problems.Select(problem => problem.Text), Has.None.Contains("Only because the run is over"));
        TestContext.Out.WriteLine($"{watch.Elapsed.TotalSeconds:0} s: {run.Latest}");
        foreach (var problem in run.Problems)
        {
            TestContext.Out.WriteLine($"{(problem.IsError ? "ERROR" : "warning")} x{problem.Count} {problem.Source}: {problem.Text}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(run.Latest?.Monsters, Is.GreaterThan(4), "the bot killed monsters");
            Assert.That(run.Latest?.Experience, Is.GreaterThan(0), "the bot gained experience");
            Assert.That(run.IsRunning, Is.False);
            Assert.That(run.Problems.Select(problem => problem.Text), Is.Empty);
            Assert.That(original.RecoveryInterval, Is.EqualTo(recovery), "the server's own settings stay as they are");
            Assert.That(copy.Maps.First(), Is.Not.SameAs(original.Maps.First()), "the world has its own settings");
        });
        using var players = provider.CreateNewPlayerContext(original);
        Assert.That((await players.GetAsync<Account>().ConfigureAwait(false)).Any(account => account.IsBot), Is.False, "no account in the server's own data");
        Assert.That(DescribeSaveFolder(), Is.EqualTo(saved), "the save folder stays as it was");
    }

    /// <summary>
    /// Many bots of every class play at once: they trade, do quests and enter an event, and the items and the zen are right
    /// afterwards.
    /// </summary>
    /// <param name="season">The season.</param>
    /// <param name="classes">How many classes the season has at the start.</param>
    /// <param name="level">The level the bots start with.</param>
    [TestCase("s6", 7, 220)]
    [TestCase("classic", 4, 160)]
    public async Task ManyBotsTryEveryPartAsync(string season, int classes, int level)
    {
        var (_, original) = await CreateAsync(season).ConfigureAwait(false);
        var copy = await GameConfigurationCopy.CreateAsync(original).ConfigureAwait(false);
        var classNumbers = BotTestSettings.GetClasses(copy).Select(c => c.Number).ToList();
        Assert.That(classNumbers, Has.Count.GreaterThanOrEqualTo(classes));
        var world = BotTestWorld.Create(copy, new InMemoryPersistenceContextProvider(), 10);
        var watch = Stopwatch.StartNew();
        var minutes = double.TryParse(Environment.GetEnvironmentVariable("HNMO_BIG_RUN_MINUTES"), out var chosen) ? chosen : 1.5;
        var perClass = int.TryParse(Environment.GetEnvironmentVariable("HNMO_BIG_RUN_BOTS"), out var number) ? number : 2;
        await using var run = await BotTestRun.StartAsync(world, new BotTestSettings(classNumbers, perClass, level, null, TimeSpan.FromMinutes(minutes), BotTestParts.All)).ConfigureAwait(false);
        TestContext.Out.WriteLine($"start: {watch.ElapsedMilliseconds} ms, {run.Bots.Count} bots");
        while (run.IsRunning)
        {
            await Task.Delay(500).ConfigureAwait(false);
        }

        TestContext.Out.WriteLine($"end: {run.End}, share {run.HighestShare:P0}, delay {run.LongestDelay.TotalMilliseconds:0} ms");
        foreach (var part in run.Parts)
        {
            TestContext.Out.WriteLine(part);
        }

        foreach (var bot in run.Bots)
        {
            TestContext.Out.WriteLine($"{bot.CharacterName} {bot.ClassName}: {bot.Latest}");
        }

        foreach (var problem in run.Problems)
        {
            TestContext.Out.WriteLine($"{(problem.IsError ? "ERROR" : "warning")} x{problem.Count} {problem.FirstAfter:mm\\:ss} {problem.Bot} {problem.Map} {problem.Source}: {problem.Text}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(run.End, Is.EqualTo(BotTestEnd.TimeOver));
            Assert.That(run.Bots.Select(bot => bot.CharacterName).Distinct().Count(), Is.EqualTo(classNumbers.Count * perClass));
            Assert.That(run.Parts.Where(part => part.Part is BotTestParts.Hunt or BotTestParts.Trade or BotTestParts.ChaosMachine or BotTestParts.Quests && part.Worked == 0), Is.Empty);
            Assert.That(run.Problems.Where(problem => problem.IsError).Select(problem => problem.Text), Is.Empty);
        });
    }

    /// <summary>
    /// Every class fights every other one: nobody becomes an outlaw, each fight is written down once, and the run ends by itself.
    /// </summary>
    /// <param name="season">The season.</param>
    /// <param name="level">The level of the bots.</param>
    /// <param name="allowsHealingPotions">If set, they drink healing potions.</param>
    [TestCase("s6", 220, false)]
    [TestCase("classic", 160, true)]
    public async Task EveryClassFightsEveryOtherOneAsync(string season, int level, bool allowsHealingPotions)
    {
        var (_, original) = await CreateAsync(season).ConfigureAwait(false);
        var monsters = original.Maps.Sum(map => map.MonsterSpawns.Count);
        var copy = await GameConfigurationCopy.CreateAsync(original).ConfigureAwait(false);
        var classNumbers = BotTestSettings.GetClasses(copy).Select(c => c.Number).ToList();
        var fightsPerPair = int.TryParse(Environment.GetEnvironmentVariable("HNMO_FIGHTS_PER_PAIR"), out var number) ? number : 1;
        var world = BotTestWorld.Create(copy, new InMemoryPersistenceContextProvider(), 1);
        var settings = new BotTestSettings(classNumbers, 2, level, null, BotTestSettings.MaximumDuration, BotTestParts.Pairs) { FightsPerPair = fightsPerPair, AllowsHealingPotions = allowsHealingPotions };
        await using var run = await BotTestRun.StartAsync(world, settings).ConfigureAwait(false);
        var weapons = run.Bots.Select(bot => bot.Bot!.Inventory!.EquippedItems.Where(item => item.Definition is { Group: <= 5, IsAmmunition: false }).Max(item => (int?)item.Definition!.DropLevel) ?? 0).ToList();
        var outlaws = 0;
        while (run.IsRunning)
        {
            outlaws += run.Bots.Count(bot => bot.Bot?.SelectedCharacter?.State > HeroState.Normal);
            await Task.Delay(200).ConfigureAwait(false);
        }

        TestContext.Out.WriteLine($"end: {run.End} after {run.Elapsed}, share {run.HighestShare:P0}");
        foreach (var pair in run.Fights)
        {
            TestContext.Out.WriteLine($"{pair.FirstClass} - {pair.SecondClass}: {pair.FirstWins}:{pair.SecondWins}, undecided {pair.Undecided}, {pair.AverageTime.TotalSeconds:0.0} s, {pair.FirstDamagePerSecond:0} : {pair.SecondDamagePerSecond:0}");
        }

        foreach (var problem in run.Problems)
        {
            TestContext.Out.WriteLine($"{(problem.IsError ? "ERROR" : "warning")} x{problem.Count} {problem.FirstAfter:mm\\:ss} {problem.Bot} {problem.Map} {problem.Source}: {problem.Text}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(run.End, Is.EqualTo(BotTestEnd.Done));
            Assert.That(run.Fights, Has.Count.EqualTo(classNumbers.Count * (classNumbers.Count - 1) / 2));
            Assert.That(run.Fights.Select(pair => pair.Fights), Is.All.EqualTo(fightsPerPair));
            Assert.That(run.Fights.Sum(pair => pair.FirstWins + pair.SecondWins), Is.GreaterThan(0), "somebody won");
            Assert.That(weapons, Is.All.GreaterThan(50), "everybody has a weapon for the level, not the first one");
            Assert.That(outlaws, Is.Zero, "nobody becomes an outlaw");
            Assert.That(run.Parts.Select(part => part.Part), Is.EqualTo(new[] { BotTestParts.Pairs }));
            Assert.That(run.Problems.Where(problem => problem.IsError).Select(problem => problem.Text), Is.Empty);
            Assert.That(original.Maps.Sum(map => map.MonsterSpawns.Count), Is.EqualTo(monsters), "the server keeps its monsters");
        });
    }

    /// <summary>
    /// Every class levels up to a goal. HNMO_LEVEL_GOAL, HNMO_LEVEL_MINUTES and HNMO_LEVEL_SPEED set it higher for a look by hand.
    /// </summary>
    /// <param name="season">The season.</param>
    [TestCase("s6")]
    [TestCase("classic")]
    public async Task EveryClassLevelsUpAsync(string season)
    {
        var goal = int.TryParse(Environment.GetEnvironmentVariable("HNMO_LEVEL_GOAL"), out var level) ? level : 5;
        var minutes = int.TryParse(Environment.GetEnvironmentVariable("HNMO_LEVEL_MINUTES"), out var time) ? time : 8;
        var speed = int.TryParse(Environment.GetEnvironmentVariable("HNMO_LEVEL_SPEED"), out var factor) ? factor : BotTestSettings.MaximumLevelSpeed;
        var (_, original) = await CreateAsync(season).ConfigureAwait(false);
        var copy = await GameConfigurationCopy.CreateAsync(original).ConfigureAwait(false);
        var classes = BotTestSettings.GetClasses(copy).Select(c => (c.Number, Name: c.Name.ToString())).ToList();
        var world = BotTestWorld.Create(copy, new InMemoryPersistenceContextProvider(), speed);
        await using var run = await BotTestRun.StartAsync(world, new BotTestSettings([.. classes.Select(c => c.Number)], 1, 1, null, TimeSpan.FromMinutes(minutes), BotTestParts.LevelRun) { TargetLevel = goal }).ConfigureAwait(false);
        while (run.IsRunning)
        {
            await Task.Delay(500).ConfigureAwait(false);
        }

        TestContext.Out.WriteLine($"end: {run.End} after {run.Elapsed}, share {run.HighestShare:P0}, delay {run.LongestDelay.TotalMilliseconds:0} ms");
        foreach (var line in run.Levels)
        {
            TestContext.Out.WriteLine($"{line.ClassName}: level {line.HighestLevel}, {line.Kills} monsters, {line.Deaths} deaths; {string.Join(", ", line.Steps.Select(step => step.Reached == 0 ? $"{step.Level}: -" : $"{step.Level}: {step.Time:h\\:mm\\:ss}"))}");
        }

        foreach (var problem in run.Problems)
        {
            TestContext.Out.WriteLine($"{(problem.IsError ? "ERROR" : "warning")} x{problem.Count} {problem.FirstAfter:mm\\:ss} {problem.Bot} {problem.Map} {problem.Source}: {problem.Text}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(run.Levels.Select(line => line.ClassName), Is.EqualTo(classes.Select(c => c.Name)));
            Assert.That(run.Levels.Select(line => line.Kills), Is.All.GreaterThan(0));
            Assert.That(run.Problems.Where(problem => problem.IsError).Select(problem => problem.Text), Is.Empty);
            if (goal == 5)
            {
                Assert.That(run.End, Is.EqualTo(BotTestEnd.Done));
                Assert.That(run.Levels.Select(line => line.Steps[0]).Select(step => (step.Level, step.Reached)), Is.All.EqualTo((5, 1)));
                Assert.That(run.Levels.Select(line => line.Steps[0].Time), Is.All.GreaterThan(TimeSpan.Zero));
            }
        });
    }

    /// <summary>The levels of the report lead to the goal, whatever it is.</summary>
    [Test]
    public void TheStepsLeadToTheGoal()
    {
        Assert.That(BotTestLevels.GetSteps(1, 220), Is.EqualTo(new[] { 10, 20, 50, 100, 150, 200, 220 }));
        Assert.That(BotTestLevels.GetSteps(100, 150), Is.EqualTo(new[] { 150 }));
        Assert.That(BotTestLevels.GetSteps(1, 5), Is.EqualTo(new[] { 5 }));
    }

    /// <summary>
    /// Bots play the events from their start to their end. That takes the normal time of the events, so by default only until they
    /// all run; with HNMO_EVENTS_TO_THE_END=1 until the last one is over.
    /// </summary>
    /// <param name="season">The season.</param>
    /// <param name="level">The level of the bots.</param>
    [TestCase("s6", 220)]
    [TestCase("classic", 160)]
    public async Task BotsPlayTheEventsAsync(string season, int level)
    {
        var (_, original) = await CreateAsync(season).ConfigureAwait(false);
        var copy = await GameConfigurationCopy.CreateAsync(original).ConfigureAwait(false);
        var classNumbers = BotTestSettings.GetClasses(copy).Select(c => c.Number).ToList();
        var possible = BotTestSettings.AvailableEvents.Where(type => BotTestEvents.FindDefinition(copy, type, level) is not null).ToList();
        Assert.That(possible, Has.Count.GreaterThan(1));
        var isToTheEnd = Environment.GetEnvironmentVariable("HNMO_EVENTS_TO_THE_END") == "1";
        var world = BotTestWorld.Create(copy, new InMemoryPersistenceContextProvider(), 1);
        await using var run = await BotTestRun.StartAsync(world, new BotTestSettings(classNumbers, 1, level, null, BotTestSettings.MaximumDuration, BotTestParts.EventRun) { Events = BotTestSettings.AvailableEvents }).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        while (run.IsRunning && (isToTheEnd || (watch.Elapsed < TimeSpan.FromMinutes(3) && run.Events.Any(line => line.State == BotTestEventState.Waiting || (line.State == BotTestEventState.Playing && line.Kills == 0 && line.Type != MiniGameType.ChaosCastle)))))
        {
            await Task.Delay(500).ConfigureAwait(false);
        }

        if (!isToTheEnd)
        {
            await run.StopAsync().ConfigureAwait(false);
        }

        TestContext.Out.WriteLine($"end: {run.End} after {run.Elapsed}, share {run.HighestShare:P0}, delay {run.LongestDelay.TotalMilliseconds:0} ms");
        foreach (var line in run.Events)
        {
            TestContext.Out.WriteLine(line);
        }

        foreach (var bot in run.Bots)
        {
            TestContext.Out.WriteLine($"{bot.CharacterName} {bot.ClassName}: {bot.Latest}");
        }

        foreach (var problem in run.Problems)
        {
            TestContext.Out.WriteLine($"{(problem.IsError ? "ERROR" : "warning")} x{problem.Count} {problem.FirstAfter:mm\\:ss} {problem.Bot} {problem.Map} {problem.Source}: {problem.Text}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(run.End, Is.EqualTo(isToTheEnd ? BotTestEnd.Done : BotTestEnd.Stopped));
            Assert.That(run.Events.Select(line => line.Type), Is.EqualTo(BotTestSettings.AvailableEvents));
            Assert.That(run.Events.Where(line => possible.Contains(line.Type)).Select(line => line.State), Is.All.EqualTo(isToTheEnd ? BotTestEventState.Finished : BotTestEventState.Playing));
            Assert.That(run.Events.Where(line => possible.Contains(line.Type)).Select(line => line.Guests), Is.All.GreaterThanOrEqualTo(classNumbers.Count));
            Assert.That(run.Events.Sum(line => line.Kills), Is.GreaterThan(0), "they fight in there");
            Assert.That(run.Problems.Where(problem => problem.IsError).Select(problem => problem.Text), Is.Empty);
        });
    }

    /// <summary>
    /// With classes of both kinds, a level which only fits the lower limits of the Magic Gladiator and the others like it lets
    /// these in.
    /// </summary>
    [Test]
    public async Task OnlyTheClassesWithLowerLimitsEnterAsync()
    {
        const int level = 12;
        var (_, original) = await CreateAsync("s6").ConfigureAwait(false);
        var copy = await GameConfigurationCopy.CreateAsync(original).ConfigureAwait(false);
        Assert.That(BotTestEvents.FindDefinition(copy, MiniGameType.BloodCastle, level), Is.Null, "too low for the others");
        var classes = BotTestSettings.GetClasses(copy);
        var world = BotTestWorld.Create(copy, new InMemoryPersistenceContextProvider(), 1);
        await using var run = await BotTestRun.StartAsync(world, new BotTestSettings([.. classes.Select(c => c.Number)], 1, level, null, TimeSpan.FromMinutes(5), BotTestParts.EventRun) { Events = [MiniGameType.BloodCastle] }).ConfigureAwait(false);
        Assert.That(run.Bots.Select(bot => bot.ClassName), Is.EquivalentTo(classes.Where(c => c.IsSpecialClass()).Select(c => c.Name.ToString())));
        Assert.That(() => run.Events.Single().Guests, Is.EqualTo(run.Bots.Count).After(30_000, 100));
        Assert.That(run.Problems.Where(problem => problem.IsError).Select(problem => problem.Text), Is.Empty);
    }

    /// <summary>When fewer bots got in than an event needs, the report says so.</summary>
    [Test]
    public async Task TooFewGuestsAreReportedAsync()
    {
        var (_, original) = await CreateAsync("s6").ConfigureAwait(false);
        var copy = await GameConfigurationCopy.CreateAsync(original).ConfigureAwait(false);
        var definition = BotTestEvents.FindDefinition(copy, MiniGameType.BloodCastle, 220)!;
        var world = BotTestWorld.Create(copy, new InMemoryPersistenceContextProvider(), 1);
        await using var run = await BotTestRun.StartAsync(world, new BotTestSettings([BotTestSettings.GetClasses(copy)[0].Number], 1, 220, null, TimeSpan.FromMinutes(5), BotTestParts.None) { Events = [] }).ConfigureAwait(false);
        definition.MinimumPlayerCount = 2;

        var entered = await BotTestEvent.EnterAsync(world, definition, run.Bots, BotTestParts.EventRun, CancellationToken.None).ConfigureAwait(false);

        Assert.That(entered?.Guests, Has.Count.EqualTo(1));
        var report = world.PartLog.GetReport(BotTestParts.EventRun).Single();
        Assert.That(report.ToString(), Does.Contain("Too few bots got into an event"));
    }

    /// <summary>Every file of the save folder with its content.</summary>
    /// <returns>One line for each file.</returns>
    internal static IReadOnlyList<string> DescribeSaveFolder()
    {
        var folder = HNMO.GameLogic.PlugIns.HnmoSaveFolder.Default.Directory;
        return !Directory.Exists(folder)
            ? []
            : [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal)
                .Select(file => $"{Path.GetRelativePath(folder, file)} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)))}")];
    }

    private static async Task<(InMemoryPersistenceContextProvider Provider, GameConfiguration Configuration)> CreateAsync(string season)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase data = season == "classic"
            ? new Version097d.DataInitialization(provider, NullLoggerFactory.Instance)
            : new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance);
        await data.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        if (HnmoSeasonInstance.IsSecondary)
        {
            // Started with HNMO_SEASON=s9 or arena: what these seasons have of their own comes with the updates.
            var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
            plugIns.DiscoverAndRegisterPlugInsOf<IConfigurationUpdatePlugIn>();
            var updates = new DataUpdateService(provider, plugIns);
            var available = (await updates.DetermineAvailableUpdatesAsync().ConfigureAwait(false)).ToList();
            await updates.ApplyUpdatesAsync(available, new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>()).ConfigureAwait(false);
            TestContext.Out.WriteLine($"{HnmoSeasonInstance.Current}: {available.Count} updates");
        }

        using var context = provider.CreateNewContext();
        return (provider, (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First());
    }
}
