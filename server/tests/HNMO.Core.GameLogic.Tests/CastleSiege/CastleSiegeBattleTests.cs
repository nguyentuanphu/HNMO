// <copyright file="CastleSiegeBattleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;
using HNMO.Interfaces;
using HNMO.Pathfinding;

/// <summary>Tests for what stands on the map of the castle, and for who may hurt whom.</summary>
[TestFixture]
internal class CastleSiegeBattleTests : CastleSiegeBattleTestBase
{
    [Test]
    public async Task EverythingIsSetUpAsync()
    {
        await this.GoToAsync(DayOfWeek.Saturday, "17:59").ConfigureAwait(false);
        Assert.That(this.Battle.Npcs, Is.Empty);
        await this.PrepareAsync().ConfigureAwait(false);
        Assert.That(this.Battle.Npcs.Select(x => (int)x.Definition.Number), Is.EqualTo(new[] { 277, 277, 283, 219, 216, 217, 218, 221, 222 }));
        Assert.That(this.Battle.Npcs.All(x => x.CurrentMap.GetObject(x.Id) == x), Is.True);
        var gate = this.Find<CastleSiegeGate>(277);
        var statue = this.Find<CastleSiegeStatue>(283);
        Assert.That((gate.CurrentHealth, gate.MaximumHealth, gate.Attributes[Stats.DefenseBase], gate.Attributes[Stats.DefensePvm]), Is.EqualTo((1_900_000, 1_900_000, 100f, 100f)));
        Assert.That((statue.CurrentHealth, statue.MaximumHealth, statue.Attributes[Stats.DefenseBase]), Is.EqualTo((1_500_000, 1_500_000, 80f)));
        Assert.That((gate.Kind, statue.Kind), Is.EqualTo((CombatantKind.SiegeStructure, CombatantKind.SiegeStructure)));
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).NpcStates.Select(x => (x.MonsterNumber, x.InstanceId, x.CurrentHp)), Is.EquivalentTo(new[] { ((short)277, (byte)1, 1_900_000), ((short)277, (byte)2, 1_900_000), ((short)283, (byte)1, 1_500_000) }));
        await this.TickAsync(2).ConfigureAwait(false);
        Assert.That(this.Battle.Npcs, Has.Count.EqualTo(9));
        Assert.That(this.Battle.IsRunning, Is.False);
        await this.GoToAsync(DayOfWeek.Saturday, "22:05").ConfigureAwait(false);
        Assert.That(this.Battle.Npcs, Is.Empty);
        Assert.That(gate.CurrentMap.GetObjects().OfType<NonPlayerCharacter>(), Is.Empty);
        Assert.That(gate.CurrentMap.Terrain.WalkMap[90, 161], Is.True);
    }

    [Test]
    public async Task StoredStateAsync()
    {
        await this.StoreAsync((data, context) =>
        {
            foreach (var (number, instance, health, defense, life) in new[] { (277, 1, 0, 0, 0), (277, 2, 1234, 2, 1), (283, 1, 9_000_000, 3, 2) })
            {
                var state = context.CreateNew<CastleSiegeNpcState>();
                (state.MonsterNumber, state.InstanceId, state.CurrentHp, state.DefenseLevel, state.LifeLevel) = ((short)number, (byte)instance, health, (byte)defense, (byte)life);
                data.NpcStates.Add(state);
            }
        }).ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        var gate = this.Battle.Npcs.OfType<CastleSiegeGate>().Single();
        Assert.That((gate.Position.X, gate.CurrentHealth, gate.MaximumHealth, gate.Attributes[Stats.DefenseBase]), Is.EqualTo(((byte)120, 1234, 2_500_000, 300f)));
        var statue = this.Find<CastleSiegeStatue>(283);
        Assert.That((statue.CurrentHealth, statue.MaximumHealth, statue.Attributes[Stats.DefenseBase]), Is.EqualTo((3_400_000, 3_400_000, 550f)));
    }

    [Test]
    public async Task OnlyTheStoringServerFightsAsync()
    {
        await this.ReplaceGameAsync(1).ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That((this.Siege.IsEventRunning, this.Battle.IsRunning, this.Battle.Npcs.Count), Is.EqualTo((true, false, 0)));
    }

    [Test]
    public async Task SwitchedOffAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var battle = this.Battle;
        this.Settings.Enabled = false;
        await this.TickAsync().ConfigureAwait(false);
        Assert.That((battle.Npcs.Count, battle.IsRunning), Is.EqualTo((0, false)));
    }

    /// <summary>The tiles which a gate blocks, also at the edges of the map.</summary>
    [TestCase(90, 161, 87, 161, 92, 162)]
    [TestCase(1, 0, 0, 0, 5, 1)]
    [TestCase(255, 255, 250, 254, 255, 255)]
    public void GateArea(byte x, byte y, byte startX, byte startY, byte endX, byte endY)
        => Assert.That(CastleSiegeRules.GetGateArea(new(x, y)), Is.EqualTo((startX, startY, endX, endY)));

    [Test]
    public async Task GateBlocksAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var walk = this.Find<CastleSiegeGate>(277).CurrentMap.Terrain.WalkMap;
        Assert.That(new[] { walk[86, 161], walk[87, 160], walk[87, 161], walk[92, 162], walk[93, 162], walk[92, 163] }, Is.EqualTo(new[] { true, true, false, false, true, true }));
    }

    [Test]
    public async Task ArrivalAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (player, views) = await this.ComeAsync("Wolf", Wolves).ConfigureAwait(false);
        Assert.That(await player.WarpToAsync(this.Castle.ExitGates.First()).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        var (gates, first, second) = (this.Battle.Npcs.OfType<CastleSiegeGate>().Select(x => x.Id).ToList(), this.Find<NonPlayerCharacter>(217).Id, this.Find<NonPlayerCharacter>(218).Id);
        Assert.That(views.TakeLog().Where(x => x.StartsWith("side", StringComparison.Ordinal) || x.StartsWith("gate", StringComparison.Ordinal) || x.StartsWith("+Bl", StringComparison.Ordinal) || x.StartsWith("switch", StringComparison.Ordinal) || x.StartsWith("crown", StringComparison.Ordinal)), Is.EqualTo(new[]
        {
            "side Attack1", $"gate state False {gates[0]}", "+Blocked (87, 161, 92, 162)", $"gate state False {gates[1]}", "+Blocked (117, 161, 122, 162)",
            $"switch {first} False None", $"switch {second} False None", "crown False",
        }));
        Assert.That(player.HasEffect(15), Is.True);
    }

    [Test]
    public async Task LeverAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var (defender, views) = await this.FightAsync("Guard", Ally, LeverPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        var (_, othersViews) = await this.FightAsync("Other", Owner, new(10, 10)).ConfigureAwait(false);
        var gate = this.Find<CastleSiegeGate>(277);
        var other = this.Find<CastleSiegeGate>(277, 1);
        views.TakeLog();
        await this.TouchAsync(defender, CastleSiegeBattle.LeverNumber).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"gate Success {gate.Id}" }));
        Assert.That(defender.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        await this.Battle.OperateGateAsync(defender, gate.Id, true).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"gate state True {gate.Id}", "-Blocked (87, 161, 92, 162)", $"gate operated Success True {gate.Id}" }));
        Assert.That(othersViews.TakeLog(), Is.EqualTo(new[] { $"gate state True {gate.Id}", "-Blocked (87, 161, 92, 162)" }));
        Assert.That((gate.IsOpen, gate.CurrentMap.Terrain.WalkMap[90, 161]), Is.EqualTo((true, true)));
        await this.Battle.OperateGateAsync(defender, gate.Id, true).ConfigureAwait(false);
        await this.Battle.OperateGateAsync(defender, other.Id, true).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"gate operated Success True {gate.Id}" }));
        await this.Battle.OperateGateAsync(defender, gate.Id, false).ConfigureAwait(false);
        Assert.That((gate.IsOpen, other.IsOpen, gate.CurrentMap.Terrain.WalkMap[90, 161]), Is.EqualTo((false, false, false)));
        await defender.MoveAsync(new(90, 174)).ConfigureAwait(false);
        views.TakeLog();
        await this.Battle.OperateGateAsync(defender, gate.Id, true).ConfigureAwait(false);
        Assert.That((gate.IsOpen, views.TakeLog().Any()), Is.EqualTo((false, false)));
    }

    [Test]
    public async Task LeverRefusesAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (wolf, wolfViews) = await this.FightAsync("Wolf", Wolves, LeverPlace).ConfigureAwait(false);
        var (guard, guardViews) = await this.FightAsync("Guard", Owner, LeverPlace).ConfigureAwait(false);
        var gate = this.Find<CastleSiegeGate>(277);
        wolfViews.TakeLog();
        await this.TouchAsync(wolf, CastleSiegeBattle.LeverNumber).ConfigureAwait(false);
        await this.Battle.OperateGateAsync(wolf, gate.Id, true).ConfigureAwait(false);
        Assert.That(wolfViews.TakeLog(), Is.EqualTo(new[] { $"gate NotAuthorized {gate.Id}", $"gate operated NotAuthorized True {gate.Id}" }));
        await HitAsync(gate, wolf, 2_000_000).ConfigureAwait(false);
        guardViews.TakeLog();
        await this.TouchAsync(guard, CastleSiegeBattle.LeverNumber).ConfigureAwait(false);
        await this.Battle.OperateGateAsync(guard, gate.Id, true).ConfigureAwait(false);
        Assert.That(guardViews.TakeLog(), Is.EqualTo(new[] { "gate NpcNotFound 0", $"gate operated NpcNotFound True {gate.Id}" }));
        await this.EndAsync().ConfigureAwait(false);
        guardViews.TakeLog();
        await this.Battle.OperateGateAsync(guard, gate.Id, true).ConfigureAwait(false);
        Assert.That(guardViews.TakeLog(), Is.EqualTo(new[] { $"gate operated NotAuthorized True {gate.Id}" }));
    }

    /// <summary>SMS-21: a closed gate is in the way of a teleport.</summary>
    [Test]
    public async Task TeleportAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var gate = this.Find<CastleSiegeGate>(277);
        bool IsBlocked(int fromX, int fromY, int toX, int toY) => this.Battle.IsTeleportBlocked(gate.CurrentMap, new((byte)fromX, (byte)fromY), new((byte)toX, (byte)toY));
        Assert.That(IsBlocked(90, 160, 90, 163), Is.False);
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(IsBlocked(90, 160, 90, 163), Is.True);
        Assert.That(IsBlocked(90, 163, 90, 160), Is.True);
        Assert.That(IsBlocked(85, 160, 87, 163), Is.True);
        Assert.That(IsBlocked(95, 160, 92, 163), Is.True);
        Assert.That(IsBlocked(90, 158, 92, 160), Is.False);
        Assert.That(IsBlocked(90, 163, 92, 166), Is.False);
        Assert.That(IsBlocked(80, 160, 86, 163), Is.False);
        Assert.That(IsBlocked(93, 160, 99, 163), Is.False);
        Assert.That(this.Battle.IsTeleportBlocked(this.World.SecondMap, new(90, 160), new(90, 163)), Is.False);
        var (guard, _) = await this.FightAsync("Guard", Owner, LeverPlace).ConfigureAwait(false);
        await this.Battle.OperateGateAsync(guard, gate.Id, true).ConfigureAwait(false);
        Assert.That(IsBlocked(90, 160, 90, 163), Is.False);
    }

    [Test]
    public async Task EnemiesAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var place = new Point(100, 100);
        var owner = (await this.FightAsync("Owner", Owner, place).ConfigureAwait(false)).Player;
        var ally = (await this.FightAsync("Ally", Ally, place).ConfigureAwait(false)).Player;
        var wolf = (await this.FightAsync("Wolf", Wolves, place).ConfigureAwait(false)).Player;
        var bear = (await this.FightAsync("Bear", Bears, place).ConfigureAwait(false)).Player;
        var guest = (await this.FightAsync("Guest", 0, place).ConfigureAwait(false)).Player;
        var (gate, statue) = (this.Find<CastleSiegeGate>(277), this.Find<CastleSiegeStatue>(283));
        Assert.That((this.Battle.IsEnemy(owner, wolf), this.Battle.IsEnemy(wolf, gate)), Is.EqualTo(((bool?)null, (bool?)false)));
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(new[] { this.Battle.IsEnemy(owner, wolf), this.Battle.IsEnemy(wolf, ally), this.Battle.IsEnemy(wolf, bear) }, Is.All.True);
        Assert.That(new[] { this.Battle.IsEnemy(owner, ally), this.Battle.IsEnemy(ally, gate), this.Battle.IsEnemy(guest, gate), this.Battle.IsEnemy(guest, statue) }, Is.All.False);
        Assert.That(new[] { this.Battle.IsEnemy(wolf, gate), this.Battle.IsEnemy(bear, statue) }, Is.All.True);
        Assert.That(new[] { this.Battle.IsEnemy(guest, wolf), this.Battle.IsEnemy(wolf, guest) }, Is.All.Null);
        var rules = this.Game.SkillRules;
        Assert.That((rules.IsHostile(wolf, owner), rules.IsHostile(owner, ally), rules.IsHostile(wolf, gate), rules.IsHostile(ally, gate)), Is.EqualTo((true, false, true, false)));
        await HitAsync(gate, ally, 100).ConfigureAwait(false);
        await HitAsync(gate, guest, 100).ConfigureAwait(false);
        Assert.That(gate.CurrentHealth, Is.EqualTo(1_900_000));
        await HitAsync(gate, wolf, 100).ConfigureAwait(false);
        Assert.That(gate.CurrentHealth, Is.EqualTo(1_899_900));
    }

    [Test]
    public async Task KillWithoutPenaltyAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (wolf, _) = await this.FightAsync("Wolf", Wolves, new(100, 100)).ConfigureAwait(false);
        var (guard, _) = await this.FightAsync("Guard", Owner, new(101, 100)).ConfigureAwait(false);
        await HitAsync(guard, wolf, 1_000_000).ConfigureAwait(false);
        Assert.That((guard.IsAlive, wolf.SelectedCharacter!.State, wolf.SelectedCharacter.PlayerKillCount), Is.EqualTo((false, HeroState.New, 0)));
        await this.UntilAliveAsync(guard).ConfigureAwait(false);
        Assert.That((guard.CurrentMap!.Definition.Number, guard.Position), Is.EqualTo(((short)30, new Point(74, 144))));
        await guard.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await HitAsync(wolf, guard, 1_000_000).ConfigureAwait(false);
        await this.UntilAliveAsync(wolf).ConfigureAwait(false);
        Assert.That((wolf.CurrentMap!.Definition.Number, wolf.Position), Is.EqualTo(((short)30, new Point(35, 11))));
    }

    [Test]
    public async Task DestructionAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (wolf, views) = await this.FightAsync("Wolf", Wolves, new(90, 158)).ConfigureAwait(false);
        var (gate, statue) = (this.Find<CastleSiegeGate>(277), this.Find<CastleSiegeStatue>(283));
        views.TakeLog();
        await HitAsync(gate, wolf, 5_000_000).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Does.Contain($"gate state True {gate.Id}").And.Contain("-Blocked (87, 161, 92, 162)"));
        Assert.That((gate.IsBlocking, gate.CurrentMap.Terrain.WalkMap[90, 161]), Is.EqualTo((false, true)));
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).NpcStates.Single(x => x is { MonsterNumber: 277, InstanceId: 1 }).CurrentHp, Is.Zero);
        await HitAsync(statue, wolf, 600_000).ConfigureAwait(false);
        await this.EndAsync().ConfigureAwait(false);
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).NpcStates.OrderBy(x => x.MonsterNumber).ThenBy(x => x.InstanceId).Select(x => x.CurrentHp), Is.EqualTo(new[] { 0, 1_900_000, 900_000 }));
        await HitAsync(statue, wolf, 100).ConfigureAwait(false);
        Assert.That(statue.CurrentHealth, Is.EqualTo(900_000));
    }

    [TestCase(1_500_000, 0, 0)]
    [TestCase(1_500_000, 1, 15_000)]
    [TestCase(5_000_000, 3, 150_000)]
    [TestCase(50, 1, 1)]
    public void Regeneration(int maximum, int percent, int expected) => Assert.That(CastleSiegeRules.GetRegeneration(maximum, percent), Is.EqualTo(expected));

    [Test]
    public async Task StatueRegeneratesAsync()
    {
        await this.StoreAsync((data, context) =>
        {
            var state = context.CreateNew<CastleSiegeNpcState>();
            (state.MonsterNumber, state.InstanceId, state.CurrentHp, state.RegenLevel) = (283, 1, 1_000_000, 2);
            data.NpcStates.Add(state);
        }).ConfigureAwait(false);
        await this.PrepareAsync().ConfigureAwait(false);
        await this.TickAsync(2).ConfigureAwait(false);
        var statue = this.Find<CastleSiegeStatue>(283);
        Assert.That(statue.CurrentHealth, Is.EqualTo(1_000_000));
        await this.BeginAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(statue.CurrentHealth, Is.EqualTo(1_060_000));
    }

    private async Task UntilAliveAsync(Player player)
    {
        for (var i = 0; i < 200 && !player.IsAlive; i++)
        {
            this.World.Clock.Advance(1000);
            await Task.Delay(10).ConfigureAwait(false);
        }

        Assert.That(player.IsAlive, Is.True);
    }
}
