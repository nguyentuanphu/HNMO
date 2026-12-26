// <copyright file="BotMapSearchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Offline;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// The search of a bot for a better map: it asks for each kind of monster once, waits after a search without a result,
/// and still finds the same maps as when it judged every spawn area of every map.
/// </summary>
[TestFixture]
public class BotMapSearchTests
{
    /// <summary>
    /// In the data of each realm, bots from the first level to the strongest find the same best monster on every map as
    /// the search did before. Season 6.3 and the Arena have the same maps and monsters.
    /// </summary>
    /// <param name="realm">The realm.</param>
    /// <param name="minimumDifferentAnswers">How many different answers there are at least, so the test isn't empty.</param>
    [TestCase("Season 6.3, Arena", 20)]
    [TestCase("Season 9", 20)]
    [TestCase("Classic", 10)]
    public async Task TheMapsAreJudgedAsBeforeAsync(string realm, int minimumDifferentAnswers)
    {
        var configuration = await CreateConfigurationAsync(realm).ConfigureAwait(false);
        var answers = new HashSet<int>();
        foreach (var (level, damage, defense, health) in new[]
                 {
                     (1, 15, 5, 100), (10, 40, 20, 250), (25, 80, 50, 500), (40, 130, 90, 900), (60, 200, 140, 1500), (80, 280, 200, 2200),
                     (100, 380, 260, 3000), (150, 550, 350, 4500), (220, 900, 500, 7000), (330, 1800, 900, 12000), (400, 4000, 1800, 30000), (400, 20000, 9000, 100000),
                 })
        {
            var bot = await CreateBotAsync(level, damage, defense, health).ConfigureAwait(false);
            var judge = new SafeTargetJudge(bot);
            foreach (var map in configuration.Maps)
            {
                foreach (var minimumLevel in new[] { 0, 95 })
                {
                    var before = BestSafeLevelBefore(bot, map, minimumLevel);
                    Assert.That(BotNavigator.BestSafeLevel(judge, map, minimumLevel), Is.EqualTo(before), $"level {level}, map {map.Number}, from level {minimumLevel}");
                    answers.Add(before);
                }
            }
        }

        Assert.That(answers, Has.Count.GreaterThanOrEqualTo(minimumDifferentAnswers));
    }

    /// <summary>A whole search asks for each monster once, however many spawn areas it has.</summary>
    [Test]
    public async Task EachKindOfMonsterIsReadOnceAsync()
    {
        var reads = 0;
        var monsters = Enumerable.Range(1, 3).Select(number => new CountingMonster(number * 5, () => reads++)).ToList();
        var map = new BasicModel.GameMapDefinition();
        foreach (var monster in monsters)
        {
            for (var i = 0; i < 100; i++)
            {
                map.MonsterSpawns.Add(new BasicModel.MonsterSpawnArea { MonsterDefinition = monster, Quantity = 1, SpawnTrigger = SpawnTrigger.Automatic });
            }
        }

        var bot = await CreateBotAsync(1, 15, 5, 100).ConfigureAwait(false);
        BotNavigator.BestSafeLevel(new SafeTargetJudge(bot), map);
        var first = reads;
        for (var i = 0; i < 50; i++)
        {
            BotNavigator.BestSafeLevel(new SafeTargetJudge(bot), map);
        }

        Assert.That(first, Is.LessThanOrEqualTo(monsters.Count * 7), "the level of each kind, then its six values");
        Assert.That(reads, Is.EqualTo(first), "the next searches ask for nothing again");
    }

    /// <summary>A spawn which the host adds counts as soon as the kinds of the map are read again.</summary>
    [Test]
    public async Task AChangedMapIsReadAgainAsync()
    {
        var bot = await CreateBotAsync(1, 15, 5, 100).ConfigureAwait(false);
        var map = new BasicModel.GameMapDefinition();
        Assert.That(BotNavigator.BestSafeLevel(new SafeTargetJudge(bot), map), Is.Zero);
        map.MonsterSpawns.Add(new BasicModel.MonsterSpawnArea { MonsterDefinition = new CountingMonster(3, () => { }), Quantity = 1, SpawnTrigger = SpawnTrigger.Automatic });
        HuntableMonsters.Forget(map);
        Assert.That(BotNavigator.BestSafeLevel(new SafeTargetJudge(bot), map), Is.EqualTo(3));
    }

    /// <summary>After a search without a result the bot waits, but a level up or the end of the pause lets it search again.</summary>
    /// <param name="change">What happens after the fruitless search.</param>
    /// <param name="isFound">Whether the bot goes to the new map.</param>
    [TestCase("nothing", false)]
    [TestCase("level up", true)]
    [TestCase("reset", true)]
    [TestCase("time", true)]
    [TestCase("no attack for a long time", true)]
    public async Task AFruitlessSearchIsNotRepeatedAtOnceAsync(string change, bool isFound)
    {
        var (gameContext, home, better) = BotForbiddenHomeMapTests.CreateTwoMapContext();
        BotForbiddenHomeMapTests.AddSafeMonsterSpawn(gameContext, home, level: 5);
        BotForbiddenHomeMapTests.AddSafeMonsterSpawn(gameContext, better, level: 45);
        var bot = await BotForbiddenHomeMapTests.CreateBotOnMapAsync(gameContext, home, home).ConfigureAwait(false);
        bot.Attributes![Stats.Level] = 100;
        bot.Attributes[Stats.MaximumHealth] = 1000;
        bot.Attributes[Stats.CurrentHealth] = 1000;
        foreach (var attribute in new[] { Stats.MinimumPhysBaseDmg, Stats.MaximumPhysBaseDmg, Stats.DefensePvm })
        {
            bot.Attributes.AddElement(new HNMO.AttributeSystem.SimpleElement(500, HNMO.AttributeSystem.AggregateType.AddRaw), attribute);
        }

        bot.LastAttackUtc = DateTime.UtcNow;
        var time = new BotForbiddenHomeMapTests.ManualTimeProvider(new DateTimeOffset(2026, 11, 22, 6, 0, 0, TimeSpan.Zero));
        var navigator = new BotNavigator(bot, time);
        time.Advance(TimeSpan.FromMinutes(10));
        Assert.That(await navigator.TryEscapeOrWarpAsync().ConfigureAwait(false), Is.False, "there is no way to the better map yet");

        gameContext.Configuration.WarpList.Add(new BasicModel.WarpInfo { Name = "Better", Costs = 0, LevelRequirement = 1, Gate = better.ExitGates.First() });
        switch (change)
        {
            case "level up":
                bot.Attributes[Stats.Level] = 101;
                break;
            case "reset":
                bot.Attributes[Stats.Resets] = 1;
                break;
            case "time":
                time.Advance(TimeSpan.FromSeconds(40));
                break;
            case "no attack for a long time":
                bot.LastAttackUtc = DateTime.UtcNow.AddHours(-1);
                break;
            default:
                time.Advance(TimeSpan.FromSeconds(20));
                break;
        }

        Assert.That(await navigator.TryEscapeOrWarpAsync().ConfigureAwait(false), Is.EqualTo(isFound));
    }

    /// <summary>Another item, or another level of a worn one, is another state of the bot.</summary>
    [Test]
    public async Task AChangedItemIsAnotherStateAsync()
    {
        var bot = await CreateBotAsync(1, 15, 5, 100).ConfigureAwait(false);
        var naked = FruitlessMapSearch.Of(bot);
        Assert.That(FruitlessMapSearch.Of(bot), Is.EqualTo(naked));
        var item = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Width = 1, Height = 1, Durability = 10 }, Durability = 10 };
        await bot.Inventory!.AddItemAsync(InventoryConstants.ArmorSlot, item).ConfigureAwait(false);
        var dressed = FruitlessMapSearch.Of(bot);
        Assert.That(dressed, Is.Not.EqualTo(naked));
        item.Level = 1;
        Assert.That(FruitlessMapSearch.Of(bot), Is.Not.EqualTo(dressed));
    }

    /// <summary>Measures one search over all maps of Season 6.3, before and now.</summary>
    [Test]
    [Explicit("A measurement, no check.")]
    public async Task MeasureAsync()
    {
        var configuration = await CreateConfigurationAsync("Season 6.3, Arena").ConfigureAwait(false);
        var bot = await CreateBotAsync(330, 1800, 900, 12000).ConfigureAwait(false);
        Run("before", 200, map => BestSafeLevelBefore(bot, map, 0));
        SafeTargetJudge judge = null!;
        Run("now", 2000, map => BotNavigator.BestSafeLevel(judge, map));

        void Run(string name, int rounds, Func<GameMapDefinition, int> best)
        {
            for (var warmUp = 0; warmUp < 2; warmUp++)
            {
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                var watch = Stopwatch.StartNew();
                for (var i = 0; i < rounds; i++)
                {
                    judge = new SafeTargetJudge(bot);
                    foreach (var map in configuration.Maps)
                    {
                        best(map);
                    }
                }

                TestContext.Out.WriteLine($"{name}: {watch.Elapsed.TotalMicroseconds / rounds:F0} µs and {(GC.GetAllocatedBytesForCurrentThread() - allocated) / rounds} bytes a search");
            }
        }
    }

    // The search as it was: every spawn area, and all values of the bot again for each of them.
    private static int BestSafeLevelBefore(Player bot, GameMapDefinition map, int minimumLevel)
    {
        var best = 0;
        foreach (var area in map.MonsterSpawns)
        {
            if (area is not { Quantity: > 0, SpawnTrigger: SpawnTrigger.Automatic, MonsterDefinition.ObjectKind: NpcObjectKind.Monster })
            {
                continue;
            }

            var level = (int)(area.MonsterDefinition!.Attributes.FirstOrDefault(a => a.AttributeDefinition == Stats.Level)?.Value ?? 0f);
            if (level >= minimumLevel && level > best && CombatHandler.IsSafeTarget(bot, area.MonsterDefinition!))
            {
                best = level;
            }
        }

        return best;
    }

    private static async Task<GameConfiguration> CreateConfigurationAsync(string realm)
    {
        var provider = new InMemoryPersistenceContextProvider();
        if (realm == "Classic")
        {
            await new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }
        else
        {
            await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }

        var context = provider.CreateNewConfigurationContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        if (realm == "Season 9")
        {
            await new SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            await new SeasonNineMapsAndGatesUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        return configuration;
    }

    private static async Task<OfflinePlayer> CreateBotAsync(int level, int damage, int defense, int health)
    {
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(GameContextTestHelper.CreateGameContext()).ConfigureAwait(false);
        bot.Attributes![Stats.Level] = level;
        foreach (var (attribute, value) in new[] { (Stats.MinimumPhysBaseDmg, damage), (Stats.MaximumPhysBaseDmg, damage), (Stats.DefensePvm, defense), (Stats.MaximumHealth, health) })
        {
            bot.Attributes.AddElement(new HNMO.AttributeSystem.SimpleElement(value, HNMO.AttributeSystem.AggregateType.AddRaw), attribute);
        }

        return bot;
    }

    private sealed class CountingMonster : MonsterDefinition
    {
        private readonly List<MonsterAttribute> _attributes;
        private readonly Action _read;

        public CountingMonster(int level, Action read)
        {
            this.ObjectKind = NpcObjectKind.Monster;
            this._read = read;
            this._attributes = [new MonsterAttribute { AttributeDefinition = Stats.Level, Value = level }, new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 10 }];
        }

        public override ICollection<MonsterAttribute> Attributes
        {
            get
            {
                this._read?.Invoke();
                return this._attributes;
            }
        }
    }
}
