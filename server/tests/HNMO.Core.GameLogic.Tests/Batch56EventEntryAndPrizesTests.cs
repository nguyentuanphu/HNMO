// <copyright file="Batch56EventEntryAndPrizesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #56 Track B Group 1 (Points 9–13): event entry, waiting-room refunds, Blood Castle race, Illusion Temple reconnect &amp; claim, and Doppelganger shared chest.</summary>
[TestFixture]
internal sealed class Batch56EventEntryAndPrizesTests : MiniGameRunTestBase
{
    /// <summary>Point 9: entering a mini game fails without consuming the ticket or joining when the Zen fee cannot be paid.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point9_EnterRefusedWhenFeeCannotBeTakenAsync()
    {
        var ticketDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 18, Name = "Cloak", Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(ticketDef);
        var definition = this.Define(MiniGameType.BloodCastle, x =>
        {
            x.EntranceFee = 500_000;
            x.TicketItem = ticketDef;
            x.TicketItemLevel = 1;
            x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
        });
        this.World.Configuration.MiniGameDefinitions.Add(definition);

        var player = await this.EnterAsync("PoorHero").ConfigureAwait(false);
        player.SelectedCharacter!.Inventory!.Money = 100_000;
        var ticket = player.PersistenceContext.CreateNew<Item>();
        ticket.Definition = ticketDef;
        ticket.Level = 1;
        ticket.Durability = 1;
        Assert.That(await player.Inventory!.AddItemAsync(12, ticket).ConfigureAwait(false), Is.True);

        await new EnterMiniGameAction().TryEnterMiniGameAsync(player, MiniGameType.BloodCastle, definition.GameLevel, 12).ConfigureAwait(false);
        var views = (PlayerViews)player.ViewPlugIns;

        Assert.Multiple(() =>
        {
            Assert.That(views.TakeLog(), Does.Contain($"BloodCastle {EnterResult.NotEnoughMoney}"));
            Assert.That(player.CurrentMiniGame, Is.Null);
            Assert.That(player.Inventory.GetItem(12), Is.SameAs(ticket));
            Assert.That(player.Money, Is.EqualTo(100_000));
        });
    }

    /// <summary>Point 9: when Imperial Guardian uses a fallback ticket (TicketItem is null) and ticket save fails, player is removed and refused.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point9_ImperialGuardianRemovesPlayerWhenTicketCannotBeTakenAsync()
    {
        var weekdayTicket = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 102, Name = "Gaion", Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(weekdayTicket);
        var igDef = this.Define(MiniGameType.ImperialGuardian, x =>
        {
            x.GameLevel = 1;
            x.TicketItem = null;
            x.MapCreationPolicy = MiniGameMapCreationPolicy.OnePerPlayer;
        });
        this.World.Configuration.MiniGameDefinitions.Add(igDef);
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ImperialGuardianFeaturePlugIn>();
        this.Game.FeaturePlugIns.GetPlugIn<ImperialGuardianFeaturePlugIn>()!.Configuration = new ImperialGuardianEventDefinition { FixedDay = 1, IsPartyRequired = false };

        var player = await this.EnterAsync("IgFailHero").ConfigureAwait(false);
        var ticket = player.PersistenceContext.CreateNew<Item>();
        ticket.Definition = weekdayTicket;
        ticket.Durability = 1;
        Assert.That(await player.Inventory!.AddItemAsync(12, ticket).ConfigureAwait(false), Is.True);

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 522, Designation = "Jerint", ObjectKind = NpcObjectKind.PassiveNpc, NpcWindow = NpcWindow.JerintGaionEvententry };
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), npcDef, player.CurrentMap!);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        typeof(Player).GetProperty(nameof(Player.OpenedNpc))!.SetValue(player, npc);

        // Fail ticket persistence so PayAsync returns false after entering.
        var proxy = CreateFailingSaveProxy(player.PersistenceContext, failAfterCount: 0);
        using (SetPlayerContext(player, proxy))
        {
            await new EnterImperialGuardianAction().TryEnterAsync(player).ConfigureAwait(false);
        }

        Assert.Multiple(() =>
        {
            Assert.That(player.CurrentMiniGame, Is.Null);
            Assert.That(player.Inventory.GetItem(12)?.Definition, Is.SameAs(weekdayTicket));
            Assert.That(player.Inventory.GetItem(12)?.Durability, Is.EqualTo(1.0));
        });
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Point 10: a cancelled waiting room restores the exact use count on a multi-use ticket even when the bag is completely full.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point10_MultiUseTicketRestoresExactUsesEvenWithFullBagAsync()
    {
        var ticketDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 47, Name = "MultiCloak", Width = 1, Height = 1, Durability = 3 };
        var fillerDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 90, Name = "Filler", Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(ticketDef);

        var player = await this.EnterAsync("MultiTicketHero").ConfigureAwait(false);
        var ticket = player.PersistenceContext.CreateNew<Item>();
        ticket.Definition = ticketDef;
        ticket.Durability = 2; // 1 use was taken from a 3-use ticket.
        Assert.That(await player.Inventory!.AddItemAsync(12, ticket).ConfigureAwait(false), Is.True);
        for (byte slot = 13; slot < 76; slot++)
        {
            var filler = player.PersistenceContext.CreateNew<Item>();
            filler.Definition = fillerDef;
            filler.Durability = 1;
            Assert.That(await player.Inventory.AddItemAsync(slot, filler).ConfigureAwait(false), Is.True);
        }

        var store = new MiniGameRefundStore();
        MiniGameRefundStore.ConfigureForContext(this.Game, store);
        var gameId = Guid.NewGuid();
        store.RecordEntry(
            gameId,
            player.SelectedCharacter!.Id,
            player.Account!.LoginName,
            MiniGameType.BloodCastle,
            8,
            fee: 0,
            ticketCopy: new TemporaryItem { Definition = ticketDef, Durability = 1 },
            originalTicketItemId: ticket.GetId(),
            ticketWasMultiUse: true,
            ticketUses: 1,
            ticketIsBound: false,
            this.World.Clock.UtcNow);
        store.MarkGameCancelled(gameId);

        var delivered = await store.DeliverForPlayerAsync(player, gameId).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(delivered, Is.EqualTo(1));
            Assert.That(ticket.Durability, Is.EqualTo(3.0));
            Assert.That(store.GetPendingForCharacter(player.SelectedCharacter.Id), Is.Empty);
        });
    }

    /// <summary>Point 10: a cancelled waiting room keeps fee and ticket durably across full bag, money limit, and restart, then delivers exactly once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point10_RefundSurvivesFullBagMoneyLimitAndServerRestartAndDeliversOnceAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 1_000;
        var ticketDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 18, Name = "SingleCloak", Width = 1, Height = 1, Durability = 1 };
        var fillerDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 91, Name = "Filler", Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(ticketDef);

        var backingStore = new MemoryHnmoStateStore();
        var storeProcA = new MiniGameRefundStore(backingStore, "refunds.json", processToken: "proc-a");
        var player = await this.EnterAsync("DurableRefundHero").ConfigureAwait(false);
        player.SelectedCharacter!.Inventory!.Money = 1_000; // At money limit.
        for (byte slot = 12; slot < 76; slot++)
        {
            var filler = player.PersistenceContext.CreateNew<Item>();
            filler.Definition = fillerDef;
            filler.Durability = 1;
            Assert.That(await player.Inventory!.AddItemAsync(slot, filler).ConfigureAwait(false), Is.True);
        }

        // Recorded while waiting in proc-a (never marked cancelled before server stop!).
        var gameId = Guid.NewGuid();
        storeProcA.RecordEntry(
            gameId,
            player.SelectedCharacter.Id,
            player.Account!.LoginName,
            MiniGameType.ChaosCastle,
            4,
            fee: 250,
            ticketCopy: new TemporaryItem { Definition = ticketDef, Level = 2, Durability = 1 },
            originalTicketItemId: null,
            ticketWasMultiUse: false,
            ticketUses: 1,
            ticketIsBound: true,
            this.World.Clock.UtcNow,
            readyForRefund: false);

        // Simulate server restart into proc-b: leftover waiting entry automatically becomes ReadyForRefund.
        var storeProcB = new MiniGameRefundStore(backingStore, "refunds.json", processToken: "proc-b");
        MiniGameRefundStore.ConfigureForContext(this.Game, storeProcB);

        // First delivery attempt while at money limit & full bag holds both items durably.
        var blocked = await MiniGameRefundStore.DeliverPendingOnLoginAsync(player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blocked, Is.Zero);
            Assert.That(storeProcB.GetPendingForCharacter(player.SelectedCharacter.Id), Has.Count.EqualTo(1));
        });

        // Free space for both money and ticket; delivery succeeds once and second call delivers nothing.
        this.World.Configuration.MaximumInventoryMoney = 10_000;
        await player.Inventory!.RemoveItemAsync(player.Inventory.GetItem(12)!).ConfigureAwait(false);
        var delivered = await MiniGameRefundStore.DeliverPendingOnLoginAsync(player).ConfigureAwait(false);
        var deliveredAgain = await MiniGameRefundStore.DeliverPendingOnLoginAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(delivered, Is.EqualTo(2));
            Assert.That(deliveredAgain, Is.Zero);
            Assert.That(player.Money, Is.EqualTo(1_250));
            Assert.That(player.Inventory.Items.Any(x => x.Definition == ticketDef && x.Level == 2 && x.Durability == 1), Is.True);
            Assert.That(storeProcB.GetPendingForCharacter(player.SelectedCharacter.Id), Is.Empty);
        });
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Point 10: entries cleared when a waiting room actually starts are never refunded on a later restart.</summary>
    [Test]
    public void Point10_StartedGameClearsWaitingEntries()
    {
        var backingStore = new MemoryHnmoStateStore();
        var storeProcA = new MiniGameRefundStore(backingStore, "refunds.json", processToken: "proc-a");
        var gameId = Guid.NewGuid();
        var charId = Guid.NewGuid();
        storeProcA.RecordEntry(gameId, charId, "acct", MiniGameType.BloodCastle, 1, fee: 100, null, null, false, 0, false, DateTime.UtcNow);
        storeProcA.ClearGameEntries(gameId);

        var storeProcB = new MiniGameRefundStore(backingStore, "refunds.json", processToken: "proc-b");
        Assert.That(storeProcB.GetPendingForCharacter(charId), Is.Empty);
    }

    /// <summary>Point 11: when two Blood Castle players hand in at the same time, only the winner's weapon is taken.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point11_BloodCastleConcurrentHandInTakesOnlyWinnersWeaponAsync()
    {
        var weaponDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 19, Name = "Weapon", Width = 1, Height = 2, Durability = 1, IsQuestItem = true };
        this.World.Configuration.Items.Add(weaponDef);
        var definition = this.Define(MiniGameType.BloodCastle, x => (x.GameLevel, x.MapCreationPolicy) = (1, MiniGameMapCreationPolicy.Shared));
        var (first, _, game) = await this.JoinAsync(definition, "FirstBC").ConfigureAwait(false);
        var (second, secondViews, _) = await this.JoinAsync(definition, "SecondBC").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);

        var weapon1 = first.PersistenceContext.CreateNew<Item>();
        weapon1.Definition = weaponDef;
        weapon1.Durability = 1;
        Assert.That(await first.Inventory!.AddItemAsync(12, weapon1).ConfigureAwait(false), Is.True);

        var weapon2 = second.PersistenceContext.CreateNew<Item>();
        weapon2.Definition = weaponDef;
        weapon2.Durability = 1;
        Assert.That(await second.Inventory!.AddItemAsync(12, weapon2).ConfigureAwait(false), Is.True);

        var castle = (BloodCastleGame)game;
        var enteredFirstSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pausingContext = CreatePausingSaveProxy(first.PersistenceContext, enteredFirstSave, releaseFirstSave);

        Task<bool> handInFirst;
        using (SetPlayerContext(first, pausingContext))
        {
            handInFirst = castle.TryHandOverAsync(first).AsTask();
            await enteredFirstSave.Task.ConfigureAwait(false);

            // Second player hands in concurrently while first player is inside TryUseUpAsync.
            var secondResult = await castle.TryHandOverAsync(second).ConfigureAwait(false);
            Assert.That(secondResult, Is.False);
            releaseFirstSave.SetResult();
            var firstResult = await handInFirst.ConfigureAwait(false);
            Assert.That(firstResult, Is.True);
        }

        Assert.Multiple(() =>
        {
            Assert.That(castle.Winner, Is.SameAs(first));
            Assert.That(first.Inventory.Items.Any(x => x.Definition == weaponDef), Is.False);
            Assert.That(second.Inventory.Items.Any(x => x.Definition == weaponDef), Is.True);
            Assert.That(secondViews.TakeLog(), Does.Contain("dialog 1 46"));
        });
    }

    /// <summary>Point 12: an Illusion Temple player who disconnects and rejoins keeps their team and skill points.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point12_IllusionTempleReconnectKeepsTeamAndSkillPointsAsync()
    {
        var relic = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 64, Name = "Relic", Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(relic);
        var statueNpc = Npc(380);
        statueNpc.ObjectKind = NpcObjectKind.PassiveNpc;
        this.World.Configuration.Monsters.Add(statueNpc);
        var monsterDef = Npc(390);
        monsterDef.ObjectKind = NpcObjectKind.Monster;
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = monsterDef, X1 = 145, X2 = 145, Y1 = 42, Y2 = 42, Quantity = 1, SpawnTrigger = SpawnTrigger.OnceAtEventStart });

        var definition = this.Define(MiniGameType.IllusionTemple, x => x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared);
        var (p1, _, game) = await this.JoinAsync(definition, "IT1").ConfigureAwait(false);
        var (p2, _, _) = await this.JoinAsync(definition, "IT2").ConfigureAwait(false);
        var (_, _, _) = await this.JoinAsync(definition, "IT3").ConfigureAwait(false);
        await this.BeginAsync(game, 1_220_000).ConfigureAwait(false);
        await this.PassAsync(20_000).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);

        var temple = (IllusionTempleGame)game;
        var originalTeam = temple.GetTeam(p1)!.Value;
        var monster = game.Map.GetObjects().OfType<Monster>().Single(x => x.Definition.Number == 390);
        await KillAsync(monster, p1).ConfigureAwait(false);
        await this.UntilAsync(() => temple.GetSkillPoints(p1) == 12).ConfigureAwait(false);

        var character = p1.SelectedCharacter!;
        await p1.DisconnectAsync().ConfigureAwait(false);
        await this.UntilAsync(() => temple.GetTeam(p1) is null).ConfigureAwait(false);

        // Reconnect with a fresh Player instance for the same character.
        var rejoinViews = new PlayerViews();
        var rejoined = new Player(this.Game, rejoinViews);
        rejoinViews.Player = rejoined;
        Assert.That(this.Game.TryAddPlayer(rejoined), Is.True);
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await rejoined.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        rejoined.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "it1" };
        Assert.That(await rejoined.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await rejoined.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.UntilAsync(() => rejoined.CurrentMap == game.Map).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(rejoined.CurrentMiniGame, Is.SameAs(temple));
            Assert.That(temple.GetTeam(rejoined), Is.EqualTo(originalTeam));
            Assert.That(temple.GetSkillPoints(rejoined), Is.EqualTo(12));
        });
        Assert.That(p2.CurrentMiniGame, Is.SameAs(temple));
    }

    /// <summary>Point 12: Illusion Temple awards only XP at event end; non-XP prizes require claiming before leaving and are lost after leaving.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point12_IllusionTempleNonXpPrizeOnlyOnClaimAndLostAfterLeavingAsync()
    {
        var relic = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 64, Name = "Relic", Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(relic);
        foreach (var (number, x, y) in new (short, byte, byte)[] { (380, 0, 0), (383, 141, 59), (384, 194, 113) })
        {
            var npc = Npc(number);
            npc.ObjectKind = NpcObjectKind.PassiveNpc;
            this.World.Configuration.Monsters.Add(npc);
            if (x > 0)
            {
                this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = this.EventMap, MonsterDefinition = npc, X1 = x, X2 = x, Y1 = y, Y2 = y, Quantity = 1 });
            }
        }

        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, IllusionTempleStoneStatueTalkPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, IllusionTempleAllianceStorageTalkPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, IllusionTempleIllusionStorageTalkPlugIn>();
        this.World.Configuration.MaximumInventoryMoney = 1_000_000;

        var definition = this.Define(MiniGameType.IllusionTemple, x =>
        {
            x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
            x.Rewards.Add(new Model.MiniGameReward { Id = Guid.NewGuid(), RewardType = MiniGameRewardType.Experience, RewardAmount = 10_000, RequiredSuccess = MiniGameSuccessFlags.Winner });
            x.Rewards.Add(new Model.MiniGameReward { Id = Guid.NewGuid(), RewardType = MiniGameRewardType.Money, RewardAmount = 5000, RequiredSuccess = MiniGameSuccessFlags.Winner });
        });
        var (p1, _, game) = await this.JoinAsync(definition, "Claim1").ConfigureAwait(false);
        var (p2, _, _) = await this.JoinAsync(definition, "Claim2").ConfigureAwait(false);
        var temple = (IllusionTempleGame)game;
        await this.BeginAsync(game, 1_220_000).ConfigureAwait(false);
        await this.PassAsync(20_000).ConfigureAwait(false);
        await this.UntilWaitingAsync(1000).ConfigureAwait(false);

        var winner = temple.GetTeam(p1) == IllusionTempleTeam.AlliedForces ? p1 : p2;
        var storageNumber = temple.GetTeam(winner) == IllusionTempleTeam.AlliedForces ? (short)383 : (short)384;
        for (var i = 0; i < 2; i++)
        {
            await this.UntilAsync(() => game.Map.GetObjects().OfType<NonPlayerCharacter>().Any(n => n.Definition.Number == 380)).ConfigureAwait(false);
            var statue = game.Map.GetObjects().OfType<NonPlayerCharacter>().Single(n => n.Definition.Number == 380);
            await winner.MoveAsync(new((byte)(statue.Position.X + 1), statue.Position.Y)).ConfigureAwait(false);
            await new PlayerActions.TalkNpcAction().TalkToNpcAsync(winner, statue).ConfigureAwait(false);
            var storage = game.Map.GetObjects().OfType<NonPlayerCharacter>().Single(n => n.Definition.Number == storageNumber);
            await winner.MoveAsync(new((byte)(storage.Position.X + 1), storage.Position.Y)).ConfigureAwait(false);
            await new PlayerActions.TalkNpcAction().TalkToNpcAsync(winner, storage).ConfigureAwait(false);
            if (i == 0)
            {
                await this.PassAsync(5000).ConfigureAwait(false);
            }
        }

        var xpBefore = winner.SelectedCharacter!.Experience;
        temple.FinishEvent();
        await this.UntilAsync(() => temple.State == MiniGameState.Ended).ConfigureAwait(false);
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);

        // At end: XP given, Zen still 0 until claimed.
        Assert.Multiple(() =>
        {
            Assert.That(winner.SelectedCharacter.Experience, Is.GreaterThan(xpBefore));
            Assert.That(winner.Money, Is.Zero);
        });

        // Leaving before ClaimRewardAsync forfeits the non-XP prize.
        await winner.WarpToAsync(this.World.SecondMap.Definition.ExitGates.First(x => x.IsSpawnGate)).ConfigureAwait(false);
        await temple.ClaimRewardAsync(winner).ConfigureAwait(false);
        Assert.That(winner.Money, Is.Zero);
    }

    /// <summary>Point 13: Doppelganger spawns exactly one shared final reward chest near the first living survivor.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point13_DoppelgangerSpawnsOneSharedChestNearFirstLivingSurvivorAsync()
    {
        var jewel = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel", Width = 1, Height = 1, Durability = 1, DropsFromMonsters = true };
        this.World.Configuration.Items.Add(jewel);
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, DoppelgangerFeaturePlugIn>();
        var finalChest = Npc(542);
        finalChest.ObjectKind = NpcObjectKind.PassiveNpc;
        finalChest.NumberOfMaximumItemDrops = 1;
        finalChest.DropItemGroups.Add(new Model.DropItemGroup { Id = Guid.NewGuid(), Chance = 1, PossibleItems = { jewel } });
        var config = (DoppelgangerEventDefinition)new DoppelgangerFeaturePlugIn().CreateDefaultConfig();
        config.Paths.Add(new() { MapNumber = this.EventMap.Number });
        for (byte i = 0; i < 6; i++)
        {
            config.Paths[0].Areas.Add(new() { X1 = (byte)(9 + (i * 10)), Y1 = 49, X2 = (byte)(19 + (i * 10)), Y2 = 54 });
        }

        config.HerdMonsters.Clear();
        config.FinalRewardChest = finalChest;
        this.Game.FeaturePlugIns.GetPlugIn<DoppelgangerFeaturePlugIn>()!.Configuration = config;

        var definition = this.Define(MiniGameType.Doppelganger, x =>
        {
            (x.MapCreationPolicy, x.GameDuration) = (MiniGameMapCreationPolicy.Shared, TimeSpan.FromMinutes(10));
            (x.Entrance!.X1, x.Entrance.X2, x.Entrance.Y1, x.Entrance.Y2) = (35, 35, 52, 52);
        });
        var (dead, _, game) = await this.JoinAsync(definition, "DeadDG").ConfigureAwait(false);
        var (survivor1, _, _) = await this.JoinAsync(definition, "Surv1").ConfigureAwait(false);
        var (survivor2, _, _) = await this.JoinAsync(definition, "Surv2").ConfigureAwait(false);
        var doppel = (DoppelgangerGame)game;
        await this.PassAsync(Minute).ConfigureAwait(false);
        await this.UntilWaitingAsync(10 * Minute).ConfigureAwait(false);

        await survivor1.MoveAsync(new Point(40, 52)).ConfigureAwait(false);
        await survivor2.MoveAsync(new Point(120, 120)).ConfigureAwait(false);
        await dead.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), survivor1).ConfigureAwait(false);

        doppel.FinishEvent();
        await this.UntilAsync(() => doppel.State == MiniGameState.Ended).ConfigureAwait(false);
        await this.UntilAsync(() => doppel.Map.GetObjects().OfType<DoppelgangerChest>().Any()).ConfigureAwait(false);

        var chests = doppel.Map.GetObjects().OfType<DoppelgangerChest>().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(chests, Has.Count.EqualTo(1));
            Assert.That(survivor1.Position.EuclideanDistanceTo(chests[0].Position), Is.LessThanOrEqualTo(DoppelgangerGame.ChestRange));
        });

        await survivor2.MoveAsync(chests[0].Position).ConfigureAwait(false);
        var opened1 = await doppel.TryOpenChestAsync(survivor1, chests[0]).ConfigureAwait(false);
        var opened2 = await doppel.TryOpenChestAsync(survivor2, chests[0]).ConfigureAwait(false);
        Assert.That((opened1, opened2), Is.EqualTo((true, false)));
    }

    private static IDisposable SetPlayerContext(Player player, IPlayerContext replacement)
    {
        var property = typeof(Player).GetProperty(nameof(Player.PersistenceContext))!;
        var original = player.PersistenceContext;
        property.SetValue(player, replacement);
        return new RestoreAction(() => property.SetValue(player, original));
    }

    private static IPlayerContext CreateFailingSaveProxy(IPlayerContext inner, int failAfterCount)
    {
        var proxy = DispatchProxy.Create<IPlayerContext, SaveHookProxy>();
        var typed = (SaveHookProxy)(object)proxy;
        typed.Inner = inner;
        var count = 0;
        typed.OnSave = _ =>
        {
            if (Interlocked.Increment(ref count) > failAfterCount)
            {
                return false;
            }

            return true;
        };
        return proxy;
    }

    private static IPlayerContext CreatePausingSaveProxy(IPlayerContext inner, TaskCompletionSource entered, TaskCompletionSource release)
    {
        var proxy = DispatchProxy.Create<IPlayerContext, SaveHookProxy>();
        var typed = (SaveHookProxy)(object)proxy;
        typed.Inner = inner;
        typed.OnSaveAsync = async _ =>
        {
            entered.TrySetResult();
            await release.Task.ConfigureAwait(false);
            return true;
        };
        return proxy;
    }

    private sealed class RestoreAction(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    private sealed class MemoryHnmoStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}|{sectionKey}", out var value) ? (T?)value : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var key = $"{fileName}|{sectionKey}";
            var next = update(this._sections.TryGetValue(key, out var current) ? (T?)current : null);
            this._sections[key] = next;
            return next;
        }
    }

    private class SaveHookProxy : DispatchProxy
    {
        public IPlayerContext Inner { get; set; } = null!;

        public Func<CancellationToken, bool>? OnSave { get; set; }

        public Func<CancellationToken, Task<bool>>? OnSaveAsync { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                return null;
            }

            if (targetMethod.Name == nameof(IContext.SaveChangesAsync))
            {
                var token = args is { Length: > 0 } && args[0] is CancellationToken ct ? ct : CancellationToken.None;
                if (this.OnSaveAsync is not null)
                {
                    return new ValueTask<bool>(this.OnSaveAsync(token));
                }

                if (this.OnSave is not null)
                {
                    return new ValueTask<bool>(this.OnSave(token));
                }
            }

            return targetMethod.Invoke(this.Inner, args);
        }
    }
}
