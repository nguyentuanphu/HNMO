// <copyright file="WorldPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the weather, and for the amount and the strength of monsters.</summary>
[TestFixture]
internal sealed class WorldPlugInTests : GameContextTestBase
{
    /// <summary>How the number of monsters changes.</summary>
    /// <param name="quantity">The stored number.</param>
    /// <param name="multiplier">The factor.</param>
    /// <param name="expected">The number.</param>
    [TestCase(10, 2, 20)]
    [TestCase(10, 0.1, 5)]
    [TestCase(10, 7, 50)]
    [TestCase(5, 0.5, 3)]
    [TestCase(1, 0.5, 1)]
    [TestCase(3, 1.5, 5)]
    [TestCase(0, 3, 0)]
    [TestCase(7, 0, 7)]
    [TestCase(7, -2, 7)]
    [TestCase(7, double.NaN, 7)]
    [TestCase(7, double.PositiveInfinity, 7)]
    public void Amount(int quantity, double multiplier, int expected) => Assert.That(MonsterAmountConfiguration.Apply(quantity, multiplier), Is.EqualTo(expected));

    /// <summary>A map gets more of its monsters, but not of its merchants, and other maps stay as they are.</summary>
    /// <param name="mapNumber">The number of the map with the settings.</param>
    /// <param name="monsters">The number of monsters.</param>
    /// <returns>The task.</returns>
    [TestCase(7, 6)]
    [TestCase(8, 2)]
    public async Task AmountOnMapAsync(short mapNumber, int monsters)
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new MonsterAmountPlugIn { Configuration = new() { Maps = [new() { MapNumber = mapNumber, Multiplier = 3 }] } });
        var map = await this.MakeMapAsync(2).ConfigureAwait(false);
        Assert.That((map.GetObjects().OfType<Monster>().Count(), map.GetObjects().OfType<NonPlayerCharacter>().Count(x => x is not AttackableNpcBase)), Is.EqualTo((monsters, 1)));
    }

    /// <summary>What a new line of the settings begins with.</summary>
    [Test]
    public void NewLines()
        => Assert.That((new MonsterAmountConfiguration.MapAmount().Multiplier, new MonsterAttributeScalerConfiguration.MapPercentage().Percentage), Is.EqualTo((1.0, 25f)));

    /// <summary>The monsters get stronger once, and have their whole health.</summary>
    /// <param name="all">The percentage for all values.</param>
    /// <param name="ofMap">The percentage of the map, if it has one.</param>
    /// <param name="health">The health of 100.</param>
    /// <param name="defense">The defense of 50.</param>
    /// <returns>The task.</returns>
    [TestCase(0f, null, 140f, 55f)]
    [TestCase(1f, null, 101f, 50.5f)]
    [TestCase(20f, null, 120f, 60f)]
    [TestCase(20f, 50f, 150f, 75f)]
    [TestCase(20f, 0f, 100f, 50f)]
    [TestCase(20f, -10f, 100f, 50f)]
    public async Task ScaleAsync(float all, float? ofMap, float health, float defense)
    {
        var plugIn = new MonsterAttributeScaler { Configuration = new() { ScaleAllPercentage = all, HealthPercentage = 40, DefensePercentage = 10 } };
        if (ofMap is { } percentage)
        {
            plugIn.Configuration.PerMap.Add(new() { Map = 7, Percentage = percentage });
        }

        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(plugIn);
        var map = await this.MakeMapAsync(1).ConfigureAwait(false);
        var monster = map.GetObjects().OfType<Monster>().Single();
        await plugIn.ObjectAddedToMapAsync(map, monster).ConfigureAwait(false);
        Assert.That(new[] { monster.Attributes[Stats.MaximumHealth], monster.CurrentHealth, monster.Attributes[Stats.DefenseBase] }, Is.EqualTo(new[] { health, health, defense }).Within(0.001f));
    }

    /// <summary>With the default settings all six values are a quarter higher.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DefaultScaleAsync()
    {
        var plugIn = new MonsterAttributeScaler();
        var map = await this.MakeMapAsync(1).ConfigureAwait(false);
        var monster = map.GetObjects().OfType<Monster>().Single();
        await plugIn.ObjectAddedToMapAsync(map, monster).ConfigureAwait(false);
        Assert.That(
            new[] { Stats.MinimumPhysBaseDmg, Stats.MaximumPhysBaseDmg, Stats.AttackRatePvm, Stats.DefenseRatePvm, Stats.DefenseBase, Stats.MaximumHealth }.Select(x => monster.Attributes[x]),
            Is.EqualTo(new[] { 12.5f, 25f, 37.5f, 50f, 62.5f, 125f }));
    }

    /// <summary>The weather is drawn for each map, stays for the drawn time, and is told to all and to those who come.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WeatherAsync()
    {
        var random = new ScriptedRandomSource(2, 9, 12, 1, 0, 19, 0, 5, 10);
        var plugIn = new WeatherUpdatePlugIn(random);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(plugIn);
        this.World.Configuration.Maps.Add((Model.GameMapDefinition)this.World.FirstMap.Definition);
        var player = await this.EnterAsync().ConfigureAwait(false);
        var views = (PlayerViews)player.ViewPlugIns;
        views.TakeLog();
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(GetWeather(), Is.EqualTo(new[] { "weather 2/9" }));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..3", "int 0..10", "int 10..20" }));
        await plugIn.ObjectAddedToMapAsync(player.CurrentMap!, player).ConfigureAwait(false);
        Assert.That(GetWeather(), Is.EqualTo(new[] { "weather 2/9" }));
        this.World.Clock.Advance(11_999);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(GetWeather(), Is.Empty);
        this.World.Clock.Advance(1);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(GetWeather(), Is.EqualTo(new[] { "weather 1/0" }));
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(GetWeather(), Is.EqualTo(new[] { "weather 0/5" }));

        IEnumerable<string> GetWeather() => views.TakeLog().Where(x => x.StartsWith("weather", StringComparison.Ordinal));
    }

    /// <summary>Kundun gets health each second, and more after ten minutes. A dead one stays dead.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task KundunAsync()
    {
        var plugIn = new KundunHealthRefillPlugIn { Configuration = new() { MonsterNumber = 5, HealthPerSecond = 2, HealthPerInterval = 30, Interval = TimeSpan.FromSeconds(3) } };
        var map = await this.MakeMapAsync(1).ConfigureAwait(false);
        var monster = map.GetObjects().OfType<Monster>().Single();
        var player = await this.EnterAsync().ConfigureAwait(false);
        await monster.TakeHitAsync(new HitResult(new HitInfo(90, 0, 0)), player).ConfigureAwait(false);
        var health = new List<int>();
        for (var i = 0; i < 5; i++)
        {
            await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
            health.Add(monster.CurrentHealth);
            this.World.Clock.Advance(1000);
        }

        Assert.That(health, Is.EqualTo(new[] { 12, 14, 16, 48, 50 }));
        await monster.TakeHitAsync(new HitResult(new HitInfo(90, 0, 0)), player).ConfigureAwait(false);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(monster.CurrentHealth, Is.Zero);

        // The next interval ends after 6 seconds, also for one which has just come back.
        await map.RemoveAsync(monster).ConfigureAwait(false);
        var next = new Monster(new Model.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }, monster.Definition, map, RealmKind.SeasonSix);
        await next.SpawnAsync().ConfigureAwait(false);
        await next.TakeHitAsync(new HitResult(new HitInfo(90, 0, 0)), player).ConfigureAwait(false);
        this.World.Clock.Advance(1000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(next.CurrentHealth, Is.EqualTo(42));
        var defaults = (KundunHealthRefillConfiguration)plugIn.CreateDefaultConfig();
        Assert.That((defaults.MonsterNumber, defaults.HealthPerSecond, defaults.HealthPerInterval, defaults.Interval), Is.EqualTo(((short)275, 400, 15_000, TimeSpan.FromMinutes(10))));
    }

    /// <summary>Without any health in the settings, or with less than nothing, Kundun gets none.</summary>
    /// <param name="health">The health in the settings.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task KundunWithoutHealthAsync([Values(0, -5)] int health)
    {
        var plugIn = new KundunHealthRefillPlugIn { Configuration = new() { MonsterNumber = 5, HealthPerSecond = health, HealthPerInterval = health, Interval = TimeSpan.FromSeconds(1) } };
        var monster = (await this.MakeMapAsync(1).ConfigureAwait(false)).GetObjects().OfType<Monster>().Single();
        await monster.TakeHitAsync(new HitResult(new HitInfo(90, 0, 0)), await this.EnterAsync().ConfigureAwait(false)).ConfigureAwait(false);
        for (var i = 0; i < 3; i++)
        {
            await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
            this.World.Clock.Advance(1000);
        }

        Assert.That(monster.CurrentHealth, Is.EqualTo(10));
    }

    private async Task<GameMap> MakeMapAsync(short quantity)
    {
        var definition = Map(7);
        this.World.Configuration.Maps.Add(definition);
        var monster = Npc(5, (Stats.MinimumPhysBaseDmg, 10), (Stats.MaximumPhysBaseDmg, 20), (Stats.AttackRatePvm, 30), (Stats.DefenseRatePvm, 40), (Stats.DefenseBase, 50));
        var merchant = Npc(6);
        merchant.ObjectKind = NpcObjectKind.PassiveNpc;
        foreach (var (kind, count) in new[] { (monster, quantity), (merchant, (short)1) })
        {
            definition.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = kind, GameMap = definition, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10, Quantity = count, SpawnTrigger = SpawnTrigger.Automatic });
        }

        return (await this.Game.GetMapAsync(definition).ConfigureAwait(false))!;
    }
}
