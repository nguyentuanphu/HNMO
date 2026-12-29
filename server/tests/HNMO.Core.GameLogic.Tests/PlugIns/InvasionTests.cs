// <copyright file="InvasionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the invasions.</summary>
[TestFixture]
internal sealed class InvasionTests : GameContextTestBase
{
    private Recorder _recorder = null!;

    /// <summary>Makes the maps and the monsters.</summary>
    [SetUp]
    public void SetUpMaps()
    {
        var first = (Model.GameMapDefinition)this.World.FirstMap.Definition;
        first.Name = "Lorencia||vi=Lo";
        this.World.Configuration.Maps.Add(first);
        foreach (var (number, name) in new (short, string)[] { (1, "Dungeon"), (2, "Devias"), (3, "Noria"), (7, "Atlans"), (8, "Tarkan") })
        {
            var map = Map(number);
            map.Name = name;
            this.World.Configuration.Maps.Add(map);
        }

        foreach (var number in new short[] { 43, 44, 53, 54, 78, 79, 80, 81, 82, 83, 135, 136, 137 })
        {
            var monster = Npc(number);
            (monster.ObjectKind, monster.Designation) = (DataModel.Configuration.NpcObjectKind.Monster, $"Monster {number}");
            this.World.Configuration.Monsters.Add(monster);
        }

        this._recorder = new();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IInvasionStartedPlugIn>(this._recorder);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IInvasionEndedPlugIn>(this._recorder);
    }

    /// <summary>No error was logged.</summary>
    [TearDown]
    public void CheckErrors() => Assert.That(this.World.Logger.Errors, Is.Empty);

    /// <summary>The usual settings.</summary>
    /// <param name="type">The invasion.</param>
    /// <param name="minutes">The first time in minutes.</param>
    /// <param name="isSingle">Whether all come to one map.</param>
    /// <param name="mobs">The monsters.</param>
    [TestCase(typeof(GoldenInvasionPlugIn), 30, false, "43x20@0 78x20@3 54x20@2 53x10@2 81x20@7 80x10@7 83x20@8 82x10@8 79x10@0,3,2 493x10@2 494x10@4 495x10@33 496x10@10 497x10@37 498x10@38 499x10@57 500x10@56 501x5@8,7 502x10@51")]
    [TestCase(typeof(RedDragonInvasionPlugIn), 90, false, "44x5@0,3,2")]
    [TestCase(typeof(WhiteWizardInvasionPlugIn), 150, true, "135x1@0,3,2! 136x15@0,3,2 137x10@0,3,2")]
    public void Defaults(Type type, int minutes, bool isSingle, string mobs)
    {
        var settings = (PeriodicInvasionConfiguration)((SimpleInvasionPlugIn)Activator.CreateInstance(type)!).CreateDefaultConfig();
        Assert.That(settings.Timetable.Select(x => x.ToTimeSpan().TotalMinutes), Is.EqualTo(Enumerable.Range(0, 6).Select(x => minutes + (240 * x))));
        Assert.That((settings.PreStartMessageDelay, settings.TaskDuration, settings.ForceSingleMap), Is.EqualTo((TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(30), isSingle)));
        Assert.That(string.Join(' ', settings.Mobs.Select(x => $"{x.MonsterId}x{x.Count}@{string.Join(',', x.MapIds)}{(x.AnnounceDeath ? "!" : string.Empty)}")), Is.EqualTo(mobs));
        Assert.That(settings.Mobs, Has.All.Matches<InvasionSpawnConfiguration>(x => x is { MapStrategy: SpawnMapStrategy.RandomMap, X: null, Y: null }));
        Assert.That(settings.StartMessage.ToString(), Is.EqualTo("[{mapName}] Invasion!"));
    }

    /// <summary>The golden monsters have their own maps. Only that of the dragon is drawn, and everybody hears of it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GoldenAsync()
    {
        var plugIn = this.Register(new GoldenInvasionPlugIn(new Scripted(1)));
        var (views, elsewhere) = ((PlayerViews)(await this.EnterAsync().ConfigureAwait(false)).ViewPlugIns, await this.EnterAsync("Other").ConfigureAwait(false));
        await elsewhere.WarpToAsync(new Model.ExitGate { Map = this.World.Configuration.Maps.Single(x => x.Number == 7), X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }).ConfigureAwait(false);
        await elsewhere.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        var others = (PlayerViews)elsewhere.ViewPlugIns;
        this.TakeMessages(views);
        this.TakeMessages(others);
        await this.StartAsync(plugIn).ConfigureAwait(false);
        Assert.That(this.TakeMessages(views), Is.EqualTo(new[] { "GoldenCenter: [Noria] Invasion!" }));
        this.World.Clock.Advance(2999);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(this.CountMonsters(), Is.Empty);
        this.World.Clock.Advance(1);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(this.CountMonsters(), Is.EqualTo(new[] { "0:43x20", "2:53x10", "2:54x20", "3:78x20", "3:79x10", "7:80x10", "7:81x20", "8:82x10", "8:83x20" }));
        Assert.That(this.TakeMessages(views), Is.EqualTo(new[] { "GoldenDragonInvasion on" }));
        Assert.That(this.TakeMessages(others), Is.EqualTo(new[] { "GoldenCenter: [Noria] Invasion!" }));
        Assert.That(this._recorder.Take(), Is.EqualTo("started GoldenInvasionPlugIn Noria"));
        Assert.That(this.Game.Maps.SelectMany(x => x.GetObjects().OfType<Monster>()).Select(x => (x.CurrentMap, x.Position)).Distinct().Count(), Is.GreaterThan(130));

        // Whoever comes later sees it as well.
        var late = await this.EnterAsync("Late").ConfigureAwait(false);
        Assert.That(() => this.TakeMessages((PlayerViews)late.ViewPlugIns), Is.EqualTo(new[] { "GoldenDragonInvasion on" }).After(2000, 20));

        this.World.Clock.Advance(30 * 60 * 1000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(this.CountMonsters(), Is.Empty);
        Assert.That(this.TakeMessages(views), Is.EqualTo(new[] { "GoldenDragonInvasion off" }));
        Assert.That(this.TakeMessages(others), Is.Empty);
        Assert.That(this._recorder.Take(), Is.EqualTo("ended GoldenInvasionPlugIn"));
    }

    /// <summary>The white wizard and his army come to the same map, and everybody hears who has killed him. The clients show nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WhiteWizardAsync()
    {
        var plugIn = this.Register(new WhiteWizardInvasionPlugIn(new Scripted(2)));
        var player = await this.EnterAsync().ConfigureAwait(false);
        var views = (PlayerViews)player.ViewPlugIns;
        this.TakeMessages(views);
        await this.RunAsync(plugIn).ConfigureAwait(false);
        Assert.That(this.CountMonsters(), Is.EqualTo(new[] { "2:135x1", "2:136x15", "2:137x10" }));
        Assert.That(this.TakeMessages(views), Is.EqualTo(new[] { "GoldenCenter: [Devias] Invasion!" }));
        await this.KillAsync(136, player).ConfigureAwait(false);
        Assert.That(this.TakeMessages(views), Is.Empty);
        await this.KillAsync(135, new TestCombatant(CombatantKind.Pet) { Owner = player }).ConfigureAwait(false);
        Assert.That(() => this.TakeMessages(views), Is.EqualTo(new[] { "GoldenCenter: Tester has defeated Monster 135 on Devias!" }).After(2000, 20));
    }

    /// <summary>Whatever the realm doesn't have is left out, before anything is drawn. Without anything nobody hears of it.</summary>
    /// <param name="off">The numbers of the monsters which don't exist.</param>
    /// <param name="offMaps">The numbers of the maps which don't exist.</param>
    /// <param name="draws">The number of maps to choose from.</param>
    /// <param name="expected">Who comes.</param>
    /// <returns>The task.</returns>
    [TestCase("136 137", "", "int 0..3", "0:135x1")]
    [TestCase("135", "0", "int 0..2", "3:136x15|3:137x10")]
    [TestCase("", "0 2", "", "3:135x1|3:136x15|3:137x10")]
    [TestCase("135 136 137", "", "", "")]
    [TestCase("", "0 2 3", "", "")]
    public async Task RealmAsync(string off, string offMaps, string draws, string expected)
    {
        foreach (var number in off.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            this.World.Configuration.Monsters.Single(x => $"{x.Number}" == number).IsActive = false;
        }

        foreach (var number in offMaps.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            this.World.Configuration.Maps.Single(x => $"{x.Number}" == number).IsActive = false;
        }

        var random = new Scripted(0);
        var plugIn = this.Register(new WhiteWizardInvasionPlugIn(random));
        await this.RunAsync(plugIn).ConfigureAwait(false);
        Assert.That(string.Join('|', this.CountMonsters()), Is.EqualTo(expected));
        Assert.That(string.Join('|', random.MapDraws), Is.EqualTo(draws));
        Assert.That(this._recorder.Take(), expected.Length == 0 ? Is.Empty : Does.StartWith("started WhiteWizardInvasionPlugIn"));
        this.World.Clock.Advance(30 * 60 * 1000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(this._recorder.Take(), Is.EqualTo(expected.Length == 0 ? string.Empty : "ended WhiteWizardInvasionPlugIn"));
    }

    /// <summary>Which map everybody hears of, if the announced monster is missing.</summary>
    /// <param name="maps">The maps of another monster.</param>
    /// <param name="draws">What is drawn.</param>
    /// <param name="expected">The announced map.</param>
    /// <returns>The task.</returns>
    [TestCase("8 7", "", "Atlans")]
    [TestCase("8", "", "Tarkan")]
    [TestCase("1 3", "", "Noria")]
    [TestCase("8 3", "", "Noria")]
    [TestCase("2 3 8", "int 0..2", "Devias")]
    public async Task AnnouncedMapAsync(string maps, string draws, string expected)
    {
        var random = new Scripted(1);
        var plugIn = this.Register(new RedDragonInvasionPlugIn(random));
        plugIn.Configuration = new() { StartMessage = "In {mapName}.", EndMessage = "Over.", TaskDuration = TimeSpan.FromMinutes(1) };
        plugIn.Configuration.Mobs.Add(new() { MonsterId = 43, Count = 2, X = 30, Y = 40, MapStrategy = SpawnMapStrategy.AllMaps, MapIds = [.. maps.Split(' ').Select(ushort.Parse)] });
        var views = (PlayerViews)(await this.EnterAsync().ConfigureAwait(false)).ViewPlugIns;
        this.TakeMessages(views);
        await this.RunAsync(plugIn).ConfigureAwait(false);
        Assert.That(this.CountMonsters(), Is.EqualTo(maps.Split(' ').Order().Select(x => $"{x}:43x2")));
        Assert.That(this.Game.Maps.SelectMany(x => x.GetObjects().OfType<Monster>()).Select(x => x.Position), Has.All.EqualTo(new Point(30, 40)));
        Assert.That(string.Join('|', random.MapDraws), Is.EqualTo(draws));
        this.World.Clock.Advance(60_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(this.TakeMessages(views), Is.EqualTo(new[] { $"GoldenCenter: In {expected}.", "GoldenCenter: Over." }));
    }

    /// <summary>One monster which can't be made doesn't stop the rest of the list, and the invasion begins and ends as always.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BrokenMonsterAsync()
    {
        this.World.Configuration.Monsters.Single(x => x.Number == 43).Attributes.Clear();
        var plugIn = this.Register(new GoldenInvasionPlugIn(new Scripted(1)));
        await this.EnterAsync().ConfigureAwait(false);
        await this.RunAsync(plugIn).ConfigureAwait(false);
        Assert.That(this.CountMonsters(), Is.EqualTo(new[] { "2:53x10", "2:54x20", "3:78x20", "3:79x10", "7:80x10", "7:81x20", "8:82x10", "8:83x20" }));
        Assert.That(this._recorder.Take(), Is.EqualTo("started GoldenInvasionPlugIn Noria"));
        Assert.That(this.World.Logger.Messages, Has.Count.EqualTo(20).And.All.EqualTo("Monster 43 can't come to map 0, because it has no health in the configuration."));
        this.World.Logger.Errors.Clear();
        this.World.Clock.Advance(30 * 60 * 1000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((this.CountMonsters(), this._recorder.Take()), Is.EqualTo((Array.Empty<string>(), "ended GoldenInvasionPlugIn")));
    }

    /// <summary>The clients show the dragons only on the map to which they come, also to somebody who comes later.</summary>
    /// <param name="draw">Which map is drawn.</param>
    /// <param name="isHere">Whether it's the map of the players.</param>
    /// <returns>The task.</returns>
    [TestCase(0, true)]
    [TestCase(1, false)]
    public async Task RedDragonAsync(int draw, bool isHere)
    {
        var plugIn = this.Register(new RedDragonInvasionPlugIn(new Scripted(draw)));
        var views = (PlayerViews)(await this.EnterAsync().ConfigureAwait(false)).ViewPlugIns;
        this.TakeMessages(views);
        await this.RunAsync(plugIn).ConfigureAwait(false);
        var message = $"GoldenCenter: [{(isHere ? "Lorencia" : "Noria")}] Invasion!";
        Assert.That(this.TakeMessages(views), Is.EqualTo(isHere ? new[] { message, "RedDragonInvasion on" } : [message]));
        var late = (PlayerViews)(await this.EnterAsync("Late").ConfigureAwait(false)).ViewPlugIns;
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this.TakeMessages(late), Is.EqualTo(isHere ? new[] { "RedDragonInvasion on" } : []));
        this.World.Clock.Advance(30 * 60 * 1000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(this.TakeMessages(views), Is.EqualTo(isHere ? new[] { "RedDragonInvasion off" } : []));
    }

    /// <summary>Older settings have another property for all maps.</summary>
    [Test]
    public void AllMaps()
    {
        var mob = new InvasionSpawnConfiguration();
        Assert.That(mob.IsSpawnOnAllMaps, Is.False);
        mob.IsSpawnOnAllMaps = true;
        Assert.That((mob.IsSpawnOnAllMaps, mob.MapStrategy), Is.EqualTo((true, SpawnMapStrategy.AllMaps)));
        mob.IsSpawnOnAllMaps = false;
        Assert.That(mob.MapStrategy, Is.EqualTo(SpawnMapStrategy.RandomMap));
    }

    /// <summary>The announced monster decides about the map of which everybody hears, and also about the only one. Without it, the first one does.</summary>
    /// <param name="type">The invasion.</param>
    /// <param name="announced">The announced monster; another one if it doesn't come.</param>
    /// <param name="isSingle">Whether all come to one map.</param>
    /// <param name="expected">Who comes.</param>
    /// <param name="name">The announced map.</param>
    /// <param name="map">The map of this monster; the other one comes to the other map.</param>
    /// <returns>The task.</returns>
    [TestCase(typeof(RedDragonInvasionPlugIn), 44, false, "2:43x1|3:44x1", "Noria")]
    [TestCase(typeof(RedDragonInvasionPlugIn), 44, false, "2:44x1|3:43x1", "Devias", 2)]
    [TestCase(typeof(WhiteWizardInvasionPlugIn), 135, false, "2:43x1|3:135x1", "Noria")]
    [TestCase(typeof(WhiteWizardInvasionPlugIn), 135, true, "3:43x1|3:135x1", "Noria")]
    [TestCase(typeof(WhiteWizardInvasionPlugIn), 136, true, "2:43x1|2:136x1", "Devias")]
    public async Task AnnouncedMonsterAsync(Type type, int announced, bool isSingle, string expected, string name, int map = 3)
    {
        var plugIn = this.Register((SimpleInvasionPlugIn)Activator.CreateInstance(type, new Scripted(0))!);
        plugIn.Configuration = new() { StartMessage = "In {mapName}.", TaskDuration = TimeSpan.FromMinutes(1), ForceSingleMap = isSingle };
        plugIn.Configuration.Mobs.Add(new() { MonsterId = 43, MapIds = [(ushort)(5 - map)] });
        plugIn.Configuration.Mobs.Add(new() { MonsterId = (ushort)announced, MapIds = [(ushort)map] });
        var views = (PlayerViews)(await this.EnterAsync().ConfigureAwait(false)).ViewPlugIns;
        this.TakeMessages(views);
        await this.RunAsync(plugIn).ConfigureAwait(false);
        Assert.That(string.Join('|', this.CountMonsters()), Is.EqualTo(expected));
        Assert.That(this.TakeMessages(views), Does.Contain($"GoldenCenter: In {name}."));
    }

    private T Register<T>(T plugIn)
        where T : SimpleInvasionPlugIn
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotKilledPlugIn>(plugIn);
        return plugIn;
    }

    private async Task StartAsync(SimpleInvasionPlugIn plugIn)
    {
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
    }

    private async Task RunAsync(SimpleInvasionPlugIn plugIn)
    {
        await this.StartAsync(plugIn).ConfigureAwait(false);
        this.World.Clock.Advance(3000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
    }

    private async Task KillAsync(short number, ICombatant killer)
        => await this.Game.Maps.SelectMany(x => x.GetObjects().OfType<Monster>()).First(x => x.Definition.Number == number)
            .TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), killer).ConfigureAwait(false);

    private string[] CountMonsters()
        => [.. this.Game.Maps.SelectMany(x => x.GetObjects().OfType<Monster>().Select(y => (Map: x.Definition.Number, y.Definition.Number)))
            .GroupBy(x => x).OrderBy(x => x.Key).Select(x => $"{x.Key.Map}:{x.Key.Number}x{x.Count()}")];

    private string[] TakeMessages(PlayerViews views)
        => [.. views.TakeLog().Where(x => x.StartsWith("Golden", StringComparison.Ordinal) || x.StartsWith("RedDragon", StringComparison.Ordinal))];

    /// <summary>Always answers the same for maps, and draws real places.</summary>
    private sealed class Scripted(int map) : RandomSourceBase
    {
        private readonly Random _places = new(5);

        public List<string> MapDraws { get; } = [];

        public override int NextInt(int min, int max)
        {
            if (max > 3)
            {
                return this._places.Next(min, max);
            }

            this.MapDraws.Add($"int {min}..{max}");
            return map;
        }

        public override double NextDouble() => this._places.NextDouble();
    }

    [Guid("0B0E2A52-5F9A-4E0B-9C07-8F52A2C1D978")]
    private sealed class Recorder : IInvasionStartedPlugIn, IInvasionEndedPlugIn
    {
        private readonly List<string> _log = [];

        public ValueTask InvasionStartedAsync(IGameContext gameContext, IPeriodicTaskPlugIn invasion, IReadOnlyCollection<GameMapDefinition> maps)
        {
            this._log.Add($"started {invasion.GetType().Name} {string.Join('+', maps.Select(x => x.Name))}");
            return default;
        }

        public ValueTask InvasionEndedAsync(IGameContext gameContext, IPeriodicTaskPlugIn invasion)
        {
            this._log.Add($"ended {invasion.GetType().Name}");
            return default;
        }

        public string Take()
        {
            var result = string.Join('|', this._log);
            this._log.Clear();
            return result;
        }
    }
}
