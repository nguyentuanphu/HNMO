// <copyright file="MapPopulationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Players;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Those who are always on a map follow the changes of the configuration.</summary>
[TestFixture]
internal sealed class MapPopulationTests : GameContextTestBase
{
    private ConfigurationChangeMediator _mediator = null!;
    private Model.GameMapDefinition _definition = null!;
    private Model.MonsterDefinition _monster = null!;

    /// <summary>Makes a game which follows the changes, with a map and a monster on it.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpMapAsync()
    {
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this._mediator = new(() => this.World.Configuration, NullLogger<ConfigurationChangeMediator>.Instance);
        this.Game = new LiveGame(this.World, this._mediator);
        this._definition = Map(5);
        this._monster = Npc(1);
        this.World.Configuration.Maps.Add(this._definition);
        this.World.Configuration.Monsters.Add(this._monster);
        this._definition.MonsterSpawns.Add(this.Area(60, 2));
    }

    /// <summary>A changed area is set up again: the old monsters go and the new ones come.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangeAsync()
    {
        var area = (Model.MonsterSpawnArea)this._definition.MonsterSpawns.Single();
        this._definition.MonsterSpawns.Add(this.Area(80, 1));
        var map = await this.GetMapAsync().ConfigureAwait(false);
        var before = map.GetObjects().OfType<Monster>().ToList();
        Assert.That(Places(map), Is.EqualTo(new[] { 60, 60, 80 }));

        await this.ChangeAsync(area, x => (x.X1, x.X2, x.Quantity) = (70, 70, 3)).ConfigureAwait(false);
        Assert.That(Places(map), Is.EqualTo(new[] { 70, 70, 70, 80 }));
        Assert.That(before.Select(x => x.IsAlive), Is.EquivalentTo(new[] { false, false, true }));
        Assert.That(area.X1, Is.EqualTo(70));

        await this.ChangeAsync(area, x => x.SpawnTrigger = SpawnTrigger.OnceAtEventStart).ConfigureAwait(false);
        Assert.That(Places(map), Is.EqualTo(new[] { 80 }));
        await this.ChangeAsync(area, x => x.SpawnTrigger = SpawnTrigger.Automatic).ConfigureAwait(false);
        Assert.That(Places(map), Is.EqualTo(new[] { 70, 70, 70, 80 }));
    }

    /// <summary>A monster which waits for its return doesn't come back to an area which has changed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeadMonsterAsync()
    {
        this._monster.RespawnDelay = TimeSpan.FromSeconds(20);
        var map = await this.GetMapAsync().ConfigureAwait(false);
        var monster = map.GetObjects().OfType<Monster>().First();
        await monster.TakeHitAsync(new(new HitInfo(5000, 0, DamageAttributes.Undefined)), TestCombatant.Player()).ConfigureAwait(false);
        Assert.That(monster.IsAlive, Is.False);
        await this.ChangeAsync((Model.MonsterSpawnArea)this._definition.MonsterSpawns.Single(), x => x.X1 = x.X2 = 70).ConfigureAwait(false);
        for (var i = 0; i < 30; i++)
        {
            this.World.Clock.Advance(1000);
            await Task.Delay(2).ConfigureAwait(false);
        }

        Assert.That(Places(map), Is.EqualTo(new[] { 70, 70 }));
        Assert.That(monster.IsAlive, Is.False);
    }

    /// <summary>A new area appears at once, but only on its map, and only once in the configuration.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewAsync()
    {
        var map = await this.GetMapAsync().ConfigureAwait(false);
        var secondGame = new LiveGame(this.World, this._mediator);
        await using (secondGame.ConfigureAwait(false))
        {
            var second = (await secondGame.GetMapAsync(this._definition).ConfigureAwait(false))!;
            var added = this.Area(90, 1);
            added.GameMap = new Model.GameMapDefinition { Id = this._definition.Id };
            added.MonsterDefinition = new Model.MonsterDefinition { Id = this._monster.Id };
            await this._mediator.ConfigurationAddedAsync(typeof(Model.MonsterSpawnArea), added.Id, added).ConfigureAwait(false);
            Assert.That(Places(map), Is.EqualTo(new[] { 60, 60, 90 }));
            Assert.That(Places(second), Is.EqualTo(new[] { 60, 60, 90 }));
            Assert.That(this._definition.MonsterSpawns, Has.Count.EqualTo(2));
            var known = (Model.MonsterSpawnArea)this._definition.MonsterSpawns.Last();
            Assert.That(known, Is.Not.SameAs(added));
            Assert.That(known.MonsterDefinition, Is.SameAs(this._monster));

            // Telling it again changes nothing.
            await this._mediator.ConfigurationAddedAsync(typeof(Model.MonsterSpawnArea), added.Id, added).ConfigureAwait(false);
            Assert.That(Places(map), Has.Length.EqualTo(3));

            await this.ChangeAsync(known, x => x.X1 = x.X2 = 95).ConfigureAwait(false);
            Assert.That(Places(map).Concat(Places(second)), Is.EqualTo(new[] { 60, 60, 95, 60, 60, 95 }));
        }

        var other = this.Area(91, 1);
        other.GameMap = Map(6);
        await this._mediator.ConfigurationAddedAsync(typeof(Model.MonsterSpawnArea), other.Id, other).ConfigureAwait(false);
        var homeless = this.Area(92, 1);
        homeless.GameMap = null;
        await this._mediator.ConfigurationAddedAsync(typeof(Model.MonsterSpawnArea), homeless.Id, homeless).ConfigureAwait(false);
        Assert.That(Places(map), Has.Length.EqualTo(3));
        Assert.That(this._definition.MonsterSpawns, Has.Count.EqualTo(2));
    }

    /// <summary>A deleted area goes away with its monsters, and can come again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeleteAsync()
    {
        var area = (Model.MonsterSpawnArea)this._definition.MonsterSpawns.Single();
        area.GameMap = this._definition;
        var map = await this.GetMapAsync().ConfigureAwait(false);
        await this._mediator.ConfigurationRemovedAsync(typeof(Model.MonsterSpawnArea), area.Id).ConfigureAwait(false);
        Assert.That(map.GetObjects(), Is.Empty);
        Assert.That(this._definition.MonsterSpawns, Is.Empty);
        await this._mediator.ConfigurationAddedAsync(typeof(Model.MonsterSpawnArea), area.Id, area).ConfigureAwait(false);
        Assert.That(Places(map), Is.EqualTo(new[] { 60, 60 }));
    }

    /// <summary>After the end of the game, nobody comes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EndAsync()
    {
        var area = (Model.MonsterSpawnArea)this._definition.MonsterSpawns.Single();
        var map = await this.GetMapAsync().ConfigureAwait(false);
        await this.Game.DisposeAsync().ConfigureAwait(false);
        var before = map.GetObjects();
        await this.ChangeAsync(area, x => x.Quantity = 5).ConfigureAwait(false);
        var added = this.Area(90, 1);
        added.GameMap = this._definition;
        await this._mediator.ConfigurationAddedAsync(typeof(Model.MonsterSpawnArea), added.Id, added).ConfigureAwait(false);
        Assert.That(map.GetObjects(), Is.EqualTo(before));
        Assert.That(area.Quantity, Is.EqualTo(2));
        Assert.That(this._definition.MonsterSpawns, Has.Count.EqualTo(1));
    }

    private static int[] Places(GameMap map) => [.. map.GetObjects().OfType<Monster>().Select(x => (int)x.Position.X).Order()];

    private async Task<GameMap> GetMapAsync() => (await this.Game.GetMapAsync(this._definition).ConfigureAwait(false))!;

    private Model.MonsterSpawnArea Area(byte column, short quantity) => new()
    {
        Id = Guid.NewGuid(), MonsterDefinition = this._monster, X1 = column, X2 = column, Y1 = 60, Y2 = 60, Quantity = quantity,
    };

    private async Task ChangeAsync(Model.MonsterSpawnArea area, Action<Model.MonsterSpawnArea> change)
    {
        var changed = (Model.MonsterSpawnArea)area.Clone(this.World.Configuration);
        change(changed);
        await this._mediator.ConfigurationChangedAsync(typeof(Model.MonsterSpawnArea), area.Id, changed).ConfigureAwait(false);
    }

    private sealed class LiveGame : GameContext
    {
        public LiveGame(PlayerWorld world, IConfigurationChangeMediator mediator)
            : base(world.Configuration, world.PersistenceContextProvider, world.PlugInManager, world, RealmKind.SeasonSix, world.Clock)
            => this.ConfigurationChangeMediator = mediator;
    }
}
