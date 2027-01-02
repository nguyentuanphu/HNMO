// <copyright file="Batch102BloodCastleAndDevilSquareTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 102: full end-to-end Blood Castle and Devil Square runs from entry ticket check
/// through mid-event disconnect and death to single reward delivery and return to town.
/// </summary>
[TestFixture]
internal sealed class Batch102BloodCastleAndDevilSquareTests : MiniGameRunTestBase
{
    private const byte TicketSlot = 12;
    private Model.ItemDefinition _weapon = null!;
    private Model.ItemDefinition _bcTicket = null!;
    private Model.ItemDefinition _dsTicket = null!;
    private Model.MonsterDefinition _archangel = null!;

    /// <summary>Sets up Blood Castle weapon, Archangel NPC, and event tickets.</summary>
    [SetUp]
    public void SetUpEvents()
    {
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });

        this._weapon = new() { Id = Guid.NewGuid(), Group = 13, Number = 19, Name = "ArchangelWeapon", Width = 1, Height = 2, Durability = 1, IsQuestItem = true };
        this._bcTicket = new() { Id = Guid.NewGuid(), Group = 13, Number = 18, Name = "InvisibilityCloak", Width = 1, Height = 1, Durability = 1 };
        this._dsTicket = new() { Id = Guid.NewGuid(), Group = 14, Number = 19, Name = "DevilsInvitation", Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(this._weapon);
        this.World.Configuration.Items.Add(this._bcTicket);
        this.World.Configuration.Items.Add(this._dsTicket);

        this._archangel = Npc(232);
        this._archangel.ObjectKind = NpcObjectKind.PassiveNpc;
        this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea
        {
            Id = Guid.NewGuid(),
            GameMap = this.EventMap,
            MonsterDefinition = this._archangel,
            X1 = 11,
            X2 = 11,
            Y1 = 11,
            Y2 = 11,
            Quantity = 1,
        });
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, BloodCastleArchangelTalkPlugIn>();
    }

    /// <summary>Blood Castle: entry guard keeps ticket, disconnect &amp; death mid-event, single reward, return to town.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BloodCastleFromTicketToRewardAndTownAsync()
    {
        var definition = this.Define(MiniGameType.BloodCastle, d =>
        {
            d.Name = "Blood Castle 1";
            d.GameLevel = 1;
            d.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
            d.TicketItem = this._bcTicket;
            d.TicketItemLevel = 1;
            d.EntranceFee = 10_000;
            d.GameDuration = TimeSpan.FromMinutes(1);
            d.Rewards.Add(new Model.MiniGameReward
            {
                Id = Guid.NewGuid(),
                RewardType = MiniGameRewardType.Money,
                RewardAmount = 50_000,
                RequiredSuccess = MiniGameSuccessFlags.Winner,
            });
            d.GameDuration = TimeSpan.FromMinutes(1);
            d.Rewards.Add(new Model.MiniGameReward
            {
                Id = Guid.NewGuid(),
                RewardType = MiniGameRewardType.Score,
                RewardAmount = 400,
                RequiredSuccess = MiniGameSuccessFlags.Winner,
            });
        });

        var gate = Npc(131);
        gate.ObjectKind = NpcObjectKind.Destructible;
        this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = gate, X1 = 12, X2 = 12, Y1 = 12, Y2 = 12, Quantity = 1 });

        var statue = Npc(132);
        statue.ObjectKind = NpcObjectKind.Destructible;
        this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = statue, X1 = 12, X2 = 12, Y1 = 13, Y2 = 13, Quantity = 1 });

        // Ticket preservation: when entry is refused (missing Zen fee / event closed), ticket stays in inventory.
        var bystander = await this.EnterAsync("Bystander").ConfigureAwait(false);
        var keptTicket = ModelBuilder.Item(this._bcTicket);
        keptTicket.Level = 1;
        Assert.That(await bystander.Inventory!.AddItemAsync(TicketSlot, keptTicket).ConfigureAwait(false), Is.True);
        var enterAction = new EnterMiniGameAction();
        await enterAction.TryEnterMiniGameAsync(bystander, MiniGameType.BloodCastle, 1, TicketSlot).ConfigureAwait(false);
        Assert.That(bystander.Inventory.GetItem(TicketSlot), Is.SameAs(keptTicket), "Ticket must not be lost when event entry is refused.");

        // Three players enter the Blood Castle.
        var (winner, _, game) = await this.JoinAsync(definition, "BCWinner").ConfigureAwait(false);
        var (leaver, _, _) = await this.JoinAsync(definition, "BCLeaver").ConfigureAwait(false);
        var (fallen, _, _) = await this.JoinAsync(definition, "BCFallen").ConfigureAwait(false);
        var winnerZenBefore = winner.Money;

        await this.BeginAsync(game, Minute).ConfigureAwait(false);

        // One player disconnects mid-event.
        await leaver.DisconnectAsync().ConfigureAwait(false);

        // One player dies mid-event.
        await fallen.TakeHitAsync(new HitResult(new HitInfo(5_000, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(fallen.IsAlive, Is.False);

        // Winner destroys gate & statue, grabs weapon, delivers to Archangel.
        await KillAsync(game.Map.GetObjects().OfType<AttackableNpcBase>().Single(n => n.Definition.Number == 131), winner).ConfigureAwait(false);
        var statueNpc = game.Map.GetObjects().OfType<AttackableNpcBase>().Single(n => n.Definition.Number == 132);
        await KillAsync(statueNpc, winner).ConfigureAwait(false);

        DroppedItem? drop = null;
        await this.UntilAsync(() => (drop = game.Map.GetObjects().OfType<DroppedItem>().FirstOrDefault(d => d.Item.Definition == this._weapon)) is not null).ConfigureAwait(false);
        await winner.MoveAsync(drop!.Position).ConfigureAwait(false);
        await new PickupItemAction().PickupItemAsync(winner, drop.Id).ConfigureAwait(false);
        Assert.That(winner.Inventory!.Items.Any(i => i.Definition == this._weapon), Is.True);

        var archangel = game.Map.GetObjects().OfType<NonPlayerCharacter>().Single(n => n.Definition.Number == 232);
        await winner.MoveAsync(archangel.Position).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(winner, archangel).ConfigureAwait(false);
        Assert.That(game.Winner, Is.SameAs(winner));

        // Second talk must NOT trigger a second reward.
        await new TalkNpcAction().TalkToNpcAsync(winner, archangel).ConfigureAwait(false);

        await this.UntilAsync(() => game.State == MiniGameState.Ended).ConfigureAwait(false);
        Assert.That(winner.Money, Is.EqualTo(winnerZenBefore + 50_000), "Winner must receive reward exactly once.");

        // After exit countdown (two 30s phases), Blood Castle disposes and returns survivors to town.
        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.UntilAsync(() =>
        {
            _ = winner.ClientReadyAfterMapChangeAsync().AsTask();
            return winner.CurrentMap is { } map && map != game.Map;
        }, "Winner returned to town.").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(game.State, Is.EqualTo(MiniGameState.Disposed));
            Assert.That(winner.CurrentMiniGame, Is.Null);
            Assert.That(winner.CurrentMap?.Definition.Number, Is.EqualTo(this.World.SecondMap.Definition.Number));
            Assert.That(this.World.Logger.Errors, Is.Empty);
        });
    }

    /// <summary>Devil Square: entry guard keeps ticket, disconnect &amp; death mid-event, single reward, return to town.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DevilSquareFromTicketToRewardAndTownAsync()
    {
        this.Spawn(5, SpawnTrigger.OnceAtEventStart, quantity: 3);
        var definition = this.Define(MiniGameType.DevilSquare, d =>
        {
            d.Name = "Devil Square 1";
            d.GameLevel = 1;
            d.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
            d.TicketItem = this._dsTicket;
            d.TicketItemLevel = 1;
            d.EntranceFee = 10_000;
            d.GameDuration = TimeSpan.FromMinutes(1);
            d.Rewards.Add(new Model.MiniGameReward
            {
                Id = Guid.NewGuid(),
                RewardType = MiniGameRewardType.Money,
                RewardAmount = 30_000,
                Rank = 1,
                RequiredSuccess = MiniGameSuccessFlags.None,
            });
        });

        // Ticket preservation: when entry is refused, ticket stays in inventory.
        var bystander = await this.EnterAsync("DSBystander").ConfigureAwait(false);
        var keptTicket = ModelBuilder.Item(this._dsTicket);
        keptTicket.Level = 1;
        Assert.That(await bystander.Inventory!.AddItemAsync(TicketSlot, keptTicket).ConfigureAwait(false), Is.True);
        await new EnterMiniGameAction().TryEnterMiniGameAsync(bystander, MiniGameType.DevilSquare, 1, TicketSlot).ConfigureAwait(false);
        Assert.That(bystander.Inventory.GetItem(TicketSlot), Is.SameAs(keptTicket), "Ticket must not be lost when event entry is refused.");

        // Three players enter Devil Square.
        var (scorer, _, game) = await this.JoinAsync(definition, "DSScorer").ConfigureAwait(false);
        var (leaver, _, _) = await this.JoinAsync(definition, "DSLeaver").ConfigureAwait(false);
        var (fallen, _, _) = await this.JoinAsync(definition, "DSFallen").ConfigureAwait(false);
        var scorerZenBefore = scorer.Money;

        await this.BeginAsync(game, Minute).ConfigureAwait(false);

        // One player disconnects mid-event.
        await leaver.DisconnectAsync().ConfigureAwait(false);

        // One player dies mid-event.
        await fallen.TakeHitAsync(new HitResult(new HitInfo(5_000, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(fallen.IsAlive, Is.False);

        // Scorer kills all wave monsters to win.
        foreach (var monster in game.Map.GetObjects().OfType<Monster>().ToList())
        {
            await KillAsync(monster, scorer).ConfigureAwait(false);
        }

        // Advance event timer until Devil Square ends once and grants rewards.
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilAsync(() => game.State == MiniGameState.Ended, "Devil Square ended.").ConfigureAwait(false);
        Assert.That(scorer.Money, Is.EqualTo(scorerZenBefore + 30_000), "Devil Square winner must receive reward exactly once.");

        // After exit countdown (two 30s phases), Devil Square disposes and returns scorer to town with no second reward.
        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.PassAsync(30_000).ConfigureAwait(false);
        await this.UntilAsync(() =>
        {
            _ = scorer.ClientReadyAfterMapChangeAsync().AsTask();
            return scorer.CurrentMap is { } map && map != game.Map;
        }, "Scorer returned to town.").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(game.State, Is.EqualTo(MiniGameState.Disposed));
            Assert.That(scorer.CurrentMiniGame, Is.Null);
            Assert.That(scorer.Money, Is.EqualTo(scorerZenBefore + 30_000), "No second reward may be granted.");
            Assert.That(scorer.CurrentMap?.Definition.Number, Is.EqualTo(this.World.SecondMap.Definition.Number));
            Assert.That(this.World.Logger.Errors, Is.Empty);
        });
    }
}