// <copyright file="CastleSiegeBattleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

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
        Assert.That(this.Battle.Npcs.Select(x => (int)x.Definition.Number), Is.EqualTo(new[] { 277, 277, 283, 219, 216, 217, 218 }));
        Assert.That(this.Battle.Npcs.All(x => x is ICastleSiegeNpc { Runtime: { IsAlive: true } runtime } && runtime.SpawnedInstance == x && runtime.Definition.MonsterDefinition == x.Definition), Is.True);
        Assert.That(this.Battle.Npcs.All(x => x.CurrentMap.GetObject(x.Id) == x), Is.True);
        var gate = this.Find<CastleSiegeGate>(277);
        var statue = this.Find<CastleSiegeStatue>(283);
        Assert.That((gate.CurrentHealth, gate.MaximumHealth, gate.Attributes[Stats.DefenseBase], gate.Attributes[Stats.DefensePvm]), Is.EqualTo((1_900_000, 1_900_000, 100f, 100f)));
        Assert.That((statue.CurrentHealth, statue.MaximumHealth, statue.Attributes[Stats.DefenseBase]), Is.EqualTo((1_500_000, 1_500_000, 80f)));
        Assert.That((gate.Kind, statue.Kind), Is.EqualTo((CombatantKind.SiegeStructure, CombatantKind.SiegeStructure)));
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).NpcStates.Select(x => (x.MonsterNumber, x.InstanceId, x.CurrentHp)), Is.EquivalentTo(new[] { ((short)277, (byte)1, 1_900_000), ((short)277, (byte)2, 1_900_000), ((short)283, (byte)1, 1_500_000) }));
        await this.TickAsync(2).ConfigureAwait(false);
        Assert.That((this.Battle.Npcs.Count, this.Battle.IsRunning), Is.EqualTo((7, false)));

        // The machines are only there in the battle.
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(this.Battle.Npcs.Select(x => (int)x.Definition.Number), Is.EqualTo(new[] { 277, 277, 283, 219, 216, 217, 218, 221, 222 }));
        await this.EndAsync().ConfigureAwait(false);
        Assert.That((this.Battle.Npcs.Count, this.Battle.IsRunning), Is.EqualTo((7, false)));
        await this.GoToAsync(DayOfWeek.Saturday, "22:05").ConfigureAwait(false);
        Assert.That(this.Battle.Npcs, Is.Empty);
        Assert.That(gate.CurrentMap.GetObjects().OfType<NonPlayerCharacter>(), Is.Empty);
        Assert.That(gate.CurrentMap.Terrain.WalkMap[90, 161], Is.True);
    }

    /// <summary>The list shows the health of what stands on the map, not what the settings say.</summary>
    [Test]
    public async Task ListOfStandingAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var gate = this.Battle.Npcs.OfType<CastleSiegeGate>().Single(x => x.Runtime.Definition.InstanceId == 1);
        gate.Attributes.AddElement(new AttributeSystem.SimpleElement(100_000, AttributeSystem.AggregateType.AddRaw), Stats.MaximumHealth);
        var (master, views) = await this.ComeAsync("Boss", Owner).ConfigureAwait(false);
        views.TakeLog();
        await this.Siege.ShowStructuresAsync(master, 277).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "structures 277/1 0+0 1900000/2000000 True, 277/2 0+0 1900000/1900000 True" }));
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

    /// <summary>Without the values of its levels nothing appears, and the health isn't stored as 0.</summary>
    [Test]
    public async Task MissingUpgradeAsync()
    {
        this.Settings.StatueLifeUpgrades.Clear();
        await this.StoreAsync((data, context) =>
        {
            var state = context.CreateNew<CastleSiegeNpcState>();
            (state.MonsterNumber, state.InstanceId, state.CurrentHp, state.DefenseLevel) = (277, 1, 500, 9);
            data.NpcStates.Add(state);
        }).ConfigureAwait(false);
        await this.PrepareAsync().ConfigureAwait(false);
        Assert.That(this.Battle.Npcs.OfType<CastleSiegeStructure>().Select(x => (x.Definition.Number, x.Position.X)), Is.EqualTo(new[] { ((short)277, (byte)120) }));
        Assert.That(this.World.Logger.Messages, Has.Some.Contains("277 1").And.Some.Contains("283 1"));
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).NpcStates.Select(x => (x.MonsterNumber, x.InstanceId, x.CurrentHp)), Is.EquivalentTo(new[] { ((short)277, (byte)1, 500), ((short)277, (byte)2, 1_900_000) }));
        this.World.Logger.Errors.Clear();
    }

    [Test]
    public async Task OnlyTheDecidingServerFightsAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var first = this.Siege;
        await this.ReplaceGameAsync(1).ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That((first.IsDeciding, this.Siege.IsDeciding, this.Siege.IsEventRunning, this.Battle.IsRunning, this.Battle.Npcs.Count), Is.EqualTo((true, false, true, false, 0)));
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
            "+Blocked (87, 161, 92, 162)", $"gate state False {gates[0]}", "+Blocked (117, 161, 122, 162)", $"gate state False {gates[1]}", "side Attack1",
            $"switch {first} False None", $"switch {second} False None", "crown False",
        }));
        Assert.That(player.HasEffect(15), Is.True);
    }

    /// <summary>Who comes after the battle, or without one, only learns the side.</summary>
    [Test]
    public async Task ArrivalWithoutBattleAsync()
    {
        await this.GoToAsync(DayOfWeek.Saturday, "17:00").ConfigureAwait(false);
        var (wolf, views) = await this.ComeAsync("Wolf", Wolves).ConfigureAwait(false);
        Assert.That(await wolf.WarpToAsync(this.Castle.ExitGates.First()).ConfigureAwait(false), Is.True);
        await wolf.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Some.EqualTo("side Attack1").And.None.StartsWith("gate").And.None.StartsWith("switch").And.None.StartsWith("crown"));
        await this.EndAsync().ConfigureAwait(false);
        var (bear, bearViews) = await this.ComeAsync("Bear", Bears).ConfigureAwait(false);
        Assert.That(await bear.WarpToAsync(this.Castle.ExitGates.First()).ConfigureAwait(false), Is.True);
        await bear.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(bearViews.TakeLog(), Has.Some.EqualTo("side Attack2").And.None.StartsWith("gate").And.None.StartsWith("switch").And.None.StartsWith("crown"));
        Assert.That((wolf.HasEffect(15), bear.HasEffect(16)), Is.EqualTo((false, false)));
    }

    /// <summary>Everybody on the map goes to the place of the side, and who has none leaves.</summary>
    [Test]
    public async Task MovesAtTheBeginAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var (ally, _) = await this.FightAsync("Ally", Ally, new(60, 60), GuildPosition.NormalMember).ConfigureAwait(false);
        var (bear, _) = await this.FightAsync("Bear", Bears, new(60, 60)).ConfigureAwait(false);
        var (guest, _) = await this.FightAsync("Guest", 0, new(60, 60)).ConfigureAwait(false);
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That((ally.Position, bear.Position), Is.EqualTo((new Point(74, 144), new Point(35, 11))));
        Assert.That(guest.CurrentMap, Is.Not.SameAs(this.Find<CastleSiegeGate>(277).CurrentMap));
        Assert.That(this.Battle.GetSpawnGate(guest), Is.Null);
    }

    [Test]
    public async Task LeverAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var (defender, views) = await this.FightAsync("Guard", Ally, LeverPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        var (_, othersViews) = await this.FightAsync("Other", Owner, new(10, 10)).ConfigureAwait(false);
        var (gate, other) = (this.Find<CastleSiegeGate>(277), this.Find<CastleSiegeGate>(277, 1));
        views.TakeLog();
        await this.Battle.OperateGateAsync(defender, gate.Id, true).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"gate operated Failed False {gate.Id}" }));
        await this.TouchAsync(defender, CastleSiegeBattle.LeverNumber).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"gate Success {gate.Id}" }));
        Assert.That(defender.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
        await this.Battle.OperateGateAsync(defender, gate.Id, true).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "-Blocked (87, 161, 92, 162)", $"gate state True {gate.Id}", $"gate operated Success True {gate.Id}" }));
        Assert.That(othersViews.TakeLog(), Is.EqualTo(new[] { "-Blocked (87, 161, 92, 162)", $"gate state True {gate.Id}" }));
        Assert.That((gate.IsOpen, gate.CurrentMap.Terrain.WalkMap[90, 161]), Is.EqualTo((true, true)));

        // The gate can also be named by its instance, and each lever has only one gate.
        await this.Battle.OperateGateAsync(defender, 1, true).ConfigureAwait(false);
        await this.Battle.OperateGateAsync(defender, other.Id, true).ConfigureAwait(false);
        await this.Battle.OperateGateAsync(defender, 60000, true).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "gate operated Success True 1", $"gate operated Failed False {other.Id}", "gate operated Failed True 60000" }));
        var (_, lateViews) = await this.ComeAsync("Late", Owner).ConfigureAwait(false);
        await this.Battle.ShowStateAsync(defender).ConfigureAwait(false);
        Assert.That(views.TakeLog().Where(x => x.Contains("gate state", StringComparison.Ordinal) || x.Contains("Blocked", StringComparison.Ordinal)), Is.EqualTo(new[] { $"gate state True {gate.Id}", "+Blocked (117, 161, 122, 162)", $"gate state False {other.Id}" }));
        Assert.That(lateViews.TakeLog(), Has.None.StartsWith("gate"));
        await this.Battle.OperateGateAsync(defender, gate.Id, false).ConfigureAwait(false);
        Assert.That((gate.IsOpen, other.IsOpen, gate.CurrentMap.Terrain.WalkMap[90, 161]), Is.EqualTo((false, false, false)));
        await CloseAsync(defender).ConfigureAwait(false);
        views.TakeLog();
        await this.Battle.OperateGateAsync(defender, gate.Id, true).ConfigureAwait(false);
        Assert.That((gate.IsOpen, views.TakeLog().Single()), Is.EqualTo((false, $"gate operated Failed False {gate.Id}")));

        // They also work after the battle, for the guild which has the castle then.
        await this.BeginAsync().ConfigureAwait(false);
        await this.EndAsync().ConfigureAwait(false);
        await defender.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await defender.MoveAsync(LeverPlace).ConfigureAwait(false);
        await this.TouchAsync(defender, CastleSiegeBattle.LeverNumber).ConfigureAwait(false);
        await this.Battle.OperateGateAsync(defender, gate.Id, true).ConfigureAwait(false);
        Assert.That(gate.IsOpen, Is.True);
    }

    /// <summary>Tiles on which nobody could walk before stay blocked behind an open gate.</summary>
    [Test]
    public async Task FixedTilesAsync()
    {
        var map = (await this.Game.GetMapAsync(this.Castle).ConfigureAwait(false))!;
        map.Terrain.ApplyTerrainAttribute(88, 162, (byte)TerrainAttributeType.Blocked, true);
        map.Terrain.ApplyTerrainAttribute(92, 162, (byte)TerrainAttributeType.Blocked, true);
        await this.PrepareAsync().ConfigureAwait(false);
        var (guard, views) = await this.FightAsync("Guard", Owner, LeverPlace).ConfigureAwait(false);
        var gate = this.Find<CastleSiegeGate>(277);
        await this.TouchAsync(guard, CastleSiegeBattle.LeverNumber).ConfigureAwait(false);
        views.TakeLog();
        await this.Battle.OperateGateAsync(guard, gate.Id, true).ConfigureAwait(false);
        var log = views.TakeLog();
        Assert.That((log[0], log[1], log[2]), Is.EqualTo(("-Blocked (87, 161, 92, 162)", "+Blocked (88, 162, 88, 162) (92, 162, 92, 162)", $"gate state True {gate.Id}")));
        Assert.That((map.Terrain.WalkMap[87, 162], map.Terrain.WalkMap[88, 162], map.Terrain.WalkMap[92, 162]), Is.EqualTo((true, false, false)));
        await this.GoToAsync(DayOfWeek.Saturday, "22:05").ConfigureAwait(false);
        Assert.That((map.Terrain.WalkMap[87, 162], map.Terrain.WalkMap[88, 162], map.Terrain.WalkMap[92, 162]), Is.EqualTo((true, false, false)));
    }

    /// <summary>Before the battle the whole alliance can use the levers, also if the owner isn't its leader, or nobody of the owner is there.</summary>
    [TestCase(Ally, Owner, true, true)]
    [TestCase(Ally, Ally, true, true)]
    [TestCase(Ally, Wolves, true, false)]
    [TestCase(Owner, Ally, false, true)]
    [TestCase(Ally, Owner, false, false)]
    public async Task LeverOfTheAllianceAsync(uint owner, uint guild, bool isOwnerPresent, bool isAllowed)
    {
        var id = (Guid)this.World.Servers.Answers["GetPersistentGuildIdAsync"]([owner])!;
        await this.StoreAsync((data, _) => data.OwnerGuildId = id).ConfigureAwait(false);
        await this.PrepareAsync().ConfigureAwait(false);
        var (player, views) = await this.FightAsync("Guard", guild, LeverPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        if (!isOwnerPresent)
        {
            this.World.Servers.Answers["GetGuildIdAsync"] = _ => 0u;
        }

        await this.TouchAsync(player, CastleSiegeBattle.LeverNumber).ConfigureAwait(false);
        var gate = this.Find<CastleSiegeGate>(277);
        await this.Battle.OperateGateAsync(player, gate.Id, true).ConfigureAwait(false);
        Assert.That(gate.IsOpen, Is.EqualTo(isAllowed));
        Assert.That(views.TakeLog(), isAllowed ? Has.None.Contains("NotAuthorized") : Has.Some.Contains("NotAuthorized"));
    }

    [Test]
    public async Task LeverRefusesAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var (wolf, wolfViews) = await this.FightAsync("Wolf", Wolves, LeverPlace).ConfigureAwait(false);
        var (guard, guardViews) = await this.FightAsync("Guard", Owner, LeverPlace).ConfigureAwait(false);
        var gate = this.Find<CastleSiegeGate>(277);
        foreach (var _ in new[] { 1, 2 })
        {
            wolfViews.TakeLog();
            await this.TouchAsync(wolf, CastleSiegeBattle.LeverNumber).ConfigureAwait(false);
            await this.Battle.OperateGateAsync(wolf, gate.Id, true).ConfigureAwait(false);
            Assert.That(wolfViews.TakeLog(), Is.EqualTo(new[] { $"gate NotAuthorized {gate.Id}", $"gate operated NotAuthorized True {gate.Id}" }));
            Assert.That(wolf.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            await this.BeginAsync().ConfigureAwait(false);
            foreach (var player in new[] { wolf, guard })
            {
                await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                await player.MoveAsync(LeverPlace).ConfigureAwait(false);
            }
        }

        await HitAsync(gate, wolf, 2_000_000).ConfigureAwait(false);
        guardViews.TakeLog();
        await this.TouchAsync(guard, CastleSiegeBattle.LeverNumber).ConfigureAwait(false);
        await this.Battle.OperateGateAsync(guard, gate.Id, true).ConfigureAwait(false);
        Assert.That(guardViews.TakeLog(), Is.EqualTo(new[] { "gate Failed 0", $"gate operated Failed True {gate.Id}" }));
        await this.GoToAsync(DayOfWeek.Saturday, "22:05").ConfigureAwait(false);
        guardViews.TakeLog();
        await this.Battle.OperateGateAsync(guard, gate.Id, true).ConfigureAwait(false);
        Assert.That(guardViews.TakeLog(), Is.EqualTo(new[] { $"gate operated Failed True {gate.Id}" }));
    }

    /// <summary>SMS-21: a closed gate is in the way of a teleport, also before the battle.</summary>
    [Test]
    public async Task TeleportAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var gate = this.Find<CastleSiegeGate>(277);
        bool IsBlocked(int fromX, int fromY, int toX, int toY) => this.Battle.IsTeleportBlocked(gate.CurrentMap, new((byte)fromX, (byte)fromY), new((byte)toX, (byte)toY));
        Assert.That(IsBlocked(90, 160, 90, 163), Is.True);
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(IsBlocked(90, 163, 90, 160), Is.True);
        Assert.That(IsBlocked(90, 158, 92, 160), Is.False);
        Assert.That(IsBlocked(90, 163, 92, 166), Is.False);
        Assert.That(this.Battle.IsTeleportBlocked(this.World.SecondMap, new(90, 160), new(90, 163)), Is.False);
        var (guard, _) = await this.FightAsync("Guard", Owner, LeverPlace).ConfigureAwait(false);
        await this.TouchAsync(guard, CastleSiegeBattle.LeverNumber).ConfigureAwait(false);
        await this.Battle.OperateGateAsync(guard, gate.Id, true).ConfigureAwait(false);
        Assert.That(IsBlocked(90, 160, 90, 163), Is.False);
    }

    /// <summary>The tiles of a straight line, and whether they lead through the gate at (87, 161) to (92, 162).</summary>
    [TestCase(90, 160, 90, 163, true)]
    [TestCase(90, 161, 90, 161, true)]
    [TestCase(90, 158, 90, 161, true)]
    [TestCase(90, 162, 90, 170, true)]
    [TestCase(80, 160, 86, 163, false)]
    [TestCase(93, 160, 99, 163, false)]
    [TestCase(85, 160, 87, 163, true)]
    [TestCase(85, 160, 86, 163, false)]
    [TestCase(85, 161, 87, 163, true)]
    [TestCase(86, 160, 87, 159, false)]
    [TestCase(86, 160, 88, 162, true)]
    [TestCase(94, 161, 93, 163, false)]
    [TestCase(94, 163, 92, 161, true)]
    [TestCase(80, 150, 100, 151, false)]
    public void TeleportLine(int fromX, int fromY, int toX, int toY, bool isBlocked)
    {
        var (from, to) = (new Point((byte)fromX, (byte)fromY), new Point((byte)toX, (byte)toY));
        Assert.That((CastleSiegeRules.IsBetween((87, 161, 92, 162), from, to), CastleSiegeRules.IsBetween((87, 161, 92, 162), to, from)), Is.EqualTo((isBlocked, isBlocked)));
    }

    /// <summary>Exactly through a corner both tiles beside it count.</summary>
    [Test]
    public void Line()
    {
        Assert.That(CastleSiegeRules.GetLine(new(1, 1), new(2, 2)), Is.EqualTo(new[] { (1, 1), (2, 1), (1, 2), (2, 2) }));
        Assert.That(CastleSiegeRules.GetLine(new(5, 5), new(3, 6)), Is.EqualTo(new[] { (5, 5), (4, 5), (4, 6), (3, 6) }));
        Assert.That(CastleSiegeRules.GetLine(new(5, 5), new(5, 3)), Is.EqualTo(new[] { (5, 5), (5, 4), (5, 3) }));
        Assert.That(CastleSiegeRules.GetLine(new(5, 5), new(5, 5)), Is.EqualTo(new[] { (5, 5) }));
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

    /// <summary>Each level of the regeneration counts, from the first one.</summary>
    [TestCase(0, 1_000_000)]
    [TestCase(1, 1_015_000)]
    [TestCase(3, 1_045_000)]
    public async Task RegenerationLevelsAsync(byte level, int expected)
    {
        await this.StoreAsync((data, context) =>
        {
            var state = context.CreateNew<CastleSiegeNpcState>();
            (state.MonsterNumber, state.InstanceId, state.CurrentHp, state.RegenLevel) = (283, 1, 1_000_000, level);
            data.NpcStates.Add(state);
        }).ConfigureAwait(false);
        await this.PrepareAsync().ConfigureAwait(false);
        await this.TickAsync(5).ConfigureAwait(false);
        Assert.That(this.Find<CastleSiegeStatue>(283).CurrentHealth, Is.EqualTo(expected));
    }

    /// <summary>A gate which the host adds during the week stands there at the battle.</summary>
    [Test]
    public async Task LateGateAsync()
    {
        await this.GoToAsync(DayOfWeek.Friday, "12:00").ConfigureAwait(false);
        this.Settings.NpcDefinitions.Add(new Model.CastleSiegeNpcDefinition { Id = Guid.NewGuid(), MonsterDefinition = this.Settings.NpcDefinitions.First().MonsterDefinition, InstanceId = 3, SpawnX = 60, SpawnY = 161 });
        await this.PrepareAsync().ConfigureAwait(false);
        Assert.That(this.Battle.Npcs.OfType<CastleSiegeGate>().Count(), Is.EqualTo(3));
    }

    /// <summary>Another server shows the health of the structures as they stand on the server with the battle.</summary>
    [Test]
    public async Task HealthOnAnotherServerAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (wolf, _) = await this.FightAsync("Wolf", Wolves, new(60, 61)).ConfigureAwait(false);
        await HitAsync(this.Find<CastleSiegeGate>(277), wolf, 400_000).ConfigureAwait(false);
        var first = this.Game;
        this.StartGame(1);
        await this.PlugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        var (master, views) = await this.ComeAsync("Boss", Owner).ConfigureAwait(false);
        await this.Siege.ShowStructuresAsync(master, 277).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "structures 277/1 0+0 1500000/1900000 True, 277/2 0+0 1900000/1900000 True" }));
        await first.DisposeAsync().ConfigureAwait(false);
    }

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
        var statue = this.Find<CastleSiegeStatue>(283);
        await this.TickAsync(4).ConfigureAwait(false);
        Assert.That(statue.CurrentHealth, Is.EqualTo(1_000_000));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(statue.CurrentHealth, Is.EqualTo(1_030_000));
        await this.TickAsync(5).ConfigureAwait(false);
        Assert.That(statue.CurrentHealth, Is.EqualTo(1_060_000));

        // Outside the battle it's stored every two minutes.
        await this.TickAsync(109).ConfigureAwait(false);
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).NpcStates.Single(x => x.MonsterNumber == 283).CurrentHp, Is.EqualTo(1_000_000));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That((await this.LoadAsync().ConfigureAwait(false)).NpcStates.Single(x => x.MonsterNumber == 283).CurrentHp, Is.EqualTo(1_500_000));
    }

    /// <summary>What is bought changes the structures which stand there, and a new one appears at once.</summary>
    [Test]
    public async Task BoughtStructuresAsync()
    {
        await this.StoreAsync((data, context) =>
        {
            foreach (var (number, instance, health, regeneration) in new[] { (277, 1, 0, 0), (277, 2, 1_900_000, 0), (283, 1, 1_000_000, 2) })
            {
                var state = context.CreateNew<CastleSiegeNpcState>();
                (state.MonsterNumber, state.InstanceId, state.CurrentHp, state.RegenLevel) = ((short)number, (byte)instance, health, (byte)regeneration);
                data.NpcStates.Add(state);
            }
        }).ConfigureAwait(false);
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        await this.PrepareAsync().ConfigureAwait(false);
        Assert.That(this.Battle.Npcs.OfType<CastleSiegeGate>(), Has.Exactly(1).Items);
        var (master, _) = await this.ComeAsync("Boss", Owner, money: 1_000_000_000).ConfigureAwait(false);
        await TalkAsync(master, Guardsman).ConfigureAwait(false);
        await this.Siege.BuyStructureAsync(master, 277, 1).ConfigureAwait(false);
        var bought = this.Battle.Npcs.OfType<CastleSiegeGate>().Single(x => x.Runtime.Definition.InstanceId == 1);
        Assert.That((bought.CurrentHealth, bought.IsBlocking, bought.CurrentMap.Terrain.WalkMap[90, 161]), Is.EqualTo((1_900_000, true, false)));
        for (byte slot = 12; slot < 14; slot++)
        {
            var jewel = ModelBuilder.Item(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 31, Width = 1, Height = 1, Durability = 1 });
            Assert.That(await master.Inventory!.AddItemAsync(slot, jewel).ConfigureAwait(false), Is.True);
        }

        // The health of the structure on the map counts, not the stored one.
        var statue = this.Find<CastleSiegeStatue>(283);
        await this.TickAsync(5).ConfigureAwait(false);
        await this.Siege.UpgradeStructureAsync(master, 283, 1, CastleSiegeUpgradeType.Life, 1).ConfigureAwait(false);
        await this.Siege.UpgradeStructureAsync(master, 283, 1, CastleSiegeUpgradeType.Defense, 1).ConfigureAwait(false);
        Assert.That((statue.CurrentHealth, statue.MaximumHealth, statue.Attributes[Stats.DefenseBase]), Is.EqualTo((1_730_000, 2_200_000, 180f)));
        Assert.That(statue.Runtime.PersistedState!.CurrentHp, Is.EqualTo(1_730_000));
        await this.Siege.RepairStructureAsync(master, 283, 1).ConfigureAwait(false);
        Assert.That(statue.CurrentHealth, Is.EqualTo(2_200_000));
        Assert.That(this.Find<CastleSiegeStatue>(283), Is.SameAs(statue));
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
