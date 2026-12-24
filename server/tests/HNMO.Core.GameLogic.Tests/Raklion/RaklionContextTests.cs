// <copyright file="RaklionContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Raklion;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the course of the event in the hatchery of Raklion.</summary>
[TestFixture]
internal class RaklionContextTests : RaklionTestBase
{
    /// <summary>SMS-26: from the eggs to Selupan, and until the hatchery is closed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BeginAsync()
    {
        this.AddSpawns();
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That(RaklionPlugIn.GetContext(this.Game), Is.Null);
        var (player, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Count(Egg), this.Count(Selupan), this.Event.CanEnterHatchery), Is.EqualTo((RaklionState.Idle, 15, 0, true)));
        views.TakeLog();

        await this.KillEggsAsync(9, player).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(RaklionState.Idle));
        await this.KillEggsAsync(1, player).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Count(Egg)), Is.EqualTo((RaklionState.Notify1, 5)));
        await this.KillEggsAsync(5, player).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.SelupanState, this.Event.RemainingTime.TotalSeconds), Is.EqualTo((RaklionState.Standby, SelupanState.Standby, 5)));
        await this.UpdateAsync(4.9).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Count(Selupan)), Is.EqualTo((RaklionState.Standby, 0)));
        await this.UpdateAsync(0.1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Count(Selupan), this.Event.RemainingTime.TotalMinutes, this.Event.CanEnterHatchery), Is.EqualTo((RaklionState.Ready, 1, 5, true)));
        await this.UpdateAsync(299.9).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(RaklionState.Ready));
        await this.UpdateAsync(0.1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.CanEnterHatchery, this.Event.RemainingTime), Is.EqualTo((RaklionState.StartBattle, false, TimeSpan.Zero)));

        Assert.That(
            Take(views).Where(x => !x.StartsWith("selupan P", StringComparison.Ordinal)),
            Is.EqualTo(new[]
            {
                "raklion Notify1", "raklion Standby", "selupan Standby", "raklion Notify2", "raklion Ready",
                Text(PlayerMessage.RaklionSelupanAppeared, 5), "raklion StartBattle", Text(PlayerMessage.RaklionHatcheryClosed),
            }));
    }

    /// <summary>SMS-27: after the death of Selupan the players have to go after 5 minutes, and 12 hours later there are new eggs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WinAsync()
    {
        this.AddSpawns(1);
        var (player, views) = await this.StartAsync().ConfigureAwait(false);
        await this.Event.UpdateAsync().ConfigureAwait(false);
        await this.GameSummonAsync().ConfigureAwait(false);
        Assert.That(this.Count(Summoned), Is.EqualTo(2));
        views.TakeLog();
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.SelupanState, this.Event.CanEnterHatchery, this.Event.RemainingTime.TotalHours), Is.EqualTo((RaklionState.End, SelupanState.Dead, false, 12)));
        Assert.That((this.Count(Summoned), this.Event.IsEventRunning), Is.EqualTo((0, false)));
        var time = RaklionContext.GetText(TimeSpan.FromHours(12));
        Assert.That(Take(views), Is.EqualTo(new[] { "raklion Notify3", "selupan Dead", "raklion won True", "raklion End", Text(PlayerMessage.RaklionSelupanDefeated, "Tester", time) }));

        await this.UpdateAsync(299).ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition, Is.SameAs(this.EventMap));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.Null);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap!.Definition.Number, player.Position.X, player.Position.Y), Is.EqualTo((57, 20, 30)));
        views.TakeLog();
        await this.UpdateAsync((12 * 3600) - 301).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Count(Egg)), Is.EqualTo((RaklionState.End, 0)));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.SelupanState, this.Count(Egg), this.Event.CanEnterHatchery), Is.EqualTo((RaklionState.Idle, SelupanState.None, 1, true)));
        Assert.That(Take(views), Is.EqualTo(new[] { "selupan None", "raklion Idle", Text(PlayerMessage.RaklionHatcheryOpened) }));
    }

    /// <summary>When Selupan dies before the hatchery is closed, the event ends, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WinEarlyAsync()
    {
        this.AddSpawns(1);
        var (player, _) = await this.StartAsync(false).ConfigureAwait(false);
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(RaklionState.End));
    }

    /// <summary>When nobody is left after the hatchery is closed, the fight is lost. Before that others can still come.</summary>
    /// <param name="leaves">Whether the player leaves; else it dies.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task LoseAsync(bool leaves)
    {
        this.AddSpawns(1);
        var (player, _) = await this.StartAsync(false).ConfigureAwait(false);
        var (other, views) = await this.ComeAsync("Other").ConfigureAwait(false);
        await this.LeaveAsync(other, true).ConfigureAwait(false);
        await this.GameSummonAsync().ConfigureAwait(false);
        await this.LeaveAsync(player, leaves).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(RaklionState.Ready));
        views.TakeLog();
        await this.UpdateAsync(300).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.SelupanState, this.Event.RemainingTime.TotalHours), Is.EqualTo((RaklionState.End, SelupanState.None, 12)));
        Assert.That((this.Count(Selupan), this.Count(Summoned)), Is.EqualTo((0, 0)));
        Assert.That(Take(views), Is.EqualTo(new[]
        {
            "raklion StartBattle", Text(PlayerMessage.RaklionHatcheryClosed), "raklion AllUserDie", "raklion Notify4", "selupan None", "raklion won False", "raklion End",
            Text(PlayerMessage.RaklionBattleFailed, RaklionContext.GetText(TimeSpan.FromHours(12))),
        }));
    }

    /// <summary>ELT-35: nobody can enter while the players fight, and until the next eggs are there.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GateAsync()
    {
        this.AddSpawns(1);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IWarpGateEnteringPlugIn>(this.PlugIn);
        var visitor = await this.EnterAsync("Visitor").ConfigureAwait(false);
        var views = (PlayerViews)visitor.ViewPlugIns;
        Assert.That(await this.IsCancelledAsync(visitor, this.EventMap).ConfigureAwait(false), Is.False);
        var (player, _) = await this.StartAsync(false).ConfigureAwait(false);
        Assert.That(await this.IsCancelledAsync(visitor, this.EventMap).ConfigureAwait(false), Is.False);
        await this.UpdateAsync(300).ConfigureAwait(false);
        views.TakeLog();
        Assert.That(await this.IsCancelledAsync(visitor, this.World.SecondMap.Definition).ConfigureAwait(false), Is.False);
        await new WarpAction().WarpToAsync(visitor, new Model.WarpInfo { Id = Guid.NewGuid(), Gate = this.Gate(this.EventMap) }).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { Text(PlayerMessage.RaklionHatcheryIsClosed) }));
        Assert.That(visitor.CurrentMap, Is.Not.Null);
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        await this.UpdateAsync(3600).ConfigureAwait(false);
        views.TakeLog();
        Assert.That(await this.IsCancelledAsync(visitor, this.EventMap).ConfigureAwait(false), Is.True);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { Text(PlayerMessage.RaklionHatcheryOpensIn, RaklionContext.GetText(TimeSpan.FromHours(11))) }));
        var args = new WarpGateEnteringArgs(visitor, this.Gate(this.EventMap)) { Cancel = true };
        await this.PlugIn.WarpGateEnteringAsync(args).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.Empty);
        await this.UpdateAsync(11 * 3600).ConfigureAwait(false);
        Assert.That(await this.IsCancelledAsync(visitor, this.EventMap).ConfigureAwait(false), Is.False);
    }

    /// <summary>Whoever comes sees how far it is. Only the two maps hear of it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ListenersAsync()
    {
        this.AddSpawns(1);
        var stranger = await this.EnterAsync("Stranger").ConfigureAwait(false);
        var (player, _) = await this.StartAsync().ConfigureAwait(false);
        Assert.That(((PlayerViews)stranger.ViewPlugIns).TakeLog().Where(x => x.Contains("raklion", StringComparison.OrdinalIgnoreCase)), Is.Empty);
        await stranger.WarpToAsync(this.Gate(this.World.SecondMap.Definition)).ConfigureAwait(false);
        await stranger.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(Take((PlayerViews)stranger.ViewPlugIns), Is.EqualTo(new[] { "raklion now StartBattle" }));
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        Assert.That(Take((PlayerViews)stranger.ViewPlugIns), Does.Contain("raklion End"));
    }

    /// <summary>The game itself lets the event go on, but not in the classic realm.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="isThere">Whether the event is there.</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.SeasonSix, true)]
    [TestCase(RealmKind.Classic, false)]
    public async Task RealmAsync(RealmKind realm, bool isThere)
    {
        this.AddSpawns(3);
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(this.PlugIn);
        this.Game = this.Create(realm: realm);
        this.Game.ResumePeriodicTasks();
        var map = await this.Game.GetMapAsync(this.EventMap).ConfigureAwait(false);
        await this.PassAsync(3000, 6).ConfigureAwait(false);
        Assert.That((RaklionPlugIn.GetContext(this.Game) is not null, map!.GetObjects().Count), Is.EqualTo((isThere, isThere ? 3 : 0)));
    }

    /// <summary>Without eggs in the configuration nothing happens.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithoutEggsAsync()
    {
        await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        await this.UpdateAsync(1000).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(RaklionState.Idle));
    }

    /// <summary>Each wave belongs to its states.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WavesAsync()
    {
        this.AddSpawns(1);
        await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That(this.Waves(), Is.EqualTo(new[] { 1 }));
        await this.KillEggsAsync(1, (await this.Game.GetPlayersAsync().ConfigureAwait(false))[0]).ConfigureAwait(false);
        Assert.That(this.Waves(), Is.Empty);
        await this.UpdateAsync(5).ConfigureAwait(false);
        Assert.That(this.Waves(), Is.EqualTo(new[] { 2, 3 }));
        await this.UpdateAsync(300).ConfigureAwait(false);
        Assert.That(this.Waves(), Is.EqualTo(new[] { 2, 3 }));
    }

    private static string Text(string message, params object[] values) => $"BlueNormal: {string.Format(System.Globalization.CultureInfo.InvariantCulture, message, values)}";

    private static string[] Take(PlayerViews views)
        => [.. views.TakeLog().Where(x => (x.StartsWith("raklion", StringComparison.Ordinal) || x.StartsWith("selupan", StringComparison.Ordinal) || x.StartsWith("Blue", StringComparison.Ordinal)) && !x.StartsWith("selupan uses", StringComparison.Ordinal))];

    private int[] Waves() => [.. Enumerable.Range(0, 5).Where(x => this.Event.IsSpawnWaveActive((byte)x))];

    private ExitGate Gate(GameMapDefinition map) => new Model.ExitGate { Id = Guid.NewGuid(), Map = map, X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 };

    private async Task<bool> IsCancelledAsync(Player player, GameMapDefinition map)
    {
        var args = new WarpGateEnteringArgs(player, this.Gate(map));
        await this.PlugIn.WarpGateEnteringAsync(args).ConfigureAwait(false);
        return args.Cancel;
    }

    private async Task LeaveAsync(Player player, bool leaves)
    {
        if (!leaves)
        {
            await player.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), (ICombatant)this.Get(Selupan).Single()).ConfigureAwait(false);
            Assert.That(player.IsAlive, Is.False);
            return;
        }

        await player.WarpToAsync(this.Gate(this.World.SecondMap.Definition)).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
    }

    /// <summary>Lets the monsters come which Selupan calls.</summary>
    private async Task GameSummonAsync()
        => await this.Game.MapInitializer.InitializeNpcsOnWaveStartAsync((await this.Game.GetMapAsync(this.EventMap).ConfigureAwait(false))!, this.Event, 3).ConfigureAwait(false);

    private AttackableNpcBase[] Get(short number)
        => [.. this.Game.Maps.Single(x => x.Definition == this.EventMap).GetObjects().OfType<AttackableNpcBase>().Where(x => x.IsAlive && x.Definition.Number == number)];

    private int Count(short number) => this.Get(number).Length;

    private async Task KillEggsAsync(int count, Player player)
    {
        foreach (var egg in this.Get(Egg).Take(count))
        {
            await KillAsync(egg, player).ConfigureAwait(false);
        }
    }

    /// <summary>Lets a player come and destroy the eggs, and Selupan appear.</summary>
    private async Task<(Player Player, PlayerViews Views)> StartAsync(bool isClosed = true)
    {
        var result = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        await this.KillEggsAsync(1, result.Player).ConfigureAwait(false);
        await this.UpdateAsync(5).ConfigureAwait(false);
        if (isClosed)
        {
            await this.UpdateAsync(300).ConfigureAwait(false);
        }

        return result;
    }
}
