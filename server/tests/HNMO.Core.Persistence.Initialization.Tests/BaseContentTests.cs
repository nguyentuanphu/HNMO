// <copyright file="BaseContentTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence.InMemory;

/// <summary>Tests for <see cref="BaseContent"/>.</summary>
[TestFixture]
internal sealed class BaseContentTests
{
    private IContext _context = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Makes a game with some maps.</summary>
    [SetUp]
    public void SetUp()
    {
        this._context = new InMemoryPersistenceContextProvider().CreateNewContext();
        this._configuration = this._context.CreateNew<GameConfiguration>();
        foreach (var (number, discriminator) in new (short, int)[] { (0, 1), (0, 0), (1, 0), (2, 0), (3, 0), (51, 0) })
        {
            var map = this._context.CreateNew<GameMapDefinition>();
            (map.Number, map.Discriminator) = (number, discriminator);
            this._configuration.Maps.Add(map);
        }
    }

    /// <summary>Forgets the game.</summary>
    [TearDown]
    public void TearDown() => this._context.Dispose();

    /// <summary>There are four groups of drops, on each map.</summary>
    [Test]
    public void GroupsOfDrops()
    {
        this.AddOption(ItemOptionTypes.Excellent);
        BaseContent.AddDropGroups(this._context, this._configuration);
        Assert.That(this._configuration.DropItemGroups.Select(x => (x.GetId().ToString()[..13], x.ItemType, x.Chance)), Is.EqualTo(new[]
        {
            ("00000200-0001", SpecialItemType.Money, 0.5),
            ("00000200-0002", SpecialItemType.RandomItem, 0.3),
            ("00000200-0003", SpecialItemType.Excellent, 0.002),
            ("00000200-0004", SpecialItemType.Jewel, 0.001),
        }));
        Assert.That(this._configuration.DropItemGroups.Select(x => x.Description.Value), Is.All.Contains("||vi="));
        Assert.That(this._configuration.Maps.Select(x => x.DropItemGroups), Is.All.EqualTo(this._configuration.DropItemGroups));
        Assert.That(this._configuration.DropItemGroups.Select(x => x.ItemLevel), Is.EqualTo(new byte?[] { null, null, 0, null }));
        Assert.That(this._configuration.DropItemGroups.Select(x => (x.MinimumMonsterLevel, x.MaximumMonsterLevel, x.PossibleItems.Count)), Is.All.EqualTo(((byte?)null, (byte?)null, 0)));
    }

    /// <summary>A realm without excellent options has no group for excellent items.</summary>
    /// <param name="hasOtherOption">Whether there is another option.</param>
    [Test]
    public void NoExcellentItems([Values] bool hasOtherOption)
    {
        if (hasOtherOption)
        {
            this.AddOption(ItemOptionTypes.Wing);
        }

        BaseContent.AddDropGroups(this._context, this._configuration);
        Assert.That(this._configuration.DropItemGroups.Select(x => x.ItemType), Is.EqualTo(new[] { SpecialItemType.Money, SpecialItemType.RandomItem, SpecialItemType.Jewel }));
    }

    /// <summary>A group which is there already isn't changed.</summary>
    [Test]
    public void OwnGroupStays()
    {
        var own = (DropItemGroup)this._context.CreateNewWithId(typeof(DropItemGroup), SeedIds.Create<DropItemGroup>(2));
        own.Chance = 0.7;
        this.AddOption(ItemOptionTypes.Excellent);
        this._configuration.DropItemGroups.Add(own);
        BaseContent.AddDropGroups(this._context, this._configuration);
        BaseContent.AddDropGroups(this._context, this._configuration);
        Assert.That(this._configuration.DropItemGroups.Select(x => x.Chance), Is.EqualTo(new[] { 0.7, 0.5, 0.002, 0.001 }));
        Assert.That(this._configuration.Maps.Select(x => x.DropItemGroups.Count), Is.All.EqualTo(3));
    }

    /// <summary>The Arena Herald stands in four towns.</summary>
    [Test]
    public void ArenaHerald()
    {
        BaseContent.AddArenaHerald(this._context, this._configuration);
        BaseContent.AddArenaHerald(this._context, this._configuration);
        var herald = this._configuration.Monsters.Single();
        Assert.That((herald.GetId(), herald.Number, herald.ObjectKind), Is.EqualTo((new Guid("00000600-0384-0000-0000-000000000000"), (short)900, NpcObjectKind.PassiveNpc)));
        var places = this._configuration.Maps.SelectMany(map => map.MonsterSpawns.Select(x => (map.Number, map.Discriminator, x.X1, x.X2, x.Y1, x.Y2, x.Quantity))).ToList();
        Assert.That(places, Is.EqualTo(new (short, int, byte, byte, byte, byte, short)[]
        {
            (0, 0, 133, 133, 117, 117, 1),
            (2, 0, 199, 199, 34, 34, 1),
            (3, 0, 170, 170, 108, 108, 1),
            (51, 0, 48, 48, 222, 222, 1),
        }));
        var spawns = this._configuration.Maps.SelectMany(x => x.MonsterSpawns).ToList();
        Assert.That(spawns.Select(x => x.GetId()), Is.EqualTo(new[] { 4000, 4002, 4003, 4051 }.Select(x => new Guid($"00000602-{x:x4}-0384-0000-000000000000"))));
        Assert.That(spawns.Select(x => x.Direction), Is.All.EqualTo(Direction.South));
        Assert.That(herald.Designation.Value, Is.EqualTo("Arena Herald||vi=Sứ giả Đấu trường"));
        Assert.That(spawns.Select(x => x.MonsterDefinition), Is.All.SameAs(herald));
        Assert.That(spawns.Select(x => x.GameMap), Is.EqualTo(this._configuration.Maps.Where(x => x.MonsterSpawns.Count > 0)));
    }

    /// <summary>A town with an Arena Herald gets no second one, and there is only one definition.</summary>
    [Test]
    public void OwnHeraldStays()
    {
        var own = this._context.CreateNew<MonsterDefinition>();
        own.Number = BaseContent.ArenaHeraldNumber;
        this._configuration.Monsters.Add(own);
        var noria = this._configuration.Maps.Single(x => x.Number == 3);
        var place = this._context.CreateNew<MonsterSpawnArea>();
        (place.MonsterDefinition, place.X1) = (own, 9);
        noria.MonsterSpawns.Add(place);
        BaseContent.AddArenaHerald(this._context, this._configuration);
        Assert.That(this._configuration.Monsters, Is.EqualTo(new[] { own }));
        Assert.That(noria.MonsterSpawns, Is.EqualTo(new[] { place }));
        Assert.That(this._configuration.Maps.SelectMany(x => x.MonsterSpawns), Has.Exactly(4).Items.And.All.Property(nameof(MonsterSpawnArea.MonsterDefinition)).SameAs(own));
    }

    /// <summary>A town which isn't there gets no Arena Herald.</summary>
    [Test]
    public void MissingTown()
    {
        this._configuration.Maps.Remove(this._configuration.Maps.Single(x => x.Number == 2));
        BaseContent.AddArenaHerald(this._context, this._configuration);
        Assert.That(this._configuration.Maps.Where(x => x.MonsterSpawns.Count > 0).Select(x => x.Number), Is.EqualTo(new short[] { 0, 3, 51 }));
    }

    private void AddOption(ItemOptionType type)
    {
        var stored = (ItemOptionType)this._context.CreateNewWithId(typeof(ItemOptionType), type.Id);
        var definition = this._context.CreateNew<ItemOptionDefinition>();
        var option = this._context.CreateNew<IncreasableItemOption>();
        option.OptionType = stored;
        definition.PossibleOptions.Add(option);
        this._configuration.ItemOptions.Add(definition);
    }
}
