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
        Assert.That((this.Event.State, this.Count(Egg), this.Count(Selupan), this.Event.CanEnterHatchery, this.Event.RemainingTime), Is.EqualTo((RaklionState.Idle, 15, 0, true, TimeSpan.Zero)));
        Assert.That(Take(views), Is.EqualTo(new[] { "raklion Idle", Text(PlayerMessage.RaklionHatcheryOpened) }));

        await this.KillEggsAsync(9, player).ConfigureAwait(false);
        Assert.That(Take(views), Is.Empty);
        await this.KillEggsAsync(1, player).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Count(Egg)), Is.EqualTo((RaklionState.Idle, 5)));
        Assert.That(Take(views), Is.EqualTo(new[] { "raklion Notify1", "raklion Idle" }));
        await this.KillEggsAsync(5, player).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.SelupanState, this.Event.RemainingTime.TotalSeconds), Is.EqualTo((RaklionState.Standby, SelupanState.None, 5)));
        await this.UpdateAsync(4.9).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Count(Selupan)), Is.EqualTo((RaklionState.Standby, 0)));
        await this.UpdateAsync(0.1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.SelupanState, this.Count(Selupan)), Is.EqualTo((RaklionState.StartBattle, SelupanState.Standby, 1)));
        Assert.That((this.Event.RemainingTime.TotalMinutes, this.Event.CanEnterHatchery), Is.EqualTo((5, true)));
        await this.UpdateAsync(299.9).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(RaklionState.StartBattle));
        await this.UpdateAsync(0.1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.CanEnterHatchery, this.Event.RemainingTime), Is.EqualTo((RaklionState.CloseGate, false, TimeSpan.Zero)));

        Assert.That(
            Take(views).Where(x => !x.StartsWith("selupan P", StringComparison.Ordinal)),
            Is.EqualTo(new[]
            {
                "raklion Standby", "raklion Notify2", Text(PlayerMessage.RaklionSelupanAppeared, 5), "raklion Ready", "selupan Standby", "raklion StartBattle",
                "raklion Notify3", Text(PlayerMessage.RaklionHatcheryClosed), "raklion CloseGate",
            }));
    }

    /// <summary>SMS-27: after the death of Selupan the fighters have to go after 5 minutes, and 12 hours later there are new eggs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WinAsync()
    {
        this.AddSpawns(1);
        var (player, views) = await this.StartAsync().ConfigureAwait(false);
        await ((ISelupanEvent)this.Event).SummonAsync().ConfigureAwait(false);
        Assert.That(this.Count(Summoned), Is.EqualTo(2));
        var selupan = this.Get(Selupan).Single();
        views.TakeLog();
        await KillAsync(selupan, player).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.SelupanState, this.Event.CanEnterHatchery, this.Event.RemainingTime.TotalHours), Is.EqualTo((RaklionState.Notify4, SelupanState.Dead, false, 12)));
        Assert.That((this.Count(Summoned), this.Event.IsEventRunning), Is.EqualTo((0, false)));

        // The dead Selupan stays for its drops.
        Assert.That(player.CurrentMap!.GetObjects(), Does.Contain(selupan));
        var result = string.Format(System.Globalization.CultureInfo.InvariantCulture, PlayerMessage.RaklionSelupanDefeated, "Tester", RaklionContext.GetText(TimeSpan.FromHours(12)));
        Assert.That(Take(views), Is.EqualTo(new[] { "selupan Dead", "raklion won True", "raklion Notify4", $"GoldenCenter: {result}", $"BlueNormal: {result}" }));

        await this.UpdateAsync(299).ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition, Is.SameAs(this.EventMap));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.Null);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap!.Definition.Number, player.Position.X, player.Position.Y), Is.EqualTo((57, 20, 30)));
        views.TakeLog();
        await this.UpdateAsync((12 * 3600) - 301).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Count(Egg)), Is.EqualTo((RaklionState.Notify4, 0)));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.CanEnterHatchery, this.Count(Egg), this.Event.RemainingTime), Is.EqualTo((RaklionState.End, false, 0, TimeSpan.Zero)));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.SelupanState, this.Count(Egg), this.Event.CanEnterHatchery), Is.EqualTo((RaklionState.Idle, SelupanState.None, 1, true)));
        Assert.That(Take(views), Is.EqualTo(new[] { "raklion End", "selupan None", "raklion Idle", Text(PlayerMessage.RaklionHatcheryOpened), "raklion Notify1", "raklion Idle" }));
    }

    /// <summary>When Selupan dies before the hatchery is closed, the event ends, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WinEarlyAsync()
    {
        this.AddSpawns(1);
        var (player, _) = await this.StartAsync(false).ConfigureAwait(false);
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.CanEnterHatchery), Is.EqualTo((RaklionState.Notify4, false)));
    }

    /// <summary>When nobody is left after the hatchery is closed, the fight is lost. Before that others can still come.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoseAsync()
    {
        this.AddSpawns(1);
        var (player, _) = await this.StartAsync(false).ConfigureAwait(false);
        var (other, views) = await this.ComeAsync("Other").ConfigureAwait(false);
        await this.LeaveAsync(other).ConfigureAwait(false);
        await ((ISelupanEvent)this.Event).SummonAsync().ConfigureAwait(false);
        await this.LeaveAsync(player).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(RaklionState.StartBattle));
        views.TakeLog();
        await this.UpdateAsync(300).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.SelupanState, this.Event.RemainingTime.TotalHours), Is.EqualTo((RaklionState.Notify4, SelupanState.None, 12)));
        Assert.That((this.Count(Selupan), this.Count(Summoned)), Is.EqualTo((0, 0)));
        Assert.That(this.Game.Maps.Single(x => x.Definition == this.EventMap).GetObjects().OfType<AttackableNpcBase>(), Is.Empty);
        var result = string.Format(System.Globalization.CultureInfo.InvariantCulture, PlayerMessage.RaklionBattleFailed, RaklionContext.GetText(TimeSpan.FromHours(12)));
        Assert.That(Take(views), Is.EqualTo(new[]
        {
            "raklion Notify3", Text(PlayerMessage.RaklionHatcheryClosed), "raklion CloseGate", "raklion AllUserDie", "selupan None", "raklion won False", "raklion Notify4", $"GoldenCenter: {result}", $"BlueNormal: {result}",
        }));
    }

    /// <summary>Who leaves the closed hatchery isn't a fighter anymore, also if it comes back at once. It hears why, and is brought out with the next look.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FightersAsync()
    {
        this.AddSpawns(1);
        this.World.SecondMap.Definition.ExitGates.Clear();
        this.World.SecondMap.Definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this.World.SecondMap.Definition, X1 = 90, X2 = 90, Y1 = 90, Y2 = 90 });
        this.World.SecondMap.Definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this.World.SecondMap.Definition, X1 = 20, X2 = 20, Y1 = 30, Y2 = 30, IsSpawnGate = true });
        await this.StartAsync().ConfigureAwait(false);
        var (second, _) = await this.ComeAsync("Second").ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, second.CurrentMap), Is.EqualTo((RaklionState.CloseGate, (GameLogic.GameMap?)null)));
        await second.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((second.CurrentMap!.Definition.Number, second.Position.X), Is.EqualTo((57, 20)));

        var fighter = this.Game.GetPlayerByCharacterName("Tester")!;
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(fighter.CurrentMap!.Definition.Number, Is.EqualTo(58));
        await this.LeaveAsync(fighter).ConfigureAwait(false);
        ((PlayerViews)fighter.ViewPlugIns).TakeLog();
        await fighter.WarpToAsync(this.Gate(this.EventMap)).ConfigureAwait(false);
        await fighter.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(Take((PlayerViews)fighter.ViewPlugIns), Is.EqualTo(new[] { "raklion now CloseGate", "selupan Standby", Blue(PlayerMessage.RaklionHatcheryIsClosed) }));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, fighter.CurrentMap), Is.EqualTo((RaklionState.Notify4, (GameLogic.GameMap?)null)));
    }

    /// <summary>The dead aren't brought out. The gate in the safe zone counts more than the others.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BringOutAsync()
    {
        this.AddSpawns(1);
        var town = this.World.SecondMap.Definition;
        town.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = town, X1 = 50, X2 = 50, Y1 = 51, Y2 = 51, IsSpawnGate = true });
        town.TerrainData![3 + (51 * 256) + 50] = 1;
        var (player, _) = await this.StartAsync().ConfigureAwait(false);
        var (dead, _) = await this.ComeAsync("Dead").ConfigureAwait(false);
        await dead.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), (ICombatant)this.Get(Selupan).Single()).ConfigureAwait(false);
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That((dead.IsAlive, dead.CurrentMap!.Definition.Number), Is.EqualTo((false, 58)));
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        await this.UpdateAsync(300).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap!.Definition.Number, player.Position.X, player.Position.Y), Is.EqualTo((57, 50, 51)));
    }

    /// <summary>ELT-35: nobody can enter from the closing until the next eggs are there.</summary>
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
        Assert.That((this.Event.State, await this.IsCancelledAsync(visitor, this.EventMap).ConfigureAwait(false)), Is.EqualTo((RaklionState.StartBattle, false)));
        await this.UpdateAsync(300).ConfigureAwait(false);
        views.TakeLog();
        Assert.That(await this.IsCancelledAsync(visitor, this.World.SecondMap.Definition).ConfigureAwait(false), Is.False);
        visitor.TryAddMoney(500);
        views.TakeLog();
        await new WarpAction().WarpToAsync(visitor, new Model.WarpInfo { Id = Guid.NewGuid(), Gate = this.Gate(this.EventMap), Costs = 5 }).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { Blue(PlayerMessage.RaklionHatcheryIsClosed) }));
        Assert.That(visitor.CurrentMap, Is.Not.Null);

        // Who walks into a gate loads the map again where it stands.
        var (map, place) = (visitor.CurrentMap, visitor.Position);
        var gate = new Model.EnterGate { Id = Guid.NewGuid(), X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y, TargetGate = this.Gate(this.EventMap) };
        map!.Definition.EnterGates.Add(gate);
        await new WarpGateAction().EnterGateAsync(visitor, gate).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { Blue(PlayerMessage.RaklionHatcheryIsClosed), "map" }));
        await visitor.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((visitor.CurrentMap, visitor.Position), Is.EqualTo((map, place)));

        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        await this.UpdateAsync(3600).ConfigureAwait(false);
        views.TakeLog();
        Assert.That(await this.IsCancelledAsync(visitor, this.EventMap).ConfigureAwait(false), Is.True);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { Blue(PlayerMessage.RaklionHatcheryIsClosed), Blue(PlayerMessage.RaklionHatcheryOpensIn, RaklionContext.GetText(TimeSpan.FromHours(11))) }));
        var args = new WarpGateEnteringArgs(visitor, this.Gate(this.EventMap)) { Cancel = true };
        await this.PlugIn.WarpGateEnteringAsync(args).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.Empty);
        await this.UpdateAsync(11 * 3600).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(await this.IsCancelledAsync(visitor, this.EventMap).ConfigureAwait(false), Is.False);
    }

    /// <summary>Whoever comes sees how far it is. The states are for the two maps, the texts for everybody.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ListenersAsync()
    {
        this.AddSpawns(1);
        var stranger = await this.EnterAsync("Stranger").ConfigureAwait(false);
        var views = (PlayerViews)stranger.ViewPlugIns;
        var (player, _) = await this.StartAsync().ConfigureAwait(false);
        Assert.That(Take(views), Is.EqualTo(new[] { Text(PlayerMessage.RaklionHatcheryOpened), Text(PlayerMessage.RaklionSelupanAppeared, 5), Text(PlayerMessage.RaklionHatcheryClosed) }));
        await stranger.WarpToAsync(this.Gate(this.World.SecondMap.Definition)).ConfigureAwait(false);
        await stranger.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(Take(views), Is.EqualTo(new[] { "raklion now CloseGate", "selupan Standby" }));
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        Assert.That(Take(views), Does.Contain("raklion Notify4"));
    }

    /// <summary>The helpers can be called as soon as one is missing, and only the missing ones come back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HelpersAsync()
    {
        this.AddSpawns(1);
        this.Spawn(Summoned, SpawnTrigger.OnceAtWaveStart, 3);
        var (player, _) = await this.StartAsync(false).ConfigureAwait(false);
        ISelupanEvent helpers = this.Event;
        Assert.That(helpers.IsHelperMissing, Is.True);
        await helpers.SummonAsync().ConfigureAwait(false);
        var before = this.Get(Summoned);
        Assert.That((helpers.IsHelperMissing, before.Length), Is.EqualTo((false, 3)));
        await KillAsync(before[0], player).ConfigureAwait(false);
        Assert.That(helpers.IsHelperMissing, Is.True);
        await helpers.SummonAsync().ConfigureAwait(false);
        Assert.That((helpers.IsHelperMissing, this.Count(Summoned), this.Get(Summoned).Intersect(before).Count()), Is.EqualTo((false, 3, 2)));
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        await helpers.SummonAsync().ConfigureAwait(false);
        Assert.That(this.Count(Summoned), Is.Zero);
    }

    /// <summary>The patterns are told as the state of Selupan, but not after its death.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PatternStateAsync()
    {
        this.AddSpawns(1);
        var (player, _) = await this.StartAsync(false).ConfigureAwait(false);
        await ((ISelupanEvent)this.Event).ShowPatternAsync(3).ConfigureAwait(false);
        Assert.That(this.Event.SelupanState, Is.EqualTo(SelupanState.Pattern3));
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        await ((ISelupanEvent)this.Event).ShowPatternAsync(4).ConfigureAwait(false);
        Assert.That(this.Event.SelupanState, Is.EqualTo(SelupanState.Dead));
    }

    /// <summary>The start by an administrator ends the current waiting time, but nothing else.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ForceStartAsync()
    {
        this.AddSpawns(1);
        var (player, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        await this.ForceAsync(RaklionState.Idle).ConfigureAwait(false);
        await this.KillEggsAsync(1, player).ConfigureAwait(false);
        await this.ForceAsync(RaklionState.StartBattle).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        await this.ForceAsync(RaklionState.CloseGate).ConfigureAwait(false);
        await this.ForceAsync(RaklionState.CloseGate).ConfigureAwait(false);
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        await this.ForceAsync(RaklionState.End).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(RaklionState.Idle));
    }

    /// <summary>Whoever leaves another map is still a fighter.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherMapAsync()
    {
        this.AddSpawns(1);
        var (player, _) = await this.StartAsync().ConfigureAwait(false);
        var other = (await this.Game.GetMapAsync(this.World.SecondMap.Definition).ConfigureAwait(false))!;
        this.Event.OnLeft(player, other);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, player.CurrentMap?.Definition), Is.EqualTo((RaklionState.CloseGate, this.EventMap)));
    }

    /// <summary>The time until the next state counts to its end.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LastMomentAsync()
    {
        this.AddSpawns(1);
        var (player, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        await this.KillEggsAsync(1, player).ConfigureAwait(false);
        this.Settings.SelupanAppearanceDelay = TimeSpan.FromTicks(1);
        await this.UpdateAsync(5).ConfigureAwait(false);
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        await this.ForceAsync(RaklionState.End).ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        await this.KillEggsAsync(1, player).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.RemainingTime), Is.EqualTo((RaklionState.Standby, TimeSpan.FromTicks(1))));
    }

    /// <summary>What is left of the last fight goes before the next eggs come.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LeftOverAsync()
    {
        this.AddSpawns(1);
        var (player, _) = await this.StartAsync().ConfigureAwait(false);
        await KillAsync(this.Get(Selupan).Single(), player).ConfigureAwait(false);
        var area = this.EventMap.MonsterSpawns.Single(x => x.WaveNumber == 3);
        await this.Game.MapInitializer.InitializeMonsterAsync(player.CurrentMap!, area, this.Event, null, _ => { }).ConfigureAwait(false);
        Assert.That(this.Count(Summoned), Is.EqualTo(1));
        await this.ForceAsync(RaklionState.End).ConfigureAwait(false);
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Count(Summoned), this.Count(Egg)), Is.EqualTo((RaklionState.Idle, 0, 1)));
    }

    /// <summary>Only one thing happens at a time, so never too many helpers come.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OneAtATimeAsync()
    {
        this.AddSpawns(1);
        await this.StartAsync().ConfigureAwait(false);
        var selupan = (ISelupanEvent)this.Event;
        for (var round = 0; round < 20; round++)
        {
            using var start = new System.Threading.Barrier(4);
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(
                () =>
                {
                    start.SignalAndWait();
                    return selupan.SummonAsync().AsTask();
                },
                System.Threading.CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default).Unwrap())).ConfigureAwait(false);
            Assert.That(this.Count(Summoned), Is.EqualTo(2));
            foreach (var helper in this.Get(Summoned))
            {
                helper.Dispose();
                await helper.CurrentMap.RemoveAsync(helper).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Changed settings count from the next step on.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangedSettingsAsync()
    {
        this.AddSpawns(1);
        var (player, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        this.PlugIn.Configuration = RaklionEventDefinition.CreateDefault();
        this.PlugIn.Configuration.SelupanAppearanceDelay = TimeSpan.FromSeconds(8);
        await this.UpdateAsync().ConfigureAwait(false);
        await this.KillEggsAsync(1, player).ConfigureAwait(false);
        Assert.That(this.Event.RemainingTime.TotalSeconds, Is.EqualTo(8));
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

    /// <summary>Without eggs Selupan comes after the usual time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithoutEggsAsync()
    {
        this.Spawn(Selupan, SpawnTrigger.OnceAtWaveStart, 2);
        await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.RemainingTime.TotalSeconds), Is.EqualTo((RaklionState.Standby, 5)));
        await this.UpdateAsync(5).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Count(Selupan)), Is.EqualTo((RaklionState.StartBattle, 1)));
    }

    /// <summary>Without an area for Selupan there is no event. It's logged once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithoutSelupanAsync()
    {
        this.Spawn(Egg, SpawnTrigger.OnceAtWaveStart, 1, 3);
        var (_, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        await this.UpdateAsync(1000).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.IsEventRunning, this.Event.CanEnterHatchery, this.Count(Egg)), Is.EqualTo((RaklionState.Idle, false, true, 0)));
        Assert.That((this.World.Logger.Errors.Count, Take(views)), Is.EqualTo((1, Array.Empty<string>())));
    }

    /// <summary>If Selupan can't come although it has an area, the fight is won.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ImpossibleSelupanAsync()
    {
        this.Spawn(Selupan, SpawnTrigger.OnceAtWaveStart, 2);
        this.EventMap.MonsterSpawns.Single().MonsterDefinition!.IsActive = false;
        var (_, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.UpdateAsync().ConfigureAwait(false);
        await this.UpdateAsync(5).ConfigureAwait(false);
        Assert.That((this.Event.State, this.Event.SelupanState), Is.EqualTo((RaklionState.Notify4, SelupanState.Dead)));
        Assert.That(Take(views), Does.Contain("raklion won True"));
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

    private static string Blue(string message, params object[] values) => Text(message, values).Replace("GoldenCenter", "BlueNormal", StringComparison.Ordinal);

    private static string Text(string message, params object[] values) => $"GoldenCenter: {string.Format(System.Globalization.CultureInfo.InvariantCulture, message, values)}";

    private static string[] Take(PlayerViews views)
        => [.. views.TakeLog().Where(x => (x.StartsWith("raklion", StringComparison.Ordinal) || x.StartsWith("selupan", StringComparison.Ordinal) || x.StartsWith("Blue", StringComparison.Ordinal) || x.StartsWith("Golden", StringComparison.Ordinal)) && !x.StartsWith("selupan uses", StringComparison.Ordinal))];

    private int[] Waves() => [.. Enumerable.Range(0, 5).Where(x => this.Event.IsSpawnWaveActive((byte)x))];

    private ExitGate Gate(GameMapDefinition map) => new Model.ExitGate { Id = Guid.NewGuid(), Map = map, X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 };

    private async Task<bool> IsCancelledAsync(Player player, GameMapDefinition map)
    {
        var args = new WarpGateEnteringArgs(player, this.Gate(map));
        await this.PlugIn.WarpGateEnteringAsync(args).ConfigureAwait(false);
        return args.Cancel;
    }

    private async Task ForceAsync(RaklionState expected)
    {
        this.PlugIn.ForceStart();
        await this.UpdateAsync().ConfigureAwait(false);
        Assert.That(this.Event.State, Is.EqualTo(expected));
    }

    private async Task LeaveAsync(Player player)
    {
        await player.WarpToAsync(this.Gate(this.World.SecondMap.Definition)).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
    }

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
