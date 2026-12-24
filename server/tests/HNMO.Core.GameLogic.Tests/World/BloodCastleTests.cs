// <copyright file="BloodCastleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the blood castle.</summary>
[TestFixture]
internal class BloodCastleTests : MiniGameRunTestBase
{
    private static readonly Point Statue = new(12, 13);
    private Model.ItemDefinition _weapon = null!;
    private Model.MonsterDefinition _archangel = null!;

    /// <summary>Makes the weapon and the archangel.</summary>
    [SetUp]
    public void SetUpWeapon()
    {
        this._weapon = new() { Id = Guid.NewGuid(), Group = 13, Number = 19, Name = "Weapon", Width = 1, Height = 2, Durability = 1, IsQuestItem = true };
        this.World.Configuration.Items.Add(this._weapon);
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this._archangel = Npc(232);
        this._archangel.ObjectKind = NpcObjectKind.PassiveNpc;
        this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = this._archangel, X1 = 11, X2 = 11, Y1 = 11, Y2 = 11, Quantity = 1 });
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, BloodCastleArchangelTalkPlugIn>();
    }

    /// <summary>The way to the statue, with the numbers of the vector: four players in the fifth castle.</summary>
    [Test]
    public async Task ProgressAsync()
    {
        this.Spawn(120, SpawnTrigger.OnceAtEventStart, quantity: 160);
        var definition = this.DefineCastle(5);
        var (player, views, game) = await this.JoinAsync(definition, "P1").ConfigureAwait(false);
        for (var i = 2; i <= 4; i++)
        {
            await this.JoinAsync(definition, $"P{i}").ConfigureAwait(false);
        }

        await this.BeginAsync(game).ConfigureAwait(false);
        Assert.That(States(views), Is.EqualTo(new[] { "castle Started 1200 0/0 " }));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(States(views), Is.EqualTo(new[] { "castle GateNotDestroyed 1199 0/160 " }));
        var monsters = game.Map.GetObjects().OfType<Monster>().ToList();
        foreach (var monster in monsters.Take(159))
        {
            await KillAsync(monster, player).ConfigureAwait(false);
        }

        await this.TickAsync().ConfigureAwait(false);
        Assert.That(States(views), Is.EqualTo(new[] { "castle GateNotDestroyed 1198 159/160 " }));
        await KillAsync(monsters[159], player).ConfigureAwait(false);
        await KillAsync(await this.FindAsync(game, 131).ConfigureAwait(false), player).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(States(views), Is.EqualTo(new[] { "castle GateDestroyed 1197 0/8 " }));
    }

    /// <summary>The statue leaves the weapon. Whoever takes it and brings it to the archangel wins with its party.</summary>
    [Test]
    public async Task VictoryAsync([Values] bool isInParty)
    {
        var definition = this.DefineCastle(1);
        definition.Rewards.Add(new Model.MiniGameReward { Id = Guid.NewGuid(), RewardType = MiniGameRewardType.Score, RewardAmount = 400, RequiredSuccess = MiniGameSuccessFlags.Winner });
        var (winner, views, game) = await this.JoinAsync(definition, "Winner").ConfigureAwait(false);
        var (other, otherViews, _) = await this.JoinAsync(definition, "Other").ConfigureAwait(false);
        if (isInParty)
        {
            Assert.That(this.Game.PartyManager.CreateParty(other, winner), Is.Not.Null);
        }

        var drop = await this.DestroyStatueAsync(game, winner).ConfigureAwait(false);
        Assert.That((drop.Position, drop.Owners, (int)drop.Item.Level), Is.EqualTo((Statue, (IReadOnlyCollection<object>?)null, (int)drop.Item.Level)));
        Assert.That((int)drop.Item.Level, Is.InRange(0, 2));
        Assert.That(otherViews.TakeLog(), Does.Contain("GoldenCenter: " + string.Format(PlayerMessage.Culture, PlayerMessage.BloodCastleCrystalStatusDestroyed, "Winner")));

        await this.TalkAsync(game, winner).ConfigureAwait(false);
        Assert.That((game.Winner, string.Join('|', Dialogs(views)), winner.PlayerState.CurrentState), Is.EqualTo(((Player?)null, "dialog 1 24", PlayerState.EnteredWorld)));
        await TakeAsync(winner, drop).ConfigureAwait(false);
        Assert.That(otherViews.TakeLog(), Does.Contain("GoldenCenter: " + string.Format(PlayerMessage.Culture, PlayerMessage.BloodCastleArchangelAquiredMessageFormat, "Winner", "Weapon")));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(States(otherViews).Single(), Does.EndWith($" Winner{drop.Item.Level}"));

        await this.TalkAsync(game, other).ConfigureAwait(false);
        Assert.That(game.Winner, Is.Null);
        await this.TalkAsync(game, winner).ConfigureAwait(false);
        Assert.That((game.Winner, HasWeapon(winner), winner.PlayerState.CurrentState), Is.EqualTo((winner, false, PlayerState.EnteredWorld)));
        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        await this.TalkAsync(game, other).ConfigureAwait(false);
        var log = views.TakeLog();
        Assert.That(log.Where(x => x.StartsWith("dialog", StringComparison.Ordinal)), Is.EqualTo(new[] { "dialog 1 23" }));
        Assert.That(log.Where(x => x.StartsWith("castle", StringComparison.Ordinal)).TakeLast(2), Is.EqualTo(new[] { "castle Ended 1199 0/0 ", "castle result True Winner 400 0 0" }));
        var otherLog = otherViews.TakeLog();
        Assert.That(otherLog.Last(x => x.StartsWith("castle", StringComparison.Ordinal)), Is.EqualTo("castle result True Other 0 0 0"));
        Assert.That(otherLog.Where(x => x.StartsWith("dialog", StringComparison.Ordinal)), Is.EqualTo(new[] { "dialog 1 24", "dialog 1 46" }));
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>Whoever dies, leaves or loses the connection loses the weapon, and somebody else can go on.</summary>
    [TestCase("death")]
    [TestCase("connection")]
    [TestCase("warp")]
    public async Task LoseWeaponAsync(string how)
    {
        var definition = this.DefineCastle(1);
        var (player, views, game) = await this.JoinAsync(definition, "First").ConfigureAwait(false);
        var (other, _, _) = await this.JoinAsync(definition, "Second").ConfigureAwait(false);
        await TakeAsync(player, await this.DestroyStatueAsync(game, player).ConfigureAwait(false)).ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        var place = player.Position;
        views.TakeLog();
        await (how switch
        {
            "death" => player.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), other),
            "connection" => player.DisconnectAsync(),
            _ => LeaveAsync(),
        }).ConfigureAwait(false);
        await this.UntilAsync(() => Drops(game).Length == 1).ConfigureAwait(false);
        Assert.That(character.Inventory!.Items.Any(x => x.Definition == this._weapon), Is.False);
        Assert.That(Drops(game).Single().Position, Is.EqualTo(place));
        if (how == "warp")
        {
            Assert.That(States(views), Is.EqualTo(new[] { "castle Ended 1200 0/0 " }));
        }

        await TakeAsync(other, Drops(game).Single()).ConfigureAwait(false);
        await this.TalkAsync(game, other).ConfigureAwait(false);
        Assert.That(game.Winner, Is.SameAs(other));

        async ValueTask LeaveAsync() => await player.WarpToAsync(this.World.SecondMap.Definition.ExitGates.First(x => x.IsSpawnGate)).ConfigureAwait(false);
    }

    /// <summary>The weapon is taken away at the end, also without a winner. Then nobody has won.</summary>
    [Test]
    public async Task WeaponAfterTheEndAsync()
    {
        var (player, views, game) = await this.JoinAsync(this.DefineCastle(1)).ConfigureAwait(false);
        await TakeAsync(player, await this.DestroyStatueAsync(game, player).ConfigureAwait(false)).ConfigureAwait(false);
        game.FinishEvent();
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        await this.TalkAsync(game, player).ConfigureAwait(false);
        var log = views.TakeLog();
        Assert.That((game.Winner, HasWeapon(player), Drops(game).Length), Is.EqualTo(((Player?)null, false, 0)));
        Assert.That(log.Where(x => x.StartsWith("dialog", StringComparison.Ordinal)), Is.EqualTo(new[] { "dialog 1 24" }));
        Assert.That(log.Last(x => x.StartsWith("castle", StringComparison.Ordinal)), Does.StartWith("castle result False "));
    }

    /// <summary>The settings can name another NPC. Elsewhere the archangel is an NPC like all others.</summary>
    [TestCase(null, 232, true)]
    [TestCase(300, 232, false)]
    [TestCase(300, 300, true)]
    [TestCase(null, 300, false)]
    public async Task WhichNpcAsync(int? configured, int number, bool isAnswered)
    {
        var (player, _, game) = await this.JoinAsync(this.DefineCastle(1)).ConfigureAwait(false);
        var plugIn = new BloodCastleArchangelTalkPlugIn { Configuration = new() { Npc = configured is { } x ? Npc((short)x) : null } };
        var args = new NpcTalkEventArgs();
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), Npc((short)number), game.Map);
        await plugIn.PlayerTalksToNpcAsync(player, npc, args).ConfigureAwait(false);
        Assert.That((args.HasBeenHandled, args.LeavesDialogOpen), Is.EqualTo((isAnswered, false)));
        var outside = await this.EnterAsync("Outside").ConfigureAwait(false);
        args = new();
        await plugIn.PlayerTalksToNpcAsync(outside, npc, args).ConfigureAwait(false);
        Assert.That(args.HasBeenHandled, Is.False);
    }

    private static string[] States(PlayerViews views) => [.. views.TakeLog().Where(x => x.StartsWith("castle", StringComparison.Ordinal))];

    private static string[] Dialogs(PlayerViews views) => [.. views.TakeLog().Where(x => x.StartsWith("dialog", StringComparison.Ordinal))];

    private static DroppedItem[] Drops(MiniGameContext game) => [.. game.Map.GetObjects().OfType<DroppedItem>()];

    private static async Task TakeAsync(Player player, DroppedItem drop)
    {
        await new PickupItemAction().PickupItemAsync(player, drop.Id).ConfigureAwait(false);
        Assert.That(HasWeapon(player), Is.True);
    }

    private static bool HasWeapon(Player player) => player.Inventory!.Items.Any(x => x.Definition is { Group: 13, Number: 19 });

    private async Task TalkAsync(MiniGameContext game, Player player)
        => await new TalkNpcAction().TalkToNpcAsync(player, game.Map.GetObjects().OfType<NonPlayerCharacter>().Single(x => x.Definition == this._archangel)).ConfigureAwait(false);

    private async Task TickAsync()
    {
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);
    }

    private async Task<AttackableNpcBase> FindAsync(MiniGameContext game, short number)
    {
        AttackableNpcBase? result = null;
        await this.UntilAsync(() => (result = game.Map.GetObjects().OfType<AttackableNpcBase>().FirstOrDefault(x => x.Definition.Number == number)) is not null).ConfigureAwait(false);
        return result!;
    }

    private async Task<DroppedItem> DestroyStatueAsync(HostedMiniGame game, Player player)
    {
        await this.BeginAsync(game).ConfigureAwait(false);
        await KillAsync(await this.FindAsync(game, 132).ConfigureAwait(false), player).ConfigureAwait(false);
        await this.UntilAsync(() => Drops(game).Length == 1).ConfigureAwait(false);
        return Drops(game).Single();
    }

    private Model.MiniGameDefinition DefineCastle(byte level)
    {
        var (gate, sorcerer) = (Npc(131), Npc(124));
        gate.ObjectKind = NpcObjectKind.Destructible;
        var result = this.Define(MiniGameType.BloodCastle, x => (x.GameLevel, x.MapCreationPolicy) = (level, MiniGameMapCreationPolicy.Shared));
        if (level == 1)
        {
            // Here the statue stands from the beginning.
            var statue = Npc(132);
            statue.ObjectKind = NpcObjectKind.Destructible;
            this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = statue, X1 = Statue.X, X2 = Statue.X, Y1 = Statue.Y, Y2 = Statue.Y, Quantity = 1, SpawnTrigger = SpawnTrigger.OnceAtEventStart });
            return result;
        }

        var area = new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = gate, X1 = 90, X2 = 90, Y1 = 90, Y2 = 90, Quantity = 1, SpawnTrigger = SpawnTrigger.ManuallyForEvent };
        result.ChangeEvents.Add(new Model.MiniGameChangeEvent { Id = Guid.NewGuid(), Index = 0, Target = KillTarget.AnyObject });
        result.ChangeEvents.Add(new Model.MiniGameChangeEvent { Id = Guid.NewGuid(), Index = 1, Target = KillTarget.AnyMonster, NumberOfKills = 40, MultiplyKillsByPlayers = true, SpawnArea = area });
        result.ChangeEvents.Add(new Model.MiniGameChangeEvent { Id = Guid.NewGuid(), Index = 2, Target = KillTarget.Specific, TargetDefinition = gate, NumberOfKills = 1 });
        result.ChangeEvents.Add(new Model.MiniGameChangeEvent { Id = Guid.NewGuid(), Index = 3, Target = KillTarget.Specific, TargetDefinition = sorcerer, NumberOfKills = 2, MultiplyKillsByPlayers = true });
        return result;
    }
}
