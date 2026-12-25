// <copyright file="CastleSiegeEquipmentTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Pathfinding;
using Guild = HNMO.DataModel.Entities.Guild;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the life stones, the machines, the small map and what the winners get.</summary>
[TestFixture]
internal class CastleSiegeEquipmentTests : CastleSiegeBattleTestBase
{
    /// <summary>SMS-20: it's built in 60 seconds and heals 1 % each second then.</summary>
    [Test]
    public async Task LifeStoneAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (master, views) = await this.FightAsync("Wolf", Wolves, new(60, 60)).ConfigureAwait(false);
        var (near, _) = await this.FightAsync("Near", Wolves, new(63, 60), GuildPosition.NormalMember).ConfigureAwait(false);
        var (far, _) = await this.FightAsync("Far", Wolves, new(64, 60), GuildPosition.NormalMember).ConfigureAwait(false);
        var (bear, _) = await this.FightAsync("Bear", Bears, new(61, 60)).ConfigureAwait(false);
        Assert.That(await this.Battle.SetUpLifeStoneAsync(master).ConfigureAwait(false), Is.True);
        Assert.That(await this.Battle.SetUpLifeStoneAsync(master).ConfigureAwait(false), Is.False);
        var stone = this.Battle.Npcs.OfType<CastleSiegeLifeStone>().Single();
        Assert.That((stone.Position, stone.CurrentHealth, stone.Attributes[Stats.DefenseBase], stone.Side, stone.Kind), Is.EqualTo((new Point(60, 60), 10_000, 0f, CastleSiegeJoinSide.Attack1, CombatantKind.Monster)));
        Assert.That((stone.IsOnSideOf(near), stone.IsOnSideOf(bear)), Is.EqualTo((true, false)));
        foreach (var player in new[] { near, far, bear })
        {
            player.Attributes!.AddElement(new AttributeSystem.SimpleElement(5000 - player.Attributes[Stats.MaximumHealth], AttributeSystem.AggregateType.AddRaw), Stats.MaximumHealth);
            player.Attributes[Stats.CurrentHealth] = 4000;
        }

        views.TakeLog();
        await this.TickAsync(11).ConfigureAwait(false);
        Assert.That(stone.BuildTime, Is.Zero);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(stone.BuildTime, Is.EqualTo(1));
        await this.TickAsync(47).ConfigureAwait(false);
        Assert.That((stone.BuildTime, stone.IsActive, near.Attributes![Stats.CurrentHealth]), Is.EqualTo(((byte)4, false, 4000f)));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That((stone.BuildTime, stone.IsActive), Is.EqualTo(((byte)5, true)));
        Assert.That(new[] { near, far, bear }.Select(x => x.Attributes![Stats.CurrentHealth]), Is.EqualTo(new[] { 4050f, 4000f, 4000f }));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(near.Attributes[Stats.CurrentHealth], Is.EqualTo(4100));
        Assert.That(views.TakeLog().Where(x => x.StartsWith("life", StringComparison.Ordinal)), Is.EqualTo(Enumerable.Range(1, 5).Select(x => $"life stone {stone.Id} {x}")));

        // A destroyed one makes room for another one.
        await HitAsync(stone, near, 10_000).ConfigureAwait(false);
        Assert.That(stone.IsAlive, Is.True);
        await HitAsync(stone, bear, 10_000).ConfigureAwait(false);
        Assert.That(stone.IsAlive, Is.False);
        Assert.That(await this.Battle.SetUpLifeStoneAsync(master).ConfigureAwait(false), Is.True);
        var next = this.Battle.Npcs.OfType<CastleSiegeLifeStone>().Single();
        await this.EndAsync().ConfigureAwait(false);
        Assert.That((this.Battle.Npcs.OfType<CastleSiegeLifeStone>().Any(), next.CurrentMap.GetObjects().Contains(next)), Is.EqualTo((false, false)));
    }

    [Test]
    public async Task LifeStoneRefusedAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var (owner, _) = await this.FightAsync("Guard", Owner, new(60, 60), GuildPosition.NormalMember).ConfigureAwait(false);
        Assert.That(await this.Battle.SetUpLifeStoneAsync(owner).ConfigureAwait(false), Is.False);
        await this.BeginAsync().ConfigureAwait(false);
        await owner.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await owner.MoveAsync(new(60, 60)).ConfigureAwait(false);
        var (guest, _) = await this.FightAsync("Guest", 0, new(60, 60)).ConfigureAwait(false);
        Assert.That(await this.Battle.SetUpLifeStoneAsync(guest).ConfigureAwait(false), Is.False);
        owner.CurrentMap!.Terrain.SafezoneMap[60, 60] = true;
        Assert.That(await this.Battle.SetUpLifeStoneAsync(owner).ConfigureAwait(false), Is.False);
        owner.CurrentMap.Terrain.SafezoneMap[60, 60] = false;
        owner.CurrentMap.Terrain.ApplyTerrainAttribute(60, 60, (byte)TerrainAttributeType.Blocked, true);
        Assert.That(await this.Battle.SetUpLifeStoneAsync(owner).ConfigureAwait(false), Is.False);
        owner.CurrentMap.Terrain.ApplyTerrainAttribute(60, 60, (byte)TerrainAttributeType.Blocked, false);

        // Nothing else may stand there.
        await owner.MoveAsync(StatuePlace).ConfigureAwait(false);
        Assert.That(await this.Battle.SetUpLifeStoneAsync(owner).ConfigureAwait(false), Is.False);
        await owner.MoveAsync(new(60, 60)).ConfigureAwait(false);
        Assert.That(await this.Battle.SetUpLifeStoneAsync(owner).ConfigureAwait(false), Is.True);
    }

    [TestCase(1, true)]
    [TestCase(0, false)]
    public async Task LifeStoneItemAsync(byte level, bool isUsed)
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (master, _) = await this.FightAsync("Wolf", Wolves, new(60, 60)).ConfigureAwait(false);
        var item = new Model.Item { Id = Guid.NewGuid(), Definition = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 11, Width = 1, Height = 1, Durability = 1 }, Durability = 1, Level = level };
        Assert.That(await master.Inventory!.AddItemAsync(20, item).ConfigureAwait(false), Is.True);
        var handler = new CastleSiegeLifeStoneConsumeHandlerPlugIn();
        Assert.That((handler.Key.Group, handler.Key.Number), Is.EqualTo((13, 11)));
        Assert.That(await handler.ConsumeItemAsync(master, item, null, default).ConfigureAwait(false), Is.EqualTo(isUsed));
        Assert.That(this.Battle.Npcs.OfType<CastleSiegeLifeStone>().Any(), Is.EqualTo(isUsed));
    }

    [Test]
    public async Task MachineAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (wolf, views) = await this.FightAsync("Wolf", Wolves, AttackMachinePlace).ConfigureAwait(false);
        var (guard, guardViews) = await this.FightAsync("Guard", Owner, new(102, 100)).ConfigureAwait(false);
        var (_, farViews) = await this.FightAsync("Far", Owner, new(107, 100)).ConfigureAwait(false);
        var (_, friendViews) = await this.FightAsync("Friend", Wolves, new(101, 100)).ConfigureAwait(false);
        var (attack, defense) = (this.Find<NonPlayerCharacter>(221).Id, this.Find<NonPlayerCharacter>(222).Id);
        views.TakeLog();
        guardViews.TakeLog();
        await this.TouchAsync(wolf, 221).ConfigureAwait(false);
        await this.Battle.FireAsync(wolf, attack, 0).ConfigureAwait(false);
        await this.Battle.FireAsync(wolf, attack, 3).ConfigureAwait(false);
        await this.Battle.FireAsync(wolf, defense, 1).ConfigureAwait(false);
        await this.Battle.FireAsync(wolf, wolf.Id, 1).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"machine True Attack {attack}", $"machine used False {attack} Attack 0,0", $"machine used False {attack} Attack 0,0", $"machine used False {defense} Defense 0,0" }));
        await this.Battle.FireAsync(wolf, attack, 1).ConfigureAwait(false);
        await this.Battle.FireAsync(wolf, attack, 1).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"machine used True {attack} Attack 100,100", $"machine used False {attack} Attack 0,0" }));
        Assert.That(guardViews.TakeLog(), Is.EqualTo(new[] { $"machine used True {attack} Attack 100,100", "shot Attack 100,100" }));
        Assert.That((farViews.TakeLog().Contains("shot Attack 100,100"), friendViews.TakeLog().Contains("shot Attack 100,100")), Is.EqualTo((false, true)));
        this.World.Clock.Advance(1499);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(guardViews.TakeLog(), Is.Empty);
        this.World.Clock.Advance(1);
        List<string> log = [];
        for (var i = 0; i < 200 && log.Count == 0; i++)
        {
            await Task.Delay(10).ConfigureAwait(false);
            log.AddRange(guardViews.TakeLog());
        }

        Assert.That(log, Has.Some.StartsWith("me hit"));
        Assert.That(friendViews.TakeLog(), Has.None.StartsWith("me hit"));
        await this.Battle.FireAsync(wolf, attack, 1).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Does.Contain($"machine used True {attack} Attack 100,100"));

        // Too far away, or without the dialog, nothing works.
        await wolf.MoveAsync(new(80, 94)).ConfigureAwait(false);
        views.TakeLog();
        await this.Battle.FireAsync(wolf, attack, 1).ConfigureAwait(false);
        await CloseAsync(wolf).ConfigureAwait(false);
        await this.TouchAsync(wolf, 221).ConfigureAwait(false);
        Assert.That(wolf.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        await wolf.MoveAsync(AttackMachinePlace).ConfigureAwait(false);
        await this.Battle.FireAsync(wolf, attack, 1).ConfigureAwait(false);
        Assert.That(views.TakeLog().Where(x => x.StartsWith("machine", StringComparison.Ordinal)), Is.EqualTo(new[] { $"machine used False {attack} Attack 0,0", $"machine False Attack {attack}", $"machine used False {attack} Attack 0,0" }));
        await this.TouchAsync(guard, 222).ConfigureAwait(false);
        Assert.That(guard.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    [Test]
    public async Task MachineSidesAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (wolf, wolfViews) = await this.FightAsync("Wolf", Wolves, DefenseMachinePlace).ConfigureAwait(false);
        var (guard, guardViews) = await this.FightAsync("Guard", Ally, DefenseMachinePlace, GuildPosition.NormalMember).ConfigureAwait(false);
        var id = this.Find<NonPlayerCharacter>(222).Id;
        wolfViews.TakeLog();
        await this.TouchAsync(wolf, 222).ConfigureAwait(false);
        await this.TouchAsync(guard, 222).ConfigureAwait(false);
        await this.Battle.FireAsync(guard, id, 1).ConfigureAwait(false);
        Assert.That(wolfViews.TakeLog(), Is.EqualTo(new[] { $"machine False Defense {id}", $"machine used True {id} Defense 60,60" }));
        Assert.That(guardViews.TakeLog()[^2..], Is.EqualTo(new[] { $"machine True Defense {id}", $"machine used True {id} Defense 60,60" }));
    }

    /// <summary>A machine has one operator, until the dialog is closed. Who sees it learns about each shot.</summary>
    [Test]
    public async Task MachineOperatorAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (first, firstViews) = await this.FightAsync("Wolf", Wolves, AttackMachinePlace).ConfigureAwait(false);
        var (second, secondViews) = await this.FightAsync("Bear", Bears, AttackMachinePlace).ConfigureAwait(false);
        var id = this.Find<NonPlayerCharacter>(221).Id;
        await this.TouchAsync(first, 221).ConfigureAwait(false);
        secondViews.TakeLog();
        await this.TouchAsync(second, 221).ConfigureAwait(false);
        await this.Battle.FireAsync(first, id, 1).ConfigureAwait(false);
        Assert.That(secondViews.TakeLog(), Is.EqualTo(new[] { $"machine False Attack {id}", $"machine used True {id} Attack 100,100" }));
        await CloseAsync(first).ConfigureAwait(false);
        await this.TouchAsync(second, 221).ConfigureAwait(false);
        Assert.That(secondViews.TakeLog(), Does.Contain($"machine True Attack {id}"));
        firstViews.TakeLog();
        await this.TouchAsync(first, 221).ConfigureAwait(false);
        Assert.That(firstViews.TakeLog(), Is.EqualTo(new[] { $"machine False Attack {id}" }));
    }

    [Test]
    public async Task MiniMapAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (wolf, views) = await this.FightAsync("Wolf", Wolves, new(60, 61)).ConfigureAwait(false);
        await this.FightAsync("Wolf2", Wolves, new(62, 63), GuildPosition.NormalMember).ConfigureAwait(false);
        var (_, guardViews) = await this.FightAsync("Ally", Ally, new(64, 65)).ConfigureAwait(false);
        var (_, ownerViews) = await this.FightAsync("Owner", Owner, new(66, 67)).ConfigureAwait(false);
        var (_, absent) = await this.ComeAsync("Owner2", Owner).ConfigureAwait(false);
        await HitAsync(this.Find<CastleSiegeGate>(277), wolf, 5_000_000).ConfigureAwait(false);
        await this.TickAsync(6).ConfigureAwait(false);
        List<string> Take(PlayerViews x) => [.. x.TakeLog().Where(line => line.StartsWith("map ", StringComparison.Ordinal))];
        var log = Take(views);
        Assert.That(log, Has.Count.EqualTo(4));
        Assert.That(log[0], Is.EqualTo("map players 60,61 62,63").Or.EqualTo("map players 62,63 60,61"));
        Assert.That(log[1], Is.EqualTo("map npcs gate 120,161 statue 95,130"));
        Assert.That(Take(ownerViews)[^2..], Is.EqualTo(new[] { "map players 64,65 66,67", "map npcs gate 120,161 statue 95,130" }).Or.EqualTo(new[] { "map players 66,67 64,65", "map npcs gate 120,161 statue 95,130" }));
        Assert.That(Take(guardViews).Concat(Take(absent)), Is.Empty);
        await this.EndAsync().ConfigureAwait(false);
        await this.TickAsync(6).ConfigureAwait(false);
        Assert.That(Take(views), Is.Empty);
    }

    [Test]
    public async Task EffectsAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var (guard, _) = await this.FightAsync("Guard", Ally, new(60, 60)).ConfigureAwait(false);
        var (bear, _) = await this.FightAsync("Bear", Bears, new(60, 60)).ConfigureAwait(false);
        var (guest, _) = await this.FightAsync("Guest", 0, new(60, 60)).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That((guard.HasEffect(14), bear.HasEffect(16), guest.MagicEffectList.ActiveEffects.Count), Is.EqualTo((true, true, 0)));
        Assert.That(guard.MagicEffectList.ActiveEffects.Select(x => (x.Definition.InformObservers, x.Definition.StopByDeath, x.Definition.SendDuration)), Is.EqualTo(new[] { (true, false, false) }));
        Assert.That(guard.MagicEffectList.ActiveEffects.Select(x => (x.Duration, x.Definition.SubType)), Is.EqualTo(new[] { (TimeSpan.FromDays(7), (byte)0) }));
        Assert.That(await bear.WarpToAsync(this.World.SecondMap.Definition.ExitGates.First()).ConfigureAwait(false), Is.True);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That((guard.HasEffect(14), bear.HasEffect(16), this.Battle.GetSide(bear)), Is.EqualTo((true, false, CastleSiegeJoinSide.None)));
        await this.BeginAsync().ConfigureAwait(false);
        await guard.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.EndAsync().ConfigureAwait(false);
        Assert.That(guard.HasEffect(14), Is.True);
        await this.GoToAsync(DayOfWeek.Saturday, "22:05").ConfigureAwait(false);
        Assert.That(guard.HasEffect(14), Is.False);
    }

    [Test]
    public async Task RewardsAsync()
    {
        var reward = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 21, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(reward);
        (this.Settings.RewardItemDefinition, this.Settings.ParticipantRewardMinSeconds, this.Settings.GuildScoreCastleSiege, this.Settings.GuildScoreCastleSiegeMembers) = (reward, 60, 70, 30);
        List<(uint Guild, int Score)> scores = [];
        this.World.Servers.Answers["IncreaseGuildScoreAsync"] = x =>
        {
            scores.Add(((uint)x[0]!, (int)x[1]!));
            return null;
        };
        await this.BeginAsync().ConfigureAwait(false);
        var (guard, _) = await this.FightAsync("Guard", Ally, new(60, 60), GuildPosition.NormalMember).ConfigureAwait(false);
        var (wolf, _) = await this.FightAsync("Wolf", Wolves, new(60, 60)).ConfigureAwait(false);
        var (guest, _) = await this.FightAsync("Guest", 0, new(60, 60)).ConfigureAwait(false);
        var (gone, _) = await this.FightAsync("Gone", Owner, new(60, 60)).ConfigureAwait(false);
        var (early, _) = await this.FightAsync("Early", Owner, new(60, 60)).ConfigureAwait(false);
        await this.TickAsync(58).ConfigureAwait(false);
        var (goneId, earlyId) = (gone.SelectedCharacter!.Id, early.SelectedCharacter!.Id);
        await early.DisconnectAsync().ConfigureAwait(false);
        await this.TickAsync(2).ConfigureAwait(false);
        await gone.DisconnectAsync().ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        await this.GoToAsync(DayOfWeek.Saturday, "21:59:01").ConfigureAwait(false);
        var (late, _) = await this.FightAsync("Late", Owner, new(60, 60)).ConfigureAwait(false);

        // Nobody of this guild is there, so its score is stored directly.
        var getId = this.World.Servers.Answers["GetGuildIdAsync"];
        var ally = this.Siege.Guilds.Single(x => x.GuildName == "Ally").GuildId;
        this.World.Servers.Answers["GetGuildIdAsync"] = x => (Guid)x[0]! == ally ? 0u : getId(x);
        await this.EndAsync().ConfigureAwait(false);
        int Count(Player x) => x.Inventory!.Items.Count(item => item.Definition == reward);
        Assert.That((Count(guard), Count(wolf), Count(late), Count(guest)), Is.EqualTo((1, 1, 0, 0)));
        using var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.World.Configuration);
        Assert.That((await context.GetAsync<CastleSiegePendingReward>().ConfigureAwait(false)).Select(x => (x.CharacterId, x.ItemDefinitionId)), Is.EqualTo(new[] { (goneId, reward.Id) }));
        Assert.That(earlyId, Is.Not.EqualTo(goneId));
        Assert.That(scores, Is.EqualTo(new[] { (Owner, 70) }));
        using var guilds = this.World.PersistenceContextProvider.CreateNewGuildContext();
        Assert.That((await guilds.GetByIdAsync<Guild>(ally).ConfigureAwait(false))!.Score, Is.EqualTo(30));
        await this.TickAsync(3).ConfigureAwait(false);
        Assert.That((Count(guard), scores.Count), Is.EqualTo((1, 1)));
    }

    /// <summary>The score of a guild from which nobody is there is really stored.</summary>
    [Test]
    public async Task ScoreIsStoredAsync()
    {
        var saves = this.WatchSaves();
        saves.HasTypedContexts = true;
        await this.ReplaceGameAsync(0).ConfigureAwait(false);
        (this.Settings.GuildScoreCastleSiege, this.Settings.GuildScoreCastleSiegeMembers) = (1, 0);
        await this.BeginAsync().ConfigureAwait(false);
        this.World.Servers.Answers["GetGuildIdAsync"] = _ => 0u;
        saves.Log.Clear();
        await this.EndAsync().ConfigureAwait(false);
        Assert.That(
            saves.Log.SkipWhile(x => x != nameof(IPersistenceContextProvider.CreateNewGuildContext)).TakeWhile(x => x != nameof(IDisposable.Dispose)),
            Is.EqualTo(new[] { "CreateNewGuildContext", "GetByIdAsync", "SaveChangesAsync" }));
        Assert.That(saves.Log.Count(x => x == nameof(IPersistenceContextProvider.CreateNewGuildContext)), Is.EqualTo(1), "The other guilds get nothing.");
    }
}
