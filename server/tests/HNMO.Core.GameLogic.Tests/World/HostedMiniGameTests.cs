// <copyright file="HostedMiniGameTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using System.Runtime.InteropServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the course of a mini game.</summary>
[TestFixture]
internal class HostedMiniGameTests : MiniGameRunTestBase
{
    private Recorder _recorder = null!;

    /// <summary>Makes the map, and the way back.</summary>
    [SetUp]
    public void SetUpRecorder()
    {
        this._recorder = new();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IMiniGameEntranceOpenedPlugIn>(this._recorder);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IMiniGameStartedPlugIn>(this._recorder);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IMiniGameEndedPlugIn>(this._recorder);
    }

    /// <summary>A game opens, is played and ends, and everybody comes back. The last part takes at least a minute (SMS-06, SMS-07).</summary>
    /// <param name="exitSeconds">The stored time at the end.</param>
    /// <param name="firstSeconds">The time until the last 30 seconds.</param>
    [TestCase(0, 30)]
    [TestCase(180, 150)]
    public async Task CourseAsync(int exitSeconds, int firstSeconds)
    {
        var definition = this.Define(MiniGameType.BloodCastle, x => (x.EnterDuration, x.ExitDuration) = (TimeSpan.FromSeconds(130), TimeSpan.FromSeconds(exitSeconds)));
        var maps = new List<string>();
        this.Game.MiniGames.GameMapCreated += (_, map) => maps.Add($"+{map.Definition.Number}");
        this.Game.MiniGames.GameMapRemoved += (_, map) => maps.Add($"-{map.Definition.Number}");
        var (player, views, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        Assert.That((game.State, game.EnterEndsAtUtc, this.Game.MiniGames.Maps.Single()), Is.EqualTo((MiniGameState.Open, this.World.Clock.UtcNow.AddSeconds(130), game.Map)));

        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.PassAsync(10_000).ConfigureAwait(false);
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Closed));
        Assert.That(Relevant(views), Is.EqualTo(new[] { "GoldenCenter: Castle starts in 1 minutes.", "BloodCastle Closed" }));
        Assert.That(this._recorder.Take(), Is.EqualTo(new[] { "opened" }));

        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.UntilWaitingAsync(20 * Minute).ConfigureAwait(false);
        Assert.That((game.State, game.IsEventRunning), Is.EqualTo((MiniGameState.Playing, true)));
        Assert.That(this._recorder.Take(), Is.EqualTo(new[] { "started 1" }));

        await this.PassAsync(20 * Minute).ConfigureAwait(false);
        await this.UntilWaitingAsync(firstSeconds * 1000).ConfigureAwait(false);
        Assert.That((game.State, game.IsEventRunning), Is.EqualTo((MiniGameState.Ended, false)));
        Assert.That(this._recorder.Take(), Is.EqualTo(new[] { "ended  1" }));

        await this.PassAsync(firstSeconds * 1000).ConfigureAwait(false);
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        Assert.That(Relevant(views), Is.EqualTo(new[] { "BloodCastle Ended" }));
        Assert.That(player.CurrentMap, Is.SameAs(game.Map));
        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.UntilAsync(() => maps.Count == 2).ConfigureAwait(false);
        Assert.That(maps, Is.EqualTo(new[] { "+11", "-11" }));
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((game.State, player.CurrentMiniGame, player.CurrentMap?.Definition), Is.EqualTo((MiniGameState.Disposed, (MiniGameContext?)null, this.World.SecondMap.Definition)));
        Assert.That((this.Game.MiniGames.Maps.Count, player.Position), Is.EqualTo((0, new Point(20, 30))));
        Assert.That(this._recorder.Take(), Is.Empty);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>With too few players a game ends at once. They get the fee back, and no plug-in hears of it (SMS-05).</summary>
    [Test]
    public async Task TooFewPlayersAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 2_000_000;
        var definition = this.Define(MiniGameType.ChaosCastle, x => (x.EntranceFee, x.GameLevel) = (250_000, 4));
        var (player, views, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        var money = player.Money;
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilAsync(() => player.CurrentMiniGame is null).ConfigureAwait(false);
        Assert.That(player.Money - money, Is.EqualTo(250_000));
        Assert.That(this.World.Logger.Messages, Has.None.Contains("can't get the fee"));
        Assert.That(Relevant(views), Is.EqualTo(new[] { "GoldenCenter: The event needs at least 2 players and doesn't start." }));
        Assert.That(this._recorder.Take(), Is.EqualTo(new[] { "opened" }));

        // The game is left before the client is told of the other map. Only then the client can be ready.
        await this.UntilAsync(() =>
        {
            _ = player.ClientReadyAfterMapChangeAsync().AsTask();
            return player.CurrentMap is { } map && map != game.Map;
        }).ConfigureAwait(false);
        Assert.That((game.State, player.CurrentMiniGame, player.CurrentMap?.Definition), Is.EqualTo((MiniGameState.Disposed, (MiniGameContext?)null, this.World.SecondMap.Definition)));
    }

    /// <summary>Whoever has too much money doesn't get the fee back. It's logged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullPurseAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 1000;
        var (player, _, _) = await this.JoinAsync(this.Define(MiniGameType.ChaosCastle, x => x.EntranceFee = 2000)).ConfigureAwait(false);
        var money = player.Money;
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilAsync(() => this.World.Logger.Messages.Any(x => x.Contains("can't get the fee", StringComparison.Ordinal))).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(money));
    }

    /// <summary>The last minute is announced, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LastMinuteAsync()
    {
        var definition = this.Define(MiniGameType.DevilSquare, x => x.EnterDuration = TimeSpan.FromMinutes(2));
        var player = await this.EnterAsync().ConfigureAwait(false);
        var game = (await this.Game.MiniGames.GetOrCreateAsync(definition, player).ConfigureAwait(false))!;
        await game.TryEnterAsync(player).ConfigureAwait(false);
        await this.UntilWaitingAsync(Minute).ConfigureAwait(false);
        var views = (PlayerViews)player.ViewPlugIns;
        views.TakeLog();
        this.World.Clock.Advance(Minute);
        await this.UntilWaitingAsync(Minute).ConfigureAwait(false);
        var expected = string.Format(System.Globalization.CultureInfo.InvariantCulture, PlayerMessage.MiniGameStartsInMinutesFormat, "Castle", 1);
        await this.UntilAsync(() => views.Lines.Contains("GoldenCenter: " + expected)).ConfigureAwait(false);
    }

    /// <summary>When a game is taken away while it runs, its waves don't go on.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WavesEndWithTheGameAsync()
    {
        var definition = this.Define(MiniGameType.DevilSquare);
        definition.SpawnWaves.Add(Wave(1, 7, 9));
        var (_, _, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.UntilWaitingAsync(7 * Minute).ConfigureAwait(false);
        await game.DisposeAsync().ConfigureAwait(false);
        await this.UntilAsync(() => !this.World.Clock.IsWaiting(7 * Minute)).ConfigureAwait(false);
    }

    /// <summary>A game which ends while a wave comes waits for it, so that no monster of the wave stays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EndDuringWaveAsync()
    {
        this.Spawn(1, SpawnTrigger.OnceAtWaveStart, 1);
        this.Spawn(2, SpawnTrigger.OnceAtWaveStart, 1);
        var definition = this.Define(MiniGameType.DevilSquare);
        definition.SpawnWaves.Add(Wave(1, 5, 14));
        var (_, _, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        this._recorder.Take();
        var hanging = new TaskCompletionSource();
        game.Map.ObjectAdded += _ => new(hanging.Task);
        await this.PassAsync(5 * Minute).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 1).ConfigureAwait(false);
        game.FinishEvent();
        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(this._recorder.Take(), Is.Empty);
        hanging.SetResult();
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        Assert.That(Numbers(game), Is.Empty);
        Assert.That(this._recorder.Take(), Has.Length.EqualTo(1));
    }

    /// <summary>A higher stored number of players counts, too, and nobody gets money back without a fee.</summary>
    [Test]
    public async Task StoredMinimumAsync()
    {
        var definition = this.Define(MiniGameType.BloodCastle, x => x.MinimumPlayerCount = 3);
        var (player, views, _) = await this.JoinAsync(definition).ConfigureAwait(false);
        var money = player.Money;
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilAsync(() => this.Game.MiniGames.Maps.Count == 0).ConfigureAwait(false);
        Assert.That(Relevant(views), Is.EqualTo(new[] { "GoldenCenter: The event needs at least 3 players and doesn't start." }));
        Assert.That(player.Money, Is.EqualTo(money));
    }

    /// <summary>A game for everybody doesn't announce its time itself.</summary>
    [Test]
    public async Task SharedGameAsync()
    {
        var definition = this.Define(MiniGameType.DevilSquare, x => (x.MapCreationPolicy, x.EnterDuration) = (MiniGameMapCreationPolicy.Shared, TimeSpan.FromMinutes(2)));
        var (_, views, _) = await this.JoinAsync(definition).ConfigureAwait(false);
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        Assert.That(Relevant(views), Is.EqualTo(new[] { "DevilSquare Closed" }));
    }

    /// <summary>The shortest time to enter and to play is 30 seconds.</summary>
    [Test]
    public async Task ShortestTimesAsync()
    {
        var definition = this.Define(MiniGameType.BloodCastle, x => (x.EnterDuration, x.GameDuration) = (TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1)));
        var (_, _, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        Assert.That((game.MissingKills, game.NecessaryKills), Is.EqualTo((0, 0)));
        Assert.That(game.EnterEndsAtUtc, Is.EqualTo(this.World.Clock.UtcNow.AddSeconds(30)));
        foreach (var state in new[] { MiniGameState.Closed, MiniGameState.Playing, MiniGameState.Ended })
        {
            await this.PassAsync(30_000).ConfigureAwait(false);
            await this.UntilAsync(() => game.State == state).ConfigureAwait(false);
        }
    }

    /// <summary>The waiting before the game can be skipped as a whole, but nothing afterwards.</summary>
    [Test]
    public async Task SkipAsync()
    {
        var (_, _, game) = await this.JoinAsync(this.Define(MiniGameType.BloodCastle, x => x.EnterDuration = TimeSpan.FromMinutes(5))).ConfigureAwait(false);
        await this.UntilWaitingAsync(Minute).ConfigureAwait(false);
        game.SkipCurrentWait();
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        await this.UntilAsync(() => !this.World.Clock.IsWaiting(Minute)).ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Closed));
        game.SkipCurrentWait();
        await this.UntilWaitingAsync(20 * Minute).ConfigureAwait(false);
        game.SkipCurrentWait();
        await this.UntilAsync(() => game.State == MiniGameState.Playing).ConfigureAwait(false);
        Assert.That(game.State, Is.EqualTo(MiniGameState.Playing));
    }

    /// <summary>A game ends early when the last player has left, or when somebody ends it.</summary>
    /// <param name="isLeaving">Whether the player leaves.</param>
    [Test]
    public async Task EarlyEndAsync([Values] bool isLeaving)
    {
        var (player, _, game) = await this.PlayAsync(this.Define(MiniGameType.BloodCastle)).ConfigureAwait(false);
        if (isLeaving)
        {
            Assert.That(await player.WarpToAsync(this.World.SecondMap.Definition.ExitGates.Single()).ConfigureAwait(false), Is.True);
        }
        else
        {
            game.FinishEvent();
        }

        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        Assert.That(this._recorder.Take()[^1], Is.EqualTo(isLeaving ? "ended  0" : "ended  1"));
    }

    /// <summary>Monsters come at the beginning and with their wave. At the end those of the event disappear.</summary>
    [Test]
    public async Task MonstersAsync()
    {
        this.Spawn(1, SpawnTrigger.Automatic);
        this.Spawn(2, SpawnTrigger.OnceAtEventStart);
        this.Spawn(3, SpawnTrigger.AutomaticDuringEvent);
        this.Spawn(4, SpawnTrigger.OnceAtWaveStart, 1);
        this.Spawn(5, SpawnTrigger.AutomaticDuringWave, 1);
        this.Spawn(6, SpawnTrigger.AutomaticDuringWave, 2);
        this.Spawn(7, SpawnTrigger.ManuallyForEvent);
        this.Spawn(8, SpawnTrigger.OnceAtWaveStart, 2);
        var definition = this.Define(MiniGameType.DevilSquare);
        definition.SpawnWaves.Add(Wave(1, 0, 7));
        definition.SpawnWaves.Add(Wave(2, 5, 14));
        var (_, views, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        Assert.That(Numbers(game), Is.EqualTo(new[] { 1 }));
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 5).ConfigureAwait(false);
        Assert.That(Numbers(game), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
        Assert.That((game.IsSpawnWaveActive(1), game.IsSpawnWaveActive(2)), Is.EqualTo((true, false)));

        await this.PassAsync(5 * Minute).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 7).ConfigureAwait(false);
        Assert.That(Numbers(game), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 8 }));
        Assert.That((game.IsSpawnWaveActive(1), game.IsSpawnWaveActive(2)), Is.EqualTo((true, true)));
        await this.PassAsync(2 * Minute).ConfigureAwait(false);
        await this.UntilAsync(() => !game.IsSpawnWaveActive(1)).ConfigureAwait(false);
        Assert.That(Relevant(views).Where(x => x.Contains("Wave", StringComparison.Ordinal)), Is.EqualTo(new[] { "GoldenCenter: Wave 1", "GoldenCenter: Wave 2" }));

        game.FinishEvent();
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        Assert.That((Numbers(game), game.IsSpawnWaveActive(2)), Is.EqualTo((new[] { 1 }, false)));
    }

    /// <summary>One monster of the data which can't be made doesn't stop the others, neither at the start nor in a wave.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BrokenMonsterAsync()
    {
        this.Spawn(1, SpawnTrigger.OnceAtEventStart, 0, 3);
        this.Spawn(2, SpawnTrigger.OnceAtEventStart);
        this.Spawn(3, SpawnTrigger.OnceAtWaveStart, 1, 3);
        this.Spawn(4, SpawnTrigger.OnceAtWaveStart, 1);
        foreach (var broken in this.EventMap.MonsterSpawns.Select(x => x.MonsterDefinition!).Where(x => x.Number is 1 or 3))
        {
            broken.Attributes.Clear();
        }

        var definition = this.Define(MiniGameType.DevilSquare);
        definition.SpawnWaves.Add(Wave(1, 0, 7));
        var (_, _, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Contains(4)).ConfigureAwait(false);
        Assert.That(Numbers(game), Is.EqualTo(new[] { 2, 4 }));
        Assert.That(this.World.Logger.Messages, Has.Some.StartsWith("Monster 1 can't come to map 11").And.Some.StartsWith("Monster 3 can't come to map 11"));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>A monster of the event comes back as long as the event goes on; one which comes once doesn't.</summary>
    [Test]
    public async Task ReturnAsync()
    {
        this.Spawn(2, SpawnTrigger.OnceAtEventStart);
        this.Spawn(3, SpawnTrigger.AutomaticDuringEvent);
        this.Spawn(5, SpawnTrigger.AutomaticDuringWave, 1);
        var definition = this.Define(MiniGameType.DevilSquare);
        definition.SpawnWaves.Add(Wave(1, 0, 2));
        var (player, _, game) = await this.PlayAsync(definition).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 3).ConfigureAwait(false);
        foreach (var monster in game.Map.GetObjects().OfType<Monster>().ToList())
        {
            await KillAsync(monster, player).ConfigureAwait(false);
        }

        await this.UntilWaitingAsync(5_000).ConfigureAwait(false);
        await this.PassAsync(5_000).ConfigureAwait(false);
        await this.UntilAsync(() => Alive(game).Length == 2).ConfigureAwait(false);
        Assert.That(Alive(game), Is.EqualTo(new[] { 3, 5 }));

        // The wave ends before the monster could come back.
        this.World.Clock.Advance(2 * Minute - 5_000 - 1_000);
        await KillAsync(game.Map.GetObjects().OfType<Monster>().Single(x => x.Definition.Number == 5), player).ConfigureAwait(false);
        await this.UntilWaitingAsync(5_000).ConfigureAwait(false);
        this.World.Clock.Advance(1_000);
        await this.UntilAsync(() => !game.IsSpawnWaveActive(1)).ConfigureAwait(false);
        this.World.Clock.Advance(4_000);
        await this.UntilAsync(() => Numbers(game).Length == 1).ConfigureAwait(false);
        Assert.That(Alive(game), Is.EqualTo(new[] { 3 }));
    }

    /// <summary>The changes come one after the other, with their message, terrain and monsters. Who comes back sees the terrain as it is.</summary>
    [Test]
    public async Task ChangesAsync()
    {
        this.Spawn(2, SpawnTrigger.OnceAtEventStart, quantity: 3);
        var gate = Npc(131);
        gate.ObjectKind = NpcObjectKind.Destructible;
        var definition = this.Define(MiniGameType.BloodCastle);
        definition.ChangeEvents.Add(Change(1, 2, KillTarget.AnyMonster, Terrain(TerrainAttributeType.NoGround, false, 13, true), Terrain(TerrainAttributeType.NoGround, false, 15, true), Terrain(TerrainAttributeType.Blocked, true, 17, false)));
        definition.ChangeEvents.Add(Change(0, 0, KillTarget.AnyObject, Terrain(TerrainAttributeType.NoGround, true, 13, true)));
        definition.ChangeEvents.Single(x => x.Index == 1).SpawnArea = new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = gate, X1 = 90, X2 = 90, Y1 = 90, Y2 = 90, Quantity = 1, SpawnTrigger = SpawnTrigger.ManuallyForEvent };
        definition.ChangeEvents.Add(Change(2, 1, KillTarget.Specific));
        definition.ChangeEvents.Single(x => x.Index == 2).TargetDefinition = gate;
        var (player, views, game) = await this.PlayAsync(definition).ConfigureAwait(false);
        await this.UntilAsync(() => Numbers(game).Length == 3).ConfigureAwait(false);
        Assert.That(Relevant(views).Where(x => !x.StartsWith("Blood", StringComparison.Ordinal)), Is.EqualTo(new[] { "GoldenCenter: Change 0", "+NoGround (13, 1, 14, 2)" }));
        Assert.That((game.Map.Terrain.WalkMap[13, 1], game.Map.Terrain.WalkMap[14, 2], game.Map.Terrain.WalkMap[15, 2]), Is.EqualTo((false, false, true)));
        Assert.That((game.NextChange?.Index, game.MissingKills), Is.EqualTo(((int?)1, 2)));

        var monsters = game.Map.GetObjects().OfType<Monster>().ToList();
        await KillAsync(monsters[0], player).ConfigureAwait(false);
        await this.UntilAsync(() => game.MissingKills == 1).ConfigureAwait(false);
        await KillAsync(monsters[1], player).ConfigureAwait(false);
        await this.UntilAsync(() => game.Map.GetObjects().OfType<Destructible>().Any()).ConfigureAwait(false);
        Assert.That(Relevant(views), Is.EqualTo(new[] { "GoldenCenter: Change 1", "-NoGround (13, 1, 14, 2) (15, 1, 16, 2)" }));
        Assert.That((game.Map.Terrain.WalkMap[13, 1], game.Map.Terrain.WalkMap[17, 1]), Is.EqualTo((true, false)));

        await KillAsync(monsters[2], player).ConfigureAwait(false);
        Assert.That((game.NextChange?.Index, game.MissingKills), Is.EqualTo(((int?)2, 1)));
        await KillAsync(game.Map.GetObjects().OfType<Destructible>().Single(), player).ConfigureAwait(false);
        await this.UntilAsync(() => game.NextChange is null).ConfigureAwait(false);
        Assert.That(Relevant(views), Is.EqualTo(new[] { "GoldenCenter: Change 2" }));

        var character = player.SelectedCharacter!;
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(game.State, Is.Not.EqualTo(MiniGameState.Disposed));
        Assert.That(character.CurrentMap, Is.SameAs(this.World.SecondMap.Definition));
    }

    /// <summary>Who has lost the connection comes back to the same place, once, as long as the game goes on.</summary>
    [Test]
    public async Task RejoinAsync()
    {
        var definition = this.Define(MiniGameType.BloodCastle);
        definition.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
        definition.ChangeEvents.Add(Change(0, 0, KillTarget.AnyObject, Terrain(TerrainAttributeType.NoGround, true, 13, true), Terrain(TerrainAttributeType.NoGround, false, 13, true)));
        var (player, _, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        var (_, _, sameGame) = await this.JoinAsync(definition).ConfigureAwait(false);
        Assert.That(sameGame, Is.SameAs(game));
        await this.BeginAsync(game).ConfigureAwait(false);
        var (character, place) = (player.SelectedCharacter!, player.Position);
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That((game.PlayerCount, game.State, character.CurrentMap), Is.EqualTo((1, MiniGameState.Playing, this.World.SecondMap.Definition)));

        var (second, views) = await this.EnterWithAsync(character).ConfigureAwait(false);
        Assert.That((second.CurrentMiniGame, second.CurrentMap, second.Position, game.PlayerCount), Is.EqualTo((game, game.Map, place, 2)));
        await this.UntilAsync(() => views.Count(x => x.Contains("NoGround", StringComparison.Ordinal)) == 2).ConfigureAwait(false);
        Assert.That(views.Where(x => x.Contains("NoGround", StringComparison.Ordinal)), Is.EqualTo(new[] { "+NoGround (13, 1, 14, 2)", "-NoGround (13, 1, 14, 2)" }));

        await second.WarpToAsync(this.World.SecondMap.Definition.ExitGates.Single()).ConfigureAwait(false);
        await second.DisconnectAsync().ConfigureAwait(false);
        var (third, _) = await this.EnterWithAsync(character).ConfigureAwait(false);
        Assert.That((third.CurrentMiniGame, third.SelectedCharacter!.CurrentMap), Is.EqualTo(((MiniGameContext?)null, this.World.SecondMap.Definition)));
    }

    /// <summary>The place isn't kept for whoever has lost the connection.</summary>
    [TestCase(2, false)]
    [TestCase(3, true)]
    public async Task RejoinFullGameAsync(int maximum, bool isBack)
    {
        var definition = this.Define(MiniGameType.BloodCastle);
        (definition.MapCreationPolicy, definition.MaximumPlayerCount) = (MiniGameMapCreationPolicy.Shared, maximum);
        var (player, _, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        await this.JoinAsync(definition).ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        await player.DisconnectAsync().ConfigureAwait(false);
        await this.JoinAsync(definition).ConfigureAwait(false);
        var (second, _) = await this.EnterWithAsync(character).ConfigureAwait(false);
        Assert.That((second.CurrentMiniGame, game.PlayerCount), Is.EqualTo((isBack ? game : null, isBack ? 3 : 2)));
    }

    /// <summary>After the end of the game nobody comes back to it.</summary>
    [Test]
    public async Task NoRejoinAfterTheEndAsync()
    {
        var (player, _, game) = await this.PlayAsync(this.Define(MiniGameType.BloodCastle)).ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        await player.DisconnectAsync().ConfigureAwait(false);
        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        var (second, _) = await this.EnterWithAsync(character).ConfigureAwait(false);
        Assert.That((second.CurrentMiniGame, game.PlayerCount), Is.EqualTo(((MiniGameContext?)null, 0)));
    }

    /// <summary>There is one game for each key. An ended one isn't found any more, and a new one takes its place.</summary>
    [Test]
    public async Task ManagerAsync()
    {
        var shared = this.Define(MiniGameType.BloodCastle, x => x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared);
        var own = this.Define(MiniGameType.DevilSquare);
        var player = await this.EnterAsync().ConfigureAwait(false);
        var games = this.Game.MiniGames;
        Assert.That(games.TryGetRunningMiniGame(shared, player), Is.Null);
        var first = await games.GetOrCreateAsync(shared, player).ConfigureAwait(false);
        var second = await games.GetOrCreateAsync(own, player).ConfigureAwait(false);
        Assert.That((games.TryGetRunningMiniGame(shared, null), games.TryGetRunningMiniGame(own, player), games.TryGetRunningMiniGame(own, null)), Is.EqualTo((first, second, (MiniGameContext?)null)));
        Assert.That(await games.GetOrCreateAsync(shared, player).ConfigureAwait(false), Is.SameAs(first));
        Assert.That((games.GetRunningMiniGames(MiniGameType.BloodCastle).Single(), games.GetRunningMiniGames(MiniGameType.Kanturu).Count, games.Maps.Count), Is.EqualTo((first, 0, 2)));
        Assert.That(await games.TryRejoinAsync(player).ConfigureAwait(false), Is.False);

        await first!.DisposeAsync().ConfigureAwait(false);
        Assert.That((games.TryGetRunningMiniGame(shared, null), games.Maps.Count), Is.EqualTo(((MiniGameContext?)null, 1)));
        var third = await games.GetOrCreateAsync(shared, player).ConfigureAwait(false);
        Assert.That(third, Is.Not.SameAs(first));
        await games.RemoveAsync(first).ConfigureAwait(false);
        Assert.That(games.TryGetRunningMiniGame(shared, null), Is.SameAs(third));

        shared.Entrance = null;
        Assert.That(await games.GetOrCreateAsync(shared, player).ConfigureAwait(false), Is.Null);
        await this.Game.DisposeAsync().AsTask().WaitAsync(Limit).ConfigureAwait(false);
        Assert.That((third!.State, second!.State, games.Maps.Count), Is.EqualTo((MiniGameState.Disposed, MiniGameState.Disposed, 0)));
        Assert.That(await games.GetOrCreateAsync(own, player).ConfigureAwait(false), Is.Null);
    }

    /// <summary>The owner of a game is the player or the leader of the party.</summary>
    [Test]
    public async Task KeyAsync()
    {
        var definition = this.Define(MiniGameType.Doppelganger, x => (x.GameLevel, x.MapCreationPolicy) = (3, MiniGameMapCreationPolicy.OnePerParty));
        var player = await this.EnterAsync().ConfigureAwait(false);
        Assert.That(MiniGameMapKey.Create(definition, player), Is.EqualTo(new MiniGameMapKey(11, 3, "Tester")));
        Assert.That(MiniGameMapKey.Create(definition, null), Is.Null);
        definition.MapCreationPolicy = MiniGameMapCreationPolicy.OnePerPlayer;
        Assert.That(MiniGameMapKey.Create(definition, player), Is.EqualTo(new MiniGameMapKey(11, 3, "Tester")));
        Assert.That(MiniGameMapKey.Create(definition, null), Is.Null);
        definition.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
        Assert.That(MiniGameMapKey.Create(definition, null), Is.EqualTo(new MiniGameMapKey(11, 3, string.Empty)));
    }

    private static int[] Alive(MiniGameContext game) => [.. game.Map.GetObjects().OfType<AttackableNpcBase>().Where(x => x.IsAlive).Select(x => (int)x.Definition.Number).Order()];

    private static string[] Relevant(PlayerViews views)
        => [.. views.TakeLog().Where(x => x.StartsWith("Golden", StringComparison.Ordinal) || x.Contains("NoGround", StringComparison.Ordinal) || x.Contains("Blocked", StringComparison.Ordinal) || Enum.GetNames<MiniGameType>().Any(type => x.StartsWith(type, StringComparison.Ordinal)))];

    private static Model.MiniGameSpawnWave Wave(byte number, int start, int end)
        => new() { Id = Guid.NewGuid(), WaveNumber = number, Message = $"Wave {number}", StartTime = TimeSpan.FromMinutes(start), EndTime = TimeSpan.FromMinutes(end) };

    private static Model.MiniGameTerrainChange Terrain(TerrainAttributeType attribute, bool isSet, byte x, bool isShown)
        => new() { Id = Guid.NewGuid(), TerrainAttribute = attribute, SetTerrainAttribute = isSet, IsClientUpdateRequired = isShown, StartX = x, EndX = (byte)(x + 1), StartY = 1, EndY = 2 };

    private static Model.MiniGameChangeEvent Change(int index, short kills, KillTarget target, params Model.MiniGameTerrainChange[] terrain)
    {
        var result = new Model.MiniGameChangeEvent { Id = Guid.NewGuid(), Index = index, NumberOfKills = kills, Target = target, Message = $"Change {index}" };
        terrain.ToList().ForEach(result.TerrainChanges.Add);
        return result;
    }

    private async Task<(Player Player, IReadOnlyList<string> Log)> EnterWithAsync(Character character)
    {
        var views = new PlayerViews();
        var player = new Player(this.Game, views);
        views.Player = player;
        Assert.That(this.Game.TryAddPlayer(player), Is.True);
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await player.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "login" };
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        return (player, views.TakeLog());
    }

    [Guid("CF720568-9342-4745-B710-E1C3813C661D")]
    private sealed class Recorder : IMiniGameEntranceOpenedPlugIn, IMiniGameStartedPlugIn, IMiniGameEndedPlugIn
    {
        private readonly List<string> _log = [];

        public string[] Take()
        {
            lock (this._log)
            {
                string[] result = [.. this._log];
                this._log.Clear();
                return result;
            }
        }

        public ValueTask MiniGameEntranceOpenedAsync(MiniGameContext miniGame) => this.Add("opened");

        public ValueTask MiniGameStartedAsync(MiniGameContext miniGame, IReadOnlyCollection<Player> players) => this.Add($"started {players.Count}");

        public ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers) => this.Add($"ended {winner} {finishers.Count}");

        private ValueTask Add(string text)
        {
            lock (this._log)
            {
                this._log.Add(text);
            }

            return default;
        }
    }
}
