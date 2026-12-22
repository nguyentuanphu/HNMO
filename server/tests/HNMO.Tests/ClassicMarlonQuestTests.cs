// <copyright file="ClassicMarlonQuestTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.WanderingMerchants;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Version097d;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Plays the content of 0.97p with the data of a new Classic database: the quests of Marlon with their dropped items, the skill
/// combo of the Blade Knight, the Great Reign Crossbow and the scrolls of Decay, Ice Storm and Nova.
/// Also the content of an unknown version: the golden monsters with their boxes, the rings and the pendants.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicMarlonQuestTests
{
    private const byte SoulMaster = 2;

    private const byte BladeKnight = 6;

    private const byte FairyElf = 8;

    private const byte MuseElf = 10;

    private InMemoryPersistenceContextProvider _provider = null!;

    private GameContext _gameContext = null!;

    private GameConfiguration _configuration = null!;

    private DefaultDropGenerator _dropGenerator = null!;

    /// <summary>Creates the Classic data once for all tests.</summary>
    [OneTimeSetUp]
    public async Task SetUpAsync()
    {
        this._provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(this._provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = this._provider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        this._configuration.RecoveryInterval = int.MaxValue;
        this._dropGenerator = new DefaultDropGenerator(this._configuration, Rand.GetRandomizer());
        var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), this._dropGenerator, null);
        this._gameContext = new GameContext(this._configuration, this._provider, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), this._dropGenerator, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = this._gameContext.PlugInManager;
        mapInitializer.PathFinderPool = this._gameContext.PathFinderPool;
    }

    /// <summary>Disposes the game context.</summary>
    [OneTimeTearDown]
    public void OneTimeTearDown() => this._gameContext.Dispose();

    /// <summary>Activates the rules of Classic.</summary>
    [SetUp]
    public void SetUp() => ClassicRules.ActiveOverride = true;

    /// <summary>Resets the realm override.</summary>
    [TearDown]
    public void TearDown() => ClassicRules.ActiveOverride = null;

    /// <summary>Marlon is one of the wandering NPCs of the running server, on the maps of Classic.</summary>
    [Test]
    public void MarlonWandersOnTheServer()
    {
        var marlon = new WanderingMerchantsState(this._gameContext).Merchants.SingleOrDefault(state => state.MerchantDefinition.Number == 229);

        Assert.That(marlon, Is.Not.Null);
        Assert.That(marlon!.PossibleSpawns.Count(spawn => spawn.GameMap!.IsActive), Is.EqualTo(4));
    }

    /// <summary>
    /// A Blade Knight does both quests of Marlon and can use the skill combo afterwards.
    /// </summary>
    [Test]
    public async Task BladeKnightDoesTheQuestsAndGetsTheComboAsync()
    {
        var player = await this.EnterAsync(BladeKnight, 250).ConfigureAwait(false);
        var points = player.SelectedCharacter!.LevelUpPoints;
        Assert.That(player.ComboState, Is.Null);

        await this.DoQuestAsync(player, 2).ConfigureAwait(false);
        await this.DoQuestAsync(player, 3).ConfigureAwait(false);

        // The quest gives a point per level from level 220 on.
        Assert.That(player.SelectedCharacter.LevelUpPoints - points, Is.EqualTo(30));
        Assert.That(player.Money, Is.EqualTo(5_000_000));

        // The combo is there after entering the game again, as in the other realms.
        var character = player.SelectedCharacter;
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        player = await this.EnterAsync(character).ConfigureAwait(false);
        Assert.That(player.ComboState, Is.Not.Null);
        Assert.That(await RegisterAsync(23).ConfigureAwait(false), Is.False, "Slash");
        Assert.That(await RegisterAsync(41).ConfigureAwait(false), Is.False, "Twisting Slash");
        Assert.That(await RegisterAsync(42).ConfigureAwait(false), Is.True, "Rageful Blow");

        ValueTask<bool> RegisterAsync(short number) => player.ComboState!.RegisterSkillAsync(this._configuration.Skills.Single(skill => skill.Number == number));
    }

    /// <summary>
    /// The Soul Master and the Muse Elf can do the first quest of Marlon; the Muse Elf doesn't get the Infinity Arrow of Season 1.
    /// </summary>
    /// <param name="characterClass">The number of the character class.</param>
    [TestCase(SoulMaster)]
    [TestCase(MuseElf)]
    public async Task OtherClassesDoTheFirstQuestAsync(byte characterClass)
    {
        var player = await this.EnterAsync(characterClass, 220).ConfigureAwait(false);

        await this.DoQuestAsync(player, 2).ConfigureAwait(false);

        Assert.That(player.SelectedCharacter!.LearnedSkills, Is.Empty);
        await new QuestStartAction().StartQuestAsync(player, 0, 3).ConfigureAwait(false);
        Assert.That(player.SelectedCharacter.QuestStates.Single().ActiveQuest, Is.Null, "The Dark Stone is only for the Blade Knight.");
    }

    /// <summary>A Soul Master learns the skill of the scroll when he has the energy for it, and other classes can't.</summary>
    /// <param name="scrollNumber">The number of the scroll.</param>
    /// <param name="skillNumber">The number of the skill.</param>
    [TestCase((short)16, (short)38)]
    [TestCase((short)17, (short)39)]
    [TestCase((short)18, (short)40)]
    public async Task SoulMasterLearnsFromTheScrollAsync(short scrollNumber, short skillNumber)
    {
        Assert.That(await LearnAsync(SoulMaster, 1100).ConfigureAwait(false), Is.True);
        Assert.That(await LearnAsync(SoulMaster, 500).ConfigureAwait(false), Is.False);
        Assert.That(await LearnAsync(BladeKnight, 1100).ConfigureAwait(false), Is.False);

        async Task<bool> LearnAsync(byte characterClass, int energy)
        {
            var player = await this.EnterAsync(characterClass, 250).ConfigureAwait(false);
            player.Attributes![Stats.BaseEnergy] = energy;
            var scroll = player.PersistenceContext.CreateNew<Item>();
            scroll.Definition = this._configuration.Items.Single(item => item.Group == 15 && item.Number == scrollNumber);
            scroll.Durability = 1;
            await player.Inventory!.AddItemAsync(12, scroll).ConfigureAwait(false);
            await new LearnablesConsumeHandlerPlugIn().ConsumeItemAsync(player, scroll, null, FruitUsage.Undefined).ConfigureAwait(false);
            return player.SkillList!.ContainsSkill((ushort)skillNumber);
        }
    }

    /// <summary>
    /// A Muse Elf can wear the Great Reign Crossbow with the stat points which she has on Classic, and shoots with Triple Shot.
    /// Without the required agility, or as a Fairy Elf, she can't wear it.
    /// </summary>
    /// <param name="itemLevel">The level of the crossbow.</param>
    /// <param name="characterLevel">The first character level with enough points, when all are spent for the requirements.</param>
    [TestCase((byte)0, 208)]
    [TestCase((byte)15, 301)]
    public async Task MuseElfWearsTheCrossbowAsync(byte itemLevel, int characterLevel)
    {
        Assert.That(await WearAsync(MuseElf, 0).ConfigureAwait(false), Is.True);
        Assert.That(await WearAsync(MuseElf, 1).ConfigureAwait(false), Is.False);
        Assert.That(await WearAsync(FairyElf, 0).ConfigureAwait(false), Is.False);

        async Task<bool> WearAsync(byte characterClass, int missingAgility)
        {
            var player = await this.EnterAsync(characterClass, characterLevel).ConfigureAwait(false);
            var crossbow = player.PersistenceContext.CreateNew<Item>();
            crossbow.Definition = this._configuration.Items.Single(item => item is { Group: 4, Number: 19 });
            crossbow.Level = itemLevel;
            crossbow.HasSkill = true;
            crossbow.Durability = 80;
            var requirements = crossbow.GetRequirements(this._configuration).ToDictionary(requirement => requirement.Attr, requirement => requirement.Value);
            TestContext.Out.WriteLine($"+{itemLevel}: {string.Join(", ", requirements.Select(requirement => $"{requirement.Key.Designation} {requirement.Value}"))}");
            var points = requirements[Stats.TotalStrength] - (int)player.Attributes![Stats.BaseStrength] + requirements[Stats.TotalAgility] - (int)player.Attributes[Stats.BaseAgility];
            Assert.That(characterLevel, Is.LessThanOrEqualTo(ClassicRules.MaximumLevel));
            Assert.That(points, Is.InRange(((characterLevel - 2) * 5) + 1, (characterLevel - 1) * 5), "5 points per level");
            player.Attributes[Stats.BaseStrength] = requirements[Stats.TotalStrength];
            player.Attributes[Stats.BaseAgility] = requirements[Stats.TotalAgility] - missingAgility;

            await player.Inventory!.AddItemAsync(12, crossbow).ConfigureAwait(false);
            await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.Inventory).ConfigureAwait(false);

            var isWorn = ReferenceEquals(player.Inventory.GetItem(0), crossbow);
            Assert.That(player.SkillList!.ContainsSkill(24), Is.EqualTo(isWorn));
            return isWorn;
        }
    }

    /// <summary>
    /// The golden invasion brings all golden monsters to the maps of Classic. The killed ones drop the boxes, and the boxes give
    /// only content of Classic.
    /// </summary>
    [Test]
    public async Task GoldenInvasionBringsTheBoxesAsync()
    {
        var configuration = InvasionConfigurationDefaults.Golden;
        configuration.PreStartMessageDelay = TimeSpan.Zero;
        configuration.TaskDuration = TimeSpan.Zero;
        var invasion = new GoldenInvasionPlugIn { Configuration = configuration };
        invasion.ForceStart();
        await invasion.ExecuteTaskAsync(this._gameContext).ConfigureAwait(false); // prepared
        await invasion.ExecuteTaskAsync(this._gameContext).ConfigureAwait(false); // started

        var counts = new Dictionary<(int Map, int Monster), int>();
        foreach (var mapId in new ushort[] { 0, 2, 3, 7, 8 })
        {
            var map = await this._gameContext.GetMapAsync(mapId).ConfigureAwait(false);
            foreach (var group in map!.GetAttackablesInRange(new Pathfinding.Point(128, 128), 300).OfType<Monster>().Where(monster => monster.Definition.Number is >= 78 and <= 83).GroupBy(monster => monster.Definition.Number))
            {
                counts[(mapId, group.Key)] = group.Count();
            }
        }

        await invasion.ExecuteTaskAsync(this._gameContext).ConfigureAwait(false); // finished
        Assert.That(counts.Where(count => count.Key.Monster != 79).Select(count => (count.Key.Map, count.Key.Monster, count.Value)), Is.EquivalentTo(new[] { (3, 78, 20), (7, 80, 10), (7, 81, 20), (8, 82, 10), (8, 83, 20) }));

        var player = await this.EnterAsync(BladeKnight, 250).ConfigureAwait(false);
        player.SetCurrentMapSilently(await this._gameContext.GetMapAsync(8).ConfigureAwait(false));
        foreach (var (number, boxLevel) in new[] { (78, 8), (80, 11), (82, 12) })
        {
            var (items, _) = await this._dropGenerator.GenerateItemDropsAsync(this._configuration.Monsters.Single(monster => monster.Number == number), 0, player).ConfigureAwait(false);
            var box = items.Single(item => item.Definition is { Group: 14, Number: 11 });
            Assert.That(box.Level, Is.EqualTo(boxLevel));

            var given = Enumerable.Range(0, 2000)
                .Select(_ => this._dropGenerator.GenerateItemDrop(box.Definition!.DropItems.Where(group => group.SourceItemLevel == boxLevel)).Item?.Definition)
                .OfType<ItemDefinition>().Distinct().ToList();
            Assert.That(given, Is.Not.Empty);
            Assert.That(given.Where(item => !item.IsActive || !ClassicRules.BelongsToClassic(item)), Is.Empty);
        }
    }

    /// <summary>All classes of Classic can wear the rings and pendants, and get their effect.</summary>
    /// <param name="characterClass">The number of the character class.</param>
    [TestCase((byte)0)]
    [TestCase(SoulMaster)]
    [TestCase((byte)4)]
    [TestCase(BladeKnight)]
    [TestCase(FairyElf)]
    [TestCase(MuseElf)]
    [TestCase((byte)12)]
    public async Task RingsAndPendantsCanBeWornAsync(byte characterClass)
    {
        foreach (var (number, effect) in new[]
                 {
                     (20, Stats.AttackSpeedAny), (21, Stats.FireResistance), (22, Stats.EarthResistance), (23, Stats.WindResistance), (24, null),
                     (25, Stats.IceResistance), (26, Stats.WindResistance), (27, Stats.WaterResistance), (28, null),
                 })
        {
            var player = await this.EnterAsync(characterClass, 50).ConfigureAwait(false);
            var before = effect is null ? 0 : player.Attributes![effect];
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = this._configuration.Items.Single(definition => definition.Group == 13 && definition.Number == number);
            item.Durability = item.Definition.Durability;
            var slot = (byte)(number < 25 ? 10 : 9);
            await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);
            await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, slot, Storages.Inventory).ConfigureAwait(false);

            Assert.That(player.Inventory.GetItem(slot), Is.SameAs(item), item.Definition.Name.ToString());
            Assert.That(effect is null || player.Attributes![effect] > before, Is.True, item.Definition.Name.ToString());
        }
    }

    private async Task DoQuestAsync(Player player, short number)
    {
        var marlon = this._configuration.Monsters.Single(monster => monster.Number == 229);
        player.OpenedNpc = new NonPlayerCharacter(this._configuration.Maps.SelectMany(map => map.MonsterSpawns).First(spawn => spawn.MonsterDefinition == marlon), marlon, player.CurrentMap!);
        await new QuestStartAction().StartQuestAsync(player, 0, number).ConfigureAwait(false);
        var state = player.SelectedCharacter!.QuestStates.Single();
        Assert.That(state.ActiveQuest?.Number, Is.EqualTo(number), "The quest started.");

        // The item drops from a monster of Icarus as long as the quest is active.
        var monster = this._configuration.Monsters.Single(m => m.Number == 77);
        var group = player.SelectedCharacter.GetQuestDropItemGroups().Single();
        Assert.That(monster.IsActive && DefaultDropGenerator.IsGroupRelevant(monster, group), Is.True);
        var drop = this._dropGenerator.GenerateItemDrop(group)!;
        var item = player.PersistenceContext.CreateNew<Item>();
        item.AssignValues(drop);
        await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);

        await new QuestCompletionAction().CompleteQuestAsync(player, 0, number).ConfigureAwait(false);
        Assert.That(state.LastFinishedQuest?.Number, Is.EqualTo(number), "The quest is completed.");
        Assert.That(player.Inventory.Items, Is.Empty);
    }

    private async Task<Player> EnterAsync(byte characterClassNumber, int level)
    {
        var character = PlayerTestHelper.CreateCharacter(this._gameContext);
        Mock.Get(character).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState>());
        character.CharacterClass = this._configuration.CharacterClasses.Single(characterClass => characterClass.Number == characterClassNumber);
        character.Attributes.Clear();
        foreach (var definition in character.CharacterClass.StatAttributes)
        {
            character.Attributes.Add(new HNMO.Persistence.BasicModel.StatAttribute(definition.Attribute!, definition.BaseValue));
        }

        character.Attributes.Single(attribute => attribute.Definition == Stats.Level).Value = level;
        character.Inventory!.Money = 10_000_000;
        return await this.EnterAsync(character).ConfigureAwait(false);
    }

    private async Task<Player> EnterAsync(Character character)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        return player;
    }
}
