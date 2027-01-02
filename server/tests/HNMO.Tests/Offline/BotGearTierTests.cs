// <copyright file="BotGearTierTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Offline;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests that the gear tier which the host saves really reaches the gear of new and existing bots, on the real item data
/// of Season 6.3 (which Season 9 and Arena build on) and Classic.
/// </summary>
[TestFixture(false)]
[TestFixture(true)]
[NonParallelizable]
public class BotGearTierTests(bool classic)
{
    private const int NewBots = 16;

    private InMemoryPersistenceContextProvider _provider = null!;

    private GameConfiguration _configuration = null!;

    /// <summary>Creates the game data.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task CreateDataAsync()
    {
        this._provider = new InMemoryPersistenceContextProvider();
        Persistence.Initialization.DataInitializationBase initialization = classic
            ? new Persistence.Initialization.Version097d.DataInitialization(this._provider, NullLoggerFactory.Instance)
            : new Persistence.Initialization.VersionSeasonSix.DataInitialization(this._provider, NullLoggerFactory.Instance);
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = this._provider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
    }

    /// <summary>Settings which were saved before the tier existed keep the behaviour of before.</summary>
    [Test]
    public void OldSettingsStayNatural()
    {
        var gameContext = this.CreateGameContext("""{"Enabled":true,"MaxWearItemLevel":12}""");
        var settings = BotFeaturePlugIn.GetConfiguration(gameContext)!;
        Assert.That(settings.GearTier, Is.EqualTo(BotGearTierPresetId.Natural));
        Assert.That(settings.CrowdPatternEnabled, Is.False);
        Assert.That(BotFairnessRules.GetEffectiveMaxWearItemLevel(gameContext), Is.EqualTo(12));
        Assert.That(BotFairnessRules.GetMaxWingTier(gameContext), Is.EqualTo(3));
        Assert.That(BotGearTierHandler.RollStarterLevel(settings, 6), Is.Null);
    }

    /// <summary>New bots get the item level of the saved tier, as far as they can wear it.</summary>
    /// <param name="tier">The tier.</param>
    /// <param name="hostLimit">The highest item level which the host allows.</param>
    /// <param name="lowest">The lowest expected level of the best piece.</param>
    /// <param name="highest">The highest expected level.</param>
    /// <returns>The task.</returns>
    [TestCase(BotGearTierPresetId.Natural, 15, 6, 6)]
    [TestCase(BotGearTierPresetId.Starter0To6, 15, 6, 6)]
    [TestCase(BotGearTierPresetId.Starter0To6, 4, 4, 4)]
    [TestCase(BotGearTierPresetId.Mid9To11, 15, 9, 11)]
    [TestCase(BotGearTierPresetId.Mid9To11, 10, 9, 10)]
    [TestCase(BotGearTierPresetId.Endgame13To15, 15, 11, 15)]
    public async Task NewBotsFollowTheTierAsync(BotGearTierPresetId tier, int hostLimit, int lowest, int highest)
    {
        var gameContext = this.CreateGameContext(JsonSerializer.Serialize(new BotConfiguration { GearTier = tier, MaxWearItemLevel = hostLimit }));
        var characters = await CreateBotsAsync(gameContext, NewBots, isFresh: false).ConfigureAwait(false);
        var worn = characters.SelectMany(GetWornGear).ToList();

        Assert.That(worn, Is.Not.Empty);
        Assert.That(worn.Max(item => (int)item.Level), Is.InRange(lowest, highest));
        Assert.That(worn.All(item => item.Level <= item.Definition!.MaximumItemLevel), Is.True);
        if (tier == BotGearTierPresetId.Natural)
        {
            Assert.That(worn.Select(item => (int)item.Level), Is.All.EqualTo(6), "the default is as before");
            return;
        }

        foreach (var character in characters)
        {
            foreach (var item in GetWornGear(character).Where(item => item.Level > 0))
            {
                Assert.That(
                    item.GetRequirements(this._configuration).All(r => (character.Attributes.FirstOrDefault(a => a.Definition == (BotProgression.TotalToBaseStat(r.Item1) ?? r.Item1))?.Value ?? 0) >= r.Item2),
                    Is.True,
                    $"{character.Name} can wear {item.Definition!.Name} +{item.Level}");
            }
        }
    }

    /// <summary>A new character of level 1 gets nothing it can't wear.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreshBotsOnlyGetWhatTheyCanWearAsync()
    {
        var gameContext = this.CreateGameContext(JsonSerializer.Serialize(new BotConfiguration { GearTier = BotGearTierPresetId.Endgame13To15 }));
        foreach (var character in await CreateBotsAsync(gameContext, 4, isFresh: true).ConfigureAwait(false))
        {
            var weapon = GetWornGear(character).Single();
            Assert.That(weapon.Level, Is.LessThan(13));
        }
    }

    /// <summary>
    /// Existing bots follow a tier which the host changes while they are online, one piece per check; going back to the
    /// default changes nothing anymore.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExistingBotsFollowAtTheirNextChecksAsync()
    {
        var gameContext = this.CreateGameContext(JsonSerializer.Serialize(new BotConfiguration()));
        var settings = BotFeaturePlugIn.GetConfiguration(gameContext)!;
        var bot = await CreateExistingBotAsync(gameContext).ConfigureAwait(false);
        int[] Levels() => [.. GetWornGear(bot.SelectedCharacter!).Select(item => (int)item.Level)];
        var pieces = Levels().Length;
        Assert.That(pieces, Is.GreaterThan(3));

        await CheckGearAsync(bot, pieces).ConfigureAwait(false);
        Assert.That(Levels(), Is.All.EqualTo(6), "nothing happens without a tier");

        settings.GearTier = BotGearTierPresetId.Mid9To11;
        await CheckGearAsync(bot, 1).ConfigureAwait(false);
        Assert.That(Levels().Count(level => level == 9), Is.EqualTo(1), "one piece per check");
        await CheckGearAsync(bot, pieces).ConfigureAwait(false);
        Assert.That(Levels(), Is.EqualTo(Enumerable.Repeat(9, pieces)));

        settings.GearTier = BotGearTierPresetId.Starter0To6;
        await CheckGearAsync(bot, pieces).ConfigureAwait(false);
        Assert.That(Levels(), Is.EqualTo(Enumerable.Repeat(6, pieces)));

        settings.GearTier = BotGearTierPresetId.Natural;
        await CheckGearAsync(bot, pieces).ConfigureAwait(false);
        Assert.That(Levels(), Is.EqualTo(Enumerable.Repeat(6, pieces)));
    }

    /// <summary>A piece isn't raised to a level at which the bot could not put it on again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WeakBotKeepsWearingItsGearAsync()
    {
        var gameContext = this.CreateGameContext(JsonSerializer.Serialize(new BotConfiguration { GearTier = BotGearTierPresetId.Endgame13To15 }));
        var bot = await CreateExistingBotAsync(gameContext).ConfigureAwait(false);
        foreach (var stat in new[] { Stats.BaseStrength, Stats.BaseAgility, Stats.BaseEnergy })
        {
            bot.Attributes![stat] = 30;
        }

        var before = GetWornGear(bot.SelectedCharacter!).ToDictionary(item => item, item => item.Level);
        await CheckGearAsync(bot, 20).ConfigureAwait(false);
        Assert.That(GetWornGear(bot.SelectedCharacter!), Is.EquivalentTo(before.Keys), "everything is still worn");
        Assert.That(GetWornGear(bot.SelectedCharacter!).All(item => item.Level == before[item] || BotGearPlanner.MeetsRequirementsOnBaseStats(bot, item)), Is.True);
    }

    /// <summary>Without excellent gear in the tier, a plain piece takes the place of a better excellent one.</summary>
    /// <param name="tier">The tier.</param>
    /// <param name="isReplaced">Whether the excellent piece is replaced.</param>
    /// <returns>The task.</returns>
    [TestCase(BotGearTierPresetId.Natural, false)]
    [TestCase(BotGearTierPresetId.Starter0To6, true)]
    public async Task PlainPieceReplacesAnExcellentOneAsync(BotGearTierPresetId tier, bool isReplaced)
    {
        var gameContext = this.CreateGameContext(JsonSerializer.Serialize(new BotConfiguration { GearTier = tier }));
        var bot = await CreateExistingBotAsync(gameContext).ConfigureAwait(false);
        var excellent = bot.Inventory!.GetItem(InventoryConstants.ArmorSlot)!;
        var link = bot.PersistenceContext.CreateNew<ItemOptionLink>();
        link.ItemOption = excellent.Definition!.PossibleItemOptions.SelectMany(o => o.PossibleOptions).First(o => o.OptionType == ItemOptionTypes.Excellent);
        excellent.ItemOptions.Add(link);
        var plain = bot.PersistenceContext.CreateNew<Item>();
        plain.Definition = excellent.Definition;
        plain.Durability = plain.Definition!.Durability;
        Assert.That(await bot.Inventory.AddItemAsync(plain).ConfigureAwait(false), Is.True);

        await CheckGearAsync(bot, 1).ConfigureAwait(false);
        Assert.That(bot.Inventory.GetItem(InventoryConstants.ArmorSlot), Is.SameAs(isReplaced ? plain : excellent));
    }

    /// <summary>The wings of the milestones stay within the tier, and higher ones from before are replaced once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WingsStayWithinTheTierAsync()
    {
        var gameContext = this.CreateGameContext(JsonSerializer.Serialize(new BotConfiguration()));
        var settings = BotFeaturePlugIn.GetConfiguration(gameContext)!;
        var bot = await CreateExistingBotAsync(gameContext).ConfigureAwait(false);
        bot.SelectedCharacter!.CharacterClass = this._configuration.CharacterClasses.First(c => c.Number == 6);
        bot.Attributes![Stats.Level] = 300;
        Assert.That(BotWingHandler.PlanNextGrant(bot)?.Tier, Is.EqualTo(2));
        await BotWingHandler.TryAdvanceWingsAsync(bot).ConfigureAwait(false);
        Assert.That(BotWingHandler.PlanNextGrant(bot), Is.Null);

        settings.GearTier = BotGearTierPresetId.Mid9To11;
        Assert.That(BotWingHandler.PlanNextGrant(bot), Is.Null);

        settings.GearTier = BotGearTierPresetId.Starter0To6;
        Assert.That(BotWingHandler.PlanNextGrant(bot)?.Tier, Is.EqualTo(1));
        await BotWingHandler.TryAdvanceWingsAsync(bot).ConfigureAwait(false);
        Assert.That(BotWingHandler.PlanNextGrant(bot), Is.Null);
        Assert.That(bot.Inventory!.GetItem(InventoryConstants.WingsSlot)!.Level, Is.LessThanOrEqualTo(6));
    }

    private static IEnumerable<Item> GetWornGear(Character character)
        => character.Inventory!.Items.Where(item => item.ItemSlot < InventoryConstants.EquippableSlotsCount && BotGearPlanner.IsPlannedGear(item.Definition!, includeShields: true));

    private static async Task CheckGearAsync(OfflinePlayer bot, int times)
    {
        for (var i = 0; i < times; i++)
        {
            await BotEquipmentHandler.TryEquipUpgradesAsync(bot).ConfigureAwait(false);
        }
    }

    private static async Task<IReadOnlyList<Character>> CreateBotsAsync(IGameContext gameContext, int count, bool isFresh)
    {
        var created = await new BotGenerator(gameContext, NullLogger.Instance).EnsureBotsAsync(count, 1, BotStartupProfile.For(isFresh)).ConfigureAwait(false);
        Assert.That(created, Is.EqualTo(count));
        using var context = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        var characters = new List<Character>();
        for (var i = 1; i <= count; i++)
        {
            characters.Add((await context.GetAccountByLoginNameAsync(BotGenerator.GetLoginName(i)).ConfigureAwait(false))!.Characters.Single());
        }

        return characters;
    }

    /// <summary>A knight with the gear of before the tier (+6) and plenty of points.</summary>
    private static async Task<OfflinePlayer> CreateExistingBotAsync(IGameContext gameContext)
    {
        var bot = new OfflinePlayer(gameContext);
        var knight = gameContext.Configuration.CharacterClasses.Single(c => c.Number == 4);
        var account = bot.PersistenceContext.CreateNew<Account>();
        account.LoginName = BotGenerator.GetLoginName(1);
        account.IsBot = true;
        var character = bot.PersistenceContext.CreateNew<Character>();
        character.Name = "Aa";
        bot.PersistenceContext.InitializeNewCharacter(character, knight);
        BotGenerator.GiveGear(bot.PersistenceContext, gameContext.Configuration, character, 100, wantGearOfLevel: false);
        foreach (var attribute in character.Attributes.Where(a => a.Definition == Stats.BaseStrength || a.Definition == Stats.BaseAgility))
        {
            attribute.Value = 1000;
        }

        character.Attributes.First(a => a.Definition == Stats.Level).Value = 100;
        account.Characters.Add(character);
        bot.Account = account;
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await bot.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        return bot;
    }

    private GameContext CreateGameContext(string settings)
    {
        var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugIns = new PlugInManager([new PlugInConfiguration { TypeId = typeof(BotFeaturePlugIn).GUID, IsActive = true, CustomConfiguration = settings }], NullLoggerFactory.Instance, null, null);
        var gameContext = new GameContext(this._configuration, this._provider, mapInitializer, NullLoggerFactory.Instance, plugIns, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }
}
