// <copyright file="WanderingMerchantsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.WanderingMerchants;
using HNMO.GameLogic.Tests.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the merchants who move from place to place.</summary>
[TestFixture]
internal sealed class WanderingMerchantsTests : GameContextTestBase
{
    private readonly List<string> _draws = [];

    /// <summary>Makes three maps.</summary>
    [SetUp]
    public void SetUpMaps()
    {
        this.World.Configuration.Maps.Add((Model.GameMapDefinition)this.World.FirstMap.Definition);
        this.World.Configuration.Maps.Add(Map(2));
        this.World.Configuration.Maps.Add(Map(3));
        this._draws.Clear();
    }

    /// <summary>No error was logged.</summary>
    [TearDown]
    public void CheckErrors() => Assert.That(this.World.Logger.Errors, Is.Empty);

    /// <summary>A merchant stays from one to three hours.</summary>
    [Test]
    public void Defaults()
    {
        var settings = (WanderingMerchantsConfiguration)new WanderingMerchantsPlugIn().CreateDefaultConfig();
        Assert.That(
            (settings.PreStartMessageDelay, settings.TaskDuration, settings.MinimumSpawnDuration, settings.MaximumSpawnDuration, settings.Timetable.Count),
            Is.EqualTo((TimeSpan.Zero, TimeSpan.FromMinutes(1), TimeSpan.FromHours(1), TimeSpan.FromHours(3), 0)));
    }

    /// <summary>It comes at the first check after ten seconds, and goes to another place when its time is over.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MoveAsync()
    {
        this.AddMerchant(248, (0, 10), (2, 20), (3, 30));
        var plugIn = this.Create(1, 60, 1, 90, 0, 60);
        await this.CheckAsync(plugIn, 0, string.Empty).ConfigureAwait(false);
        await this.CheckAsync(plugIn, 59_999, string.Empty).ConfigureAwait(false);
        await this.CheckAsync(plugIn, 1, "248@2:20").ConfigureAwait(false);
        Assert.That(this._draws, Is.EqualTo(new[] { "0..3", "60..180" }));

        // The scripted time was the shortest: an hour.
        await this.CheckAsync(plugIn, 59 * 60_000, "248@2:20").ConfigureAwait(false);
        await this.CheckAsync(plugIn, 59_999, "248@2:20").ConfigureAwait(false);
        await this.CheckAsync(plugIn, 1, "248@3:30").ConfigureAwait(false);
        Assert.That(this._draws.Skip(2), Is.EqualTo(new[] { "0..2", "60..180" }));
        await this.CheckAsync(plugIn, 89 * 60_000, "248@3:30").ConfigureAwait(false);
        await this.CheckAsync(plugIn, 60_000, "248@0:10").ConfigureAwait(false);
    }

    /// <summary>The first ten seconds count from the first check, also if there are more checks.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FirstDelayAsync()
    {
        this.AddMerchant(248, (0, 10), (2, 20));
        var plugIn = this.Create(1, 60);
        plugIn.Configuration = new() { TaskDuration = TimeSpan.FromMilliseconds(1) };
        await this.CheckAsync(plugIn, 0, string.Empty).ConfigureAwait(false);
        await this.CheckAsync(plugIn, 9999, string.Empty).ConfigureAwait(false);
        await this.CheckAsync(plugIn, 1, "248@2:20").ConfigureAwait(false);
    }

    /// <summary>Who doesn't wander: with one place, in another way, or what is switched off.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OthersAsync()
    {
        this.AddMerchant(100, (0, 10));
        this.AddMerchant(101, (0, 10), (2, 20)).IsActive = false;
        this.AddMerchant(102, (0, 10), (2, 20));
        foreach (var area in this.World.Configuration.Maps.SelectMany(x => x.MonsterSpawns).Where(x => x.MonsterDefinition!.Number == 102))
        {
            area.SpawnTrigger = SpawnTrigger.ManuallyForEvent;
        }

        this.AddMerchant(103, (2, 40), (3, 50));
        this.World.Configuration.Maps.Single(x => x.Number == 3).IsActive = false;
        this.AddMerchant(104, (0, 60), (2, 70));
        this.AddMerchant(105, (0, 61), (2, 71));
        var plugIn = this.Create(0, 60, 1, 60);
        await this.CheckAsync(plugIn, 0, string.Empty).ConfigureAwait(false);
        await this.CheckAsync(plugIn, 60_000, "104@0:60 105@2:71").ConfigureAwait(false);
    }

    /// <summary>Nobody comes on a server which the settings leave out.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ServerAsync()
    {
        this.AddMerchant(248, (0, 10), (2, 20));
        var plugIn = new Disabled();
        await this.CheckAsync(plugIn, 0, string.Empty).ConfigureAwait(false);
        await this.CheckAsync(plugIn, 120_000, string.Empty).ConfigureAwait(false);
        Assert.That(plugIn.Asked, Is.EqualTo(2));
    }

    /// <summary>A single-spawn merchant still renews its next wandering check time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SingleSpawnRenewsNextWanderingAtAsync()
    {
        this.AddMerchant(100, (0, 10));
        var plugIn = this.Create();
        await this.CheckAsync(plugIn, 0, string.Empty).ConfigureAwait(false);
        await this.CheckAsync(plugIn, 60_000, string.Empty).ConfigureAwait(false);
        Assert.That(this._draws, Is.Empty);
    }

    /// <summary>Inverted min/max stay durations are ordered instead of throwing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InvertedSpawnDurationClampsSafelyAsync()
    {
        this.AddMerchant(248, (0, 10), (2, 20));
        var plugIn = this.Create(1, 90);
        plugIn.Configuration = new()
        {
            MinimumSpawnDuration = TimeSpan.FromMinutes(180),
            MaximumSpawnDuration = TimeSpan.FromMinutes(60),
        };
        await this.CheckAsync(plugIn, 0, string.Empty).ConfigureAwait(false);
        await this.CheckAsync(plugIn, 60_000, "248@2:20").ConfigureAwait(false);
        Assert.That(this._draws, Is.EqualTo(new[] { "0..2", "60..180" }));
    }

    private WanderingMerchantsPlugIn Create(params int[] values) => new(new Scripted(new(values), this._draws));

    private Model.MonsterDefinition AddMerchant(short number, params (short Map, byte X)[] places)
    {
        var definition = Npc(number);
        definition.ObjectKind = NpcObjectKind.PassiveNpc;
        foreach (var (mapNumber, x) in places)
        {
            var map = this.World.Configuration.Maps.Single(y => y.Number == mapNumber);
            map.MonsterSpawns.Add(new Model.MonsterSpawnArea { GameMap = map, MonsterDefinition = definition, SpawnTrigger = SpawnTrigger.Wandering, Quantity = 1, X1 = x, X2 = x, Y1 = 5, Y2 = 5 });
        }

        return definition;
    }

    private async Task CheckAsync(WanderingMerchantsPlugIn plugIn, int milliseconds, string expected)
    {
        this.World.Clock.Advance(milliseconds);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        var merchants = this.Game.Maps
            .SelectMany(x => x.GetObjects().OfType<NonPlayerCharacter>())
            .Where(x => x.Definition.Number >= 100)
            .Select(x => $"{x.Definition.Number}@{x.CurrentMap.Definition.Number}:{x.Position.X}")
            .Order();
        Assert.That(string.Join(' ', merchants), Is.EqualTo(expected));
    }

    private sealed class Disabled : WanderingMerchantsPlugIn
    {
        public int Asked { get; private set; }

        public override bool IsEnabledOn(IGameContext gameContext)
        {
            this.Asked++;
            return false;
        }
    }

    private sealed class Scripted(Queue<int> values, List<string> draws) : RandomSourceBase
    {
        public override int NextInt(int min, int max)
        {
            draws.Add($"{min}..{max}");
            return values.Dequeue();
        }

        public override double NextDouble() => 0;
    }
}
