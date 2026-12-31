// <copyright file="GameplayMixesPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Runs the item upgrades, mixes, jewels and boss drops of the real game data on a real PostgreSQL database.
/// Needs <c>HNMO_TEST_POSTGRES</c> (see <see cref="PlayerPostgreSqlTestBase"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class GameplayMixesPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private const int StartZen = 2_000_000_000;

    private static readonly (short Number, byte Level)[] Upgrades = [(3, 9), (4, 10), (22, 11), (23, 12), (49, 13), (50, 14)];

    private Player _player = null!;

    /// <summary>Loads a player with an empty inventory.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task LoadPlayerAsync()
    {
        this._player = await this.LoadAsync("test1").ConfigureAwait(false);
    }

    /// <summary>The upgrades to +10 and more take every weapon, armor and wing, but nothing else: the level of e.g. a box tells which box it is.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpgradesTakeWeaponsArmorsAndWingsOnlyAsync()
    {
        var wrong = new List<string>();
        foreach (var (number, level) in this.GetUpgrades())
        {
            var handler = this.GetHandler(number);
            foreach (var definition in this.Configuration.Items)
            {
                await this.PutAsync([this.Create(definition.Group, definition.Number, level), .. this.UpgradeJewels(level)]).ConfigureAwait(false);
                var isTaken = handler.TryGetRequiredItems(this._player, out _, out _) is null;
                var isEquipment = definition.Group <= 11 || definition.IsWing();
                if (isTaken != isEquipment)
                {
                    wrong.Add($"{definition.Group}-{definition.Number} {definition.Name} at +{level}, taken: {isTaken}");
                }
            }
        }

        Assert.That(this.GetUpgrades(), Is.Not.Empty);
        Assert.That(wrong, Is.Empty);
    }

    /// <summary>The rates of the upgrades depend on the kind of the item, not only on its level.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpgradeRatesDependOnTheItemAsync()
    {
        foreach (var (number, level) in this.GetUpgrades())
        {
            var handler = this.GetHandler(number);
            var rate = 60 - ((level - 9) / 2 * 5);
            Assert.That(await RateAsync(this.Create(0, 16, level)).ConfigureAwait(false), Is.EqualTo(rate), $"plain +{level}");
            Assert.That(await RateAsync(this.Create(0, 16, level, (ItemOptionTypes.Luck, 0))).ConfigureAwait(false), Is.EqualTo(rate + 25), $"luck +{level}");
            Assert.That(await RateAsync(this.Create(0, 16, level, (ItemOptionTypes.Excellent, 0))).ConfigureAwait(false), Is.EqualTo(rate - 10), $"excellent +{level}");
            if (!this.Configuration.Items.Any(d => d.MaximumSockets > 0))
            {
                continue;
            }

            var socketItem = this.Create(7, 45, level);
            socketItem.SocketCount = 3;
            Assert.That(await RateAsync(socketItem).ConfigureAwait(false), Is.EqualTo(rate - 20), $"socket +{level}");

            async Task<int> RateAsync(Item item)
            {
                await this.PutAsync([item, .. this.UpgradeJewels(level)]).ConfigureAwait(false);
                var (error, _, successRate, price) = handler.GetRequiredItemsAndPrice(this._player);
                Assert.That(error, Is.Null);
                Assert.That(price, Is.EqualTo(2_000_000 * (level - 8)));
                return successRate;
            }
        }
    }

    /// <summary>A failed upgrade destroys the item, unless the Talisman of Chaos Assembly protects it. A success adds one level.</summary>
    /// <param name="isProtected">If set to <c>true</c>, the talisman is used.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedUpgradeDestroysTheItemUnlessProtectedAsync([Values] bool isProtected)
    {
        foreach (var (number, level) in this.GetUpgrades())
        {
            var results = new HashSet<CraftingResult>();
            for (var i = 0; i < 200 && results.Count < 2; i++)
            {
                var item = this.Create(0, 16, level);
                List<Item> items = [item, .. this.UpgradeJewels(level)];
                if (isProtected)
                {
                    items.Add(this.Create(14, 96));
                }

                await this.PutAsync(items).ConfigureAwait(false);
                var (result, _) = await this.GetHandler(number).DoMixAsync(this._player, 0).ConfigureAwait(false);
                results.Add(result);
                var left = this._player.TemporaryStorage!.Items.ToList();
                Assert.That(left, result == CraftingResult.Success || isProtected ? Is.EqualTo(new[] { item }) : Is.Empty);
                Assert.That(item.Level, Is.EqualTo(result == CraftingResult.Success ? level + 1 : level));
                Assert.That(this._player.Money, Is.EqualTo(StartZen - (2_000_000 * (level - 8))));
            }

            Assert.That(results, Is.EquivalentTo(new[] { CraftingResult.Success, CraftingResult.Failed }));
        }
    }

    /// <summary>A horn of Fenrir gets one color only.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FenrirGetsOneColorOnlyAsync()
    {
        this.SkipWithoutSeasonSix();
        var handler = this.GetHandler(28);
        for (var i = 0; ; i++)
        {
            Assert.That(i, Is.LessThan(200));
            await this.PutAsync([this.Create(13, 37), .. this.FenrirMaterial()]).ConfigureAwait(false);
            Assert.That(handler.TryGetRequiredItems(this._player, out _, out var rate), Is.Null);
            Assert.That(rate, Is.EqualTo(79));
            if (await handler.DoMixAsync(this._player, 0).ConfigureAwait(false) is (CraftingResult.Success, { } fenrir))
            {
                Assert.That(fenrir.ItemOptions.Select(link => link.ItemOption!.OptionType), Is.EqualTo(new[] { ItemOptionTypes.BlueFenrir }));
                break;
            }
        }

        foreach (var color in new[] { ItemOptionTypes.BlackFenrir, ItemOptionTypes.BlueFenrir, ItemOptionTypes.GoldFenrir })
        {
            await this.PutAsync([this.Create(13, 37, 0, (color, 0)), .. this.FenrirMaterial()]).ConfigureAwait(false);
            Assert.That(handler.TryGetRequiredItems(this._player, out _, out _), Is.EqualTo(CraftingResult.IncorrectMixItems), color.Name.ToString());
            Assert.That((await handler.DoMixAsync(this._player, 0).ConfigureAwait(false)).Result, Is.EqualTo(CraftingResult.IncorrectMixItems));
            Assert.That(this._player.TemporaryStorage!.Items.Count(), Is.EqualTo(8), "Nothing is used up");
            Assert.That(this._player.Money, Is.EqualTo(StartZen));
        }
    }

    /// <summary>The option of level 380 has a rate by the level of the item, and is given once.</summary>
    /// <param name="level">The level of the item.</param>
    /// <param name="rate">The expected rate.</param>
    /// <returns>The task.</returns>
    [TestCase(4, 50)]
    [TestCase(9, 60)]
    [TestCase(15, 70)]
    public async Task GuardianOptionRateDependsOnTheLevelAsync(byte level, int rate)
    {
        this.SkipWithoutSeasonSix();
        var number = this.Configuration.Items.First(d => d.Group == 7 && d.PossibleItemOptions.Any(p => p.PossibleOptions.Any(o => o.OptionType == ItemOptionTypes.GuardianOption))).Number;
        await this.PutAsync([this.Create(7, number, level, (ItemOptionTypes.Option, 1)), this.Create(14, 42), this.Create(14, 31)]).ConfigureAwait(false);
        Assert.That(this.GetHandler(36).TryGetRequiredItems(this._player, out _, out var successRate), Is.Null);
        Assert.That(successRate, Is.EqualTo(rate));

        await this.PutAsync([this.Create(7, number, level, (ItemOptionTypes.Option, 1), (ItemOptionTypes.GuardianOption, 0)), this.Create(14, 42), this.Create(14, 31)]).ConfigureAwait(false);
        Assert.That(this.GetHandler(36).TryGetRequiredItems(this._player, out _, out _), Is.Not.Null);
    }

    /// <summary>The Jewel of Bless always works up to +6, the Jewel of Soul lowers or resets the level when it fails, up to +9.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JewelsOfBlessAndSoulChangeTheLevelAsync()
    {
        var bless = new BlessJewelConsumeHandlerPlugIn();
        bless.Configuration = (BlessJewelConsumeHandlerPlugInConfiguration)bless.CreateDefaultConfig();
        var soul = new SoulJewelConsumeHandlerPlugIn();
        soul.Configuration = (UpgradeItemLevelConfiguration)soul.CreateDefaultConfig();
        for (byte level = 0; level < 12; level++)
        {
            Assert.That(await LevelsAsync(bless, 13, level).ConfigureAwait(false), Is.EquivalentTo(new[] { level < 6 ? level + 1 : level }), $"bless +{level}");
            int[] expected = level switch
            {
                0 => [0, 1],
                < 7 => [level - 1, level + 1],
                < 9 => [0, level + 1],
                _ => [level],
            };
            Assert.That(await LevelsAsync(soul, 14, level).ConfigureAwait(false), Is.EquivalentTo(expected), $"soul +{level}");
        }

        async Task<HashSet<int>> LevelsAsync(BaseConsumeHandlerPlugIn handler, short jewelNumber, byte level)
        {
            var levels = new HashSet<int>();
            for (var i = 0; i < 60; i++)
            {
                var inventory = this._player.Inventory!;
                foreach (var old in inventory.Items.ToList())
                {
                    await inventory.RemoveItemAsync(old).ConfigureAwait(false);
                }

                var item = this.Create(0, 16, level);
                var jewel = this.Create(14, jewelNumber);
                Assert.That(await inventory.AddItemAsync(item).ConfigureAwait(false) && await inventory.AddItemAsync(jewel).ConfigureAwait(false), Is.True);
                await handler.ConsumeItemAsync(this._player, jewel, item, FruitUsage.Undefined).ConfigureAwait(false);
                levels.Add(item.Level);
            }

            return levels;
        }
    }

    /// <summary>A Dark Raven is worn in a hand, but it gains its levels itself: jewels neither raise nor reset them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JewelsDoNotChangeTheLevelOfPetsAsync()
    {
        this.SkipWithoutSeasonSix();
        var bless = new BlessJewelConsumeHandlerPlugIn();
        bless.Configuration = (BlessJewelConsumeHandlerPlugInConfiguration)bless.CreateDefaultConfig();
        var soul = new SoulJewelConsumeHandlerPlugIn();
        soul.Configuration = (UpgradeItemLevelConfiguration)soul.CreateDefaultConfig();
        foreach (var (handler, jewelNumber) in new (BaseConsumeHandlerPlugIn, short)[] { (bless, 13), (soul, 14) })
        {
            foreach (short petNumber in new[] { 4, 5 })
            {
                var pet = this.Create(13, petNumber, 5);
                var jewel = this.Create(14, jewelNumber);
                Assert.That(await this._player.Inventory!.AddItemAsync(pet).ConfigureAwait(false) && await this._player.Inventory.AddItemAsync(jewel).ConfigureAwait(false), Is.True);
                Assert.That(await handler.ConsumeItemAsync(this._player, jewel, pet, FruitUsage.Undefined).ConfigureAwait(false), Is.False, pet.ToString());
                Assert.That(pet.Level, Is.EqualTo(5));
                Assert.That(this._player.Inventory.Items, Does.Contain(jewel));
            }
        }
    }

    /// <summary>What the bosses drop stays within the limits of the items: options, sockets, level and durability.</summary>
    /// <param name="monsterNumber">The number of the boss.</param>
    /// <returns>The task.</returns>
    [TestCase(275)]
    [TestCase(295)]
    [TestCase(459)]
    [TestCase(561)]
    public async Task BossDropsStayWithinTheLimitsAsync(short monsterNumber)
    {
        var boss = this.Configuration.Monsters.FirstOrDefault(m => m.Number == monsterNumber);
        var map = this.Configuration.Maps.FirstOrDefault(m => m.MonsterSpawns.Any(s => s.MonsterDefinition?.Number == monsterNumber));
        if (boss is null || map is null)
        {
            Assert.Ignore("The boss isn't part of this season.");
        }

        var generator = new DefaultDropGenerator(this.Configuration, Rand.GetRandomizer());
        var count = 0;
        for (var i = 0; i < 1000; i++)
        {
            var (items, _) = await generator.GenerateKillDropsAsync(boss!, 1000, this._player.GameContext, map!).ConfigureAwait(false);
            foreach (var item in items)
            {
                count++;
                var definition = item.Definition!;
                var maximumExcellent = definition.PossibleItemOptions
                    .Where(o => o.PossibleOptions.Any(p => p.OptionType == ItemOptionTypes.Excellent))
                    .Select(o => o.MaximumOptionsPerItem).DefaultIfEmpty(0).Max();
                Assert.That(item.ItemOptions.Count(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent), Is.LessThanOrEqualTo(maximumExcellent), item.ToString());
                Assert.That(item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.HarmonyOption), Is.False, item.ToString());
                Assert.That(item.ItemOptions.Select(o => o.ItemOption), Is.Unique, item.ToString());
                Assert.That(item.SocketCount, Is.LessThanOrEqualTo(definition.MaximumSockets), item.ToString());
                Assert.That(item.Level, Is.LessThanOrEqualTo(definition.MaximumItemLevel), item.ToString());
                Assert.That(item.Durability, Is.GreaterThan(0), item.ToString());
                Assert.That(definition.IsActive, Is.True, item.ToString());
            }
        }

        Assert.That(count, Is.GreaterThan(0));
    }

    /// <inheritdoc />
    protected override async Task CreateInitialDataAsync()
    {
        if (HnmoSeasonInstance.IsClassic)
        {
            await new Persistence.Initialization.Version097d.DataInitialization(this.ContextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
            return;
        }

        await new DataInitialization(this.ContextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
    }

    private IEnumerable<(short Number, byte Level)> GetUpgrades() =>
        Upgrades.Where(u => this.Configuration.Monsters.Any(m => m.ItemCraftings.Any(c => c.Number == u.Number)));

    private void SkipWithoutSeasonSix()
    {
        if (HnmoSeasonInstance.IsClassic)
        {
            Assert.Ignore("Classic has no such mix.");
        }
    }

    private BaseItemCraftingHandler GetHandler(short craftingNumber)
    {
        var crafting = this.Configuration.Monsters.SelectMany(m => m.ItemCraftings).First(c => c.Number == craftingNumber);
        return (BaseItemCraftingHandler)typeof(ItemCraftAction)
            .GetMethod("GetCraftingHandler", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(new ItemCraftAction(), [crafting])!;
    }

    private IEnumerable<Item> UpgradeJewels(byte level) =>
        Enumerable.Range(0, level - 8).SelectMany(_ => new[] { this.Create(14, 13), this.Create(14, 14) }).Append(this.Create(12, 15));

    private IEnumerable<Item> FenrirMaterial() =>
        Enumerable.Range(0, 5).Select(_ => this.Create(14, 16))
            .Append(this.Create(12, 15))
            .Append(this.Create(8, 21, 11, (ItemOptionTypes.Option, 4), (ItemOptionTypes.Excellent, 0)));

    private Item Create(int group, int number, byte level = 0, params (ItemOptionType Type, int Level)[] options)
    {
        var item = this._player.PersistenceContext.CreateNew<Item>();
        item.Definition = this.Configuration.Items.First(d => d.Group == group && d.Number == number);
        item.Level = level;
        item.Durability = Math.Max((byte)1, item.GetMaximumDurabilityOfOnePiece());
        foreach (var (type, optionLevel) in options)
        {
            var link = this._player.PersistenceContext.CreateNew<ItemOptionLink>();
            link.ItemOption = item.Definition.PossibleItemOptions.SelectMany(o => o.PossibleOptions).First(o => o.OptionType == type);
            link.Level = optionLevel;
            item.ItemOptions.Add(link);
        }

        return item;
    }

    private async Task PutAsync(IEnumerable<Item> items)
    {
        var storage = this._player.TemporaryStorage!;
        foreach (var old in storage.Items.ToList())
        {
            await storage.RemoveItemAsync(old).ConfigureAwait(false);
        }

        this._player.Money = StartZen;
        foreach (var item in items)
        {
            Assert.That(await storage.AddItemAsync(item).ConfigureAwait(false), Is.True, item.ToString());
        }
    }
}
