// <copyright file="KillDropsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.NPC;

using System.Runtime.InteropServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what a killed monster leaves on the ground.</summary>
[TestFixture]
internal class KillDropsTests
{
    private readonly List<Monster> _monsters = [];
    private readonly List<Player> _players = [];
    private PlayerWorld _world = null!;
    private Model.ItemDefinition _axe = null!;
    private Model.ItemDefinition _ring = null!;

    /// <summary>Makes a world with two kinds of items.</summary>
    [SetUp]
    public void SetUp()
    {
        this._world = new();
        foreach (var (attribute, value) in new[] { (Stats.MaximumHealth, 100f), (Stats.ExperienceRate, 1f) })
        {
            this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(value, ModelBuilder.Stored(attribute)) { Id = Guid.NewGuid() });
        }

        this._world.Class.AttributeCombinations.Add(new Model.AttributeRelationship(ModelBuilder.Stored(Stats.TotalLevel), 1, ModelBuilder.Stored(Stats.Level)) { Id = Guid.NewGuid() });
        this._world.Configuration.ItemDropDuration = TimeSpan.FromSeconds(60);
        this._world.Configuration.MoneyDropDuration = TimeSpan.FromSeconds(15);
        this._axe = ModelBuilder.Definition(0);
        this._ring = ModelBuilder.Definition(10);
        (this._axe.DropLevel, this._ring.DropLevel) = (10, 10);
        this._world.Configuration.Items.Add(this._axe);
        this._world.Configuration.Items.Add(this._ring);
    }

    /// <summary>Ends everything.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        this._monsters.ForEach(x => x.Dispose());
        this._monsters.Clear();
        foreach (var player in this._players)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        this._players.Clear();
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>The plug-ins hear once of each killed monster, whoever has killed it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TellsPlugInsAsync()
    {
        var recorder = new KillRecorder();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotKilledPlugIn>(recorder);
        ICombatant[] killers = [await this.EnterAsync().ConfigureAwait(false), TestCombatant.Monster()];
        foreach (var killer in killers)
        {
            var monster = await this.SpawnAsync().ConfigureAwait(false);
            await monster.TakeHitAsync(Hit(1), killer).ConfigureAwait(false);
            Assert.That(recorder.Kills, Is.Empty);
            await monster.TakeHitAsync(Hit(500), killer).ConfigureAwait(false);
            Assert.That(recorder.Kills, Is.EqualTo(new[] { ((IAttackable)monster, killer) }));
            Assert.That(recorder.Experience, killer is Player ? Is.GreaterThan(0) : Is.Zero, "It has the experience already.");
            recorder.Experience = 0;
            recorder.Kills.Clear();
        }
    }

    /// <summary>A second after the death, the item lies where the monster died, for the player who killed it.</summary>
    [Test]
    public async Task DropsAnItemAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var monster = await this.SpawnAsync(this.Group(this._axe)).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(500), player).ConfigureAwait(false);
        this._world.Clock.Advance(999);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this.Drops(), Is.Empty);
        this._world.Clock.Advance(1);
        Assert.That(this.Drops, Has.Count.EqualTo(1).After(2000, 5));
        var drop = (DroppedItem)this.Drops().Single();
        Assert.That((drop.Item.Definition, drop.Position), Is.EqualTo(((ItemDefinition)this._axe, new Point(101, 100))));
        Assert.That(drop.Owners, Is.EqualTo(new[] { player }));
        this._world.Clock.Advance(59_999);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this.Drops(), Has.Count.EqualTo(1));
        this._world.Clock.Advance(1);
        Assert.That(this.Drops, Is.Empty.After(2000, 5));
    }

    /// <summary>Money comes from the experience without the rate of the server, plus 7. It disappears after its own time.</summary>
    /// <param name="rate">The experience rate of the server.</param>
    [TestCase(1f)]
    [TestCase(100f)]
    public async Task DropsMoneyAsync(float rate)
    {
        this._world.ExperienceRates = new(rate, 1);
        var player = await this.EnterAsync().ConfigureAwait(false);
        await this.KillAsync(player, this.Group(SpecialItemType.Money)).ConfigureAwait(false);
        Assert.That(this.Drops, Has.Count.EqualTo(1).After(2000, 5));
        var experience = BaseExperience.Of(12, 1, false);
        Assert.That(((DroppedMoney)this.Drops().Single()).Amount, Is.EqualTo(Math.Round((int)(experience * rate) / (double)rate) + 7).And.GreaterThan(100));
        this._world.Clock.Advance(15_000);
        Assert.That(this.Drops, Is.Empty.After(2000, 5));
    }

    /// <summary>The multipliers and the money table count.</summary>
    [Test]
    public async Task RatesAsync()
    {
        this._world.Rates = new() { MapZen = 3, MapItems = 2 };
        this._world.ZenTable = new(50, 50);
        var player = await this.EnterAsync().ConfigureAwait(false);
        await this.KillAsync(player, this.Group(SpecialItemType.Money), this.Group(this._axe)).ConfigureAwait(false);
        Assert.That(this.Drops, Has.Count.EqualTo(2).After(2000, 5));
        Assert.That(this.Drops().OfType<DroppedMoney>().Single().Amount, Is.EqualTo(150));
        Assert.That(this.Drops().OfType<DroppedItem>().Count(), Is.EqualTo(1), "Guaranteed drops come at most once per kill even above rate 1.0.");

        var axeGroup = this.Group(this._axe);
        axeGroup.Chance = 0.99;
        var monster = await this.SpawnAsync(axeGroup).ConfigureAwait(false);
        monster.Definition.NumberOfMaximumItemDrops = 1;
        await monster.TakeHitAsync(Hit(500), player).ConfigureAwait(false);
        this._world.Clock.Advance(1000);
        Assert.That(() => this.Drops().OfType<DroppedItem>().Count(), Is.EqualTo(3).After(2000, 5), "Non-guaranteed drops repeat with MapItems = 2.");
    }

    /// <summary>The groups of the player, of the map and of active quests count too.</summary>
    /// <param name="place">Where the group belongs.</param>
    /// <param name="isDropped">Whether it counts.</param>
    [TestCase("character", true)]
    [TestCase("map", true)]
    [TestCase("quest", true)]
    [TestCase("finished quest", false)]
    public async Task OtherGroupsAsync(string place, bool isDropped)
    {
        var group = this.Group(this._ring);
        var character = this._world.Character();
        var quest = new Model.QuestDefinition { Id = Guid.NewGuid() };
        quest.RequiredItems.Add(new Model.QuestItemRequirement { Id = Guid.NewGuid(), Item = this._ring, DropItemGroup = group, MinimumNumber = 1 });
        quest.RequiredItems.Add(new Model.QuestItemRequirement { Id = Guid.NewGuid(), Item = this._axe });
        switch (place)
        {
            case "character":
                character.DropItemGroups.Add(group);
                break;
            case "map":
                this._world.FirstMap.Definition.DropItemGroups.Add(group);
                break;
            case "quest":
                character.QuestStates.Add(new Model.CharacterQuestState { Id = Guid.NewGuid(), ActiveQuest = quest });
                break;
            default:
                character.QuestStates.Add(new Model.CharacterQuestState { Id = Guid.NewGuid(), LastFinishedQuest = quest });
                break;
        }

        var player = await this.EnterAsync(character).ConfigureAwait(false);
        await this.KillAsync(player).ConfigureAwait(false);
        if (isDropped)
        {
            Assert.That(this.Drops, Has.Count.EqualTo(1).After(2000, 5));
            Assert.That(((DroppedItem)this.Drops().Single()).Item.Definition, Is.EqualTo(this._ring));
        }
        else
        {
            await Task.Delay(50).ConfigureAwait(false);
            Assert.That(this.Drops(), Is.Empty);
        }
    }

    /// <summary>Whoever made the most damage may take the drops, not who struck the last blow. The first one wins a tie.</summary>
    /// <param name="first">The damage of the first player.</param>
    /// <param name="isFirstOwner">Whether the first player gets it.</param>
    [TestCase(60, true)]
    [TestCase(50, true)]
    [TestCase(40, false)]
    public async Task OwnerAsync(int first, bool isFirstOwner)
    {
        var one = await this.EnterAsync().ConfigureAwait(false);
        var two = await this.EnterAsync(this._world.Character(102)).ConfigureAwait(false);
        var monster = await this.SpawnAsync(this.Group(this._axe)).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit((uint)first), one).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(500), two).ConfigureAwait(false);
        this._world.Clock.Advance(1000);
        Assert.That(this.Drops, Has.Count.EqualTo(1).After(2000, 5));
        Assert.That(((DroppedItem)this.Drops().Single()).Owners, Is.EqualTo(new[] { isFirstOwner ? one : two }));
    }

    /// <summary>Everybody in the party of the owner who is in the game may take the drops.</summary>
    [Test]
    public async Task PartyOwnsDropsAsync()
    {
        var one = await this.EnterAsync().ConfigureAwait(false);
        var two = await this.EnterAsync(this._world.Character(102)).ConfigureAwait(false);
        var three = await this.EnterAsync(this._world.Character(103)).ConfigureAwait(false);
        this._world.PartyManager.CreateParty(two, one)!.Add(three);
        await three.DisconnectAsync().ConfigureAwait(false);
        await this.KillAsync(one, this.Group(this._axe), this.Group(SpecialItemType.Money)).ConfigureAwait(false);
        Assert.That(this.Drops, Has.Count.EqualTo(2).After(2000, 5));
        Assert.That(this.Drops().Select(x => x.Owners), Is.EqualTo(new[] { new[] { two, one }, new[] { two, one } }));
    }

    /// <summary>Money lies where the monster died, and only the player who killed it may take it.</summary>
    [Test]
    public async Task OwnerOfMoneyAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        await this.KillAsync(player, this.Group(SpecialItemType.Money)).ConfigureAwait(false);
        Assert.That(this.Drops, Has.Count.EqualTo(1).After(2000, 5));
        var money = (DroppedMoney)this.Drops().Single();
        Assert.That(money.Owners, Is.EqualTo(new[] { player }));
        Assert.That(money.Shares, Is.EqualTo(new[] { new GainedExperience(player, player.SelectedCharacter!.Experience) }));
        Assert.That(player.SelectedCharacter.Experience, Is.GreaterThan(0));
        Assert.That(money.Position, Is.EqualTo(new Point(101, 100)));
    }

    /// <summary>After a change of the configuration, the new one counts.</summary>
    [Test]
    public async Task ChangedConfigurationAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var drops = new KillDrops(this._world, new RecordingRandomSource(1));
        this._axe.DropsFromMonsters = this._ring.DropsFromMonsters = true;
        this._world.Configuration.Items.Remove(this._ring);
        this._world.FirstMap.Definition.DropItemGroups.Add(this.Group(SpecialItemType.RandomItem));
        foreach (var expected in new[] { this._axe, this._ring })
        {
            var monster = await this.SpawnAsync(null, drops).ConfigureAwait(false);
            await monster.TakeHitAsync(Hit(500), player).ConfigureAwait(false);
            this._world.Clock.Advance(1000);
            Assert.That(this.Drops, Has.Count.EqualTo(1).After(2000, 5));
            Assert.That(((DroppedItem)this.Drops().Single()).Item.Definition, Is.EqualTo(expected));
            this._world.Clock.Advance(60_000);
            Assert.That(this.Drops, Is.Empty.After(2000, 5));
            this._world.Configuration.Items.Clear();
            this._world.Configuration.Items.Add(this._ring);
            this._world.RefreshDrops();
        }
    }

    /// <summary>Without a player there are no drops, and a summoned monster never leaves any.</summary>
    /// <param name="isSummoned">Whether the monster was summoned.</param>
    [Test]
    public async Task NoDropsAsync([Values] bool isSummoned)
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var monster = await this.SpawnAsync(isSummoned ? player : null, this.Group(this._axe)).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(500), isSummoned ? player : TestCombatant.Monster()).ConfigureAwait(false);
        this._world.Clock.Advance(1000);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this.Drops(), Is.Empty);
    }

    /// <summary>A plug-in can prevent an item. Others hear of what lies on the ground.</summary>
    /// <param name="isPrevented">Whether the item is prevented.</param>
    [Test]
    public async Task PlugInsAsync([Values] bool isPrevented)
    {
        var plugIn = new DropPlugIn { Prevents = isPrevented, Map = this._world.FirstMap };
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IMonsterItemDropPlugIn>(plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IMonsterItemDroppedPlugIn>(plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IMonsterMoneyDroppedPlugIn>(plugIn);
        var player = await this.EnterAsync().ConfigureAwait(false);
        await this.KillAsync(player, this.Group(this._axe), this.Group(SpecialItemType.Money)).ConfigureAwait(false);
        string[] expected = isPrevented ? ["money 1", "item?"] : ["money 1", "item?", "item 2"];
        Assert.That(() => plugIn.Log.ToArray(), Is.EqualTo(expected).After(2000, 5));
    }

    /// <summary>The rate of the server doesn't count for the money, halves are rounded to the even number, and nothing is divided by zero.</summary>
    /// <param name="gained">The gained experience.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="expected">The expected result.</param>
    /// <remarks>GL-EXP-017 is the first case.</remarks>
    [TestCase(45000, 100f, 450)]
    [TestCase(5, 2f, 2)]
    [TestCase(7, 2f, 4)]
    [TestCase(5, 0f, 5)]
    [TestCase(5, -1f, 5)]
    [TestCase(0, 2f, 0)]
    public void KillMoneyRule(int gained, float rate, int expected)
        => Assert.That(KillMoney.Instance.GetExperienceForMoney(gained, rate), Is.EqualTo(expected));

    private static HitResult Hit(uint damage) => new(new HitInfo(damage, 0, DamageAttributes.Undefined));

    private Model.DropItemGroup Group(ItemDefinition item)
    {
        var group = this.Group(SpecialItemType.None);
        group.PossibleItems.Add(item);
        return group;
    }

    private Model.DropItemGroup Group(SpecialItemType type) => new() { Id = Guid.NewGuid(), Chance = 1, ItemType = type };

    private async Task<Player> EnterAsync(Model.Character? character = null)
    {
        character ??= this._world.Character();
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 1) { Id = Guid.NewGuid() });
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        this._players.Add(player);
        return player;
    }

    private Task<Monster> SpawnAsync(params Model.DropItemGroup[] groups) => this.SpawnAsync(null, groups);

    private Task<Monster> SpawnAsync(ICombatant? summoner, params Model.DropItemGroup[] groups)
        => this.SpawnAsync(summoner, new(this._world, new RecordingRandomSource(1)), groups);

    private async Task<Monster> SpawnAsync(ICombatant? summoner, KillDrops drops, params Model.DropItemGroup[] groups)
    {
        var definition = MonsterAttributeTests.CreateDefinition((Stats.Level, 12), (Stats.MaximumHealth, 100));
        definition.RespawnDelay = TimeSpan.FromHours(1);
        definition.MoveDelay = TimeSpan.FromHours(1);
        definition.NumberOfMaximumItemDrops = 5;
        foreach (var group in groups)
        {
            definition.DropItemGroups.Add(group);
        }

        var monster = new Monster(
            new Model.MonsterSpawnArea { X1 = 101, X2 = 101, Y1 = 100, Y2 = 100 }, definition, this._world.FirstMap, RealmKind.SeasonSix, clock: this._world.Clock)
        {
            SummonedBy = summoner,
            Rewards = new(this._world, false, new RecordingRandomSource(1)),
            Drops = drops,
        };
        this._monsters.Add(monster);
        await monster.SpawnAsync().ConfigureAwait(false);
        return monster;
    }

    private async Task KillAsync(Player player, params Model.DropItemGroup[] groups)
    {
        var monster = await this.SpawnAsync(groups).ConfigureAwait(false);
        await monster.TakeHitAsync(Hit(500), player).ConfigureAwait(false);
        this._world.Clock.Advance(1000);
    }

    private List<MapDrop> Drops() => [.. Enumerable.Range(0, 512).Select(x => this._world.FirstMap.GetObject((ushort)x)).OfType<MapDrop>()];

    [Guid("4F0E3A52-7C1B-4E0B-8C64-1D5A9B7E2F10")]
    private sealed class DropPlugIn : IMonsterItemDropPlugIn, IMonsterItemDroppedPlugIn, IMonsterMoneyDroppedPlugIn
    {
        public List<string> Log { get; } = [];

        public bool Prevents { get; init; }

        public required GameMap Map { get; init; }

        public ValueTask MonsterItemDropAsync(MonsterItemDropArgs args)
        {
            this.Log.Add("item?");
            args.Cancel = this.Prevents;
            return default;
        }

        public ValueTask MonsterItemDroppedAsync(AttackableNpcBase monster, Player player, DroppedItem droppedItem)
        {
            this.Log.Add($"item {this.CountDrops()}");
            return default;
        }

        public ValueTask MonsterMoneyDroppedAsync(AttackableNpcBase monster, Player player, DroppedMoney droppedMoney)
        {
            this.Log.Add($"money {this.CountDrops()}");
            return default;
        }

        private int CountDrops() => Enumerable.Range(0, 512).Count(x => this.Map.GetObject((ushort)x) is MapDrop);
    }

    [Guid("0B0E2A52-5F9A-4E0B-9C07-8F52A2C1D979")]
    private sealed class KillRecorder : IAttackableGotKilledPlugIn
    {
        public List<(IAttackable Killed, ICombatant Killer)> Kills { get; } = [];

        public long Experience { get; set; }

        public ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
        {
            this.Experience = (killer as Player)?.SelectedCharacter?.Experience ?? 0;
            this.Kills.Add((killed, killer));
            return default;
        }
    }
}
