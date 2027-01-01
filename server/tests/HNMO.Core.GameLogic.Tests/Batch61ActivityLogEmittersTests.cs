// <copyright file="Batch61ActivityLogEmittersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Views.Trade;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies live non-blocking activity log emitters across core gameplay actions.</summary>
[TestFixture]
internal sealed class Batch61ActivityLogEmittersTests : ActionTestBase
{
    /// <summary>Assigns a login name and raises money cap so emitters record non-blank accounts and Zen transfers.</summary>
    [SetUp]
    public void SetUpActivityLog()
    {
        this.Player.Account!.LoginName = "acct-a";
        this.World.Configuration.MaximumInventoryMoney = 100_000_000;
        this.World.Configuration.MaximumVaultMoney = 100_000_000;
        this.World.Configuration.ItemDropDuration = TimeSpan.FromSeconds(60);
    }

    /// <summary>Direct player trade emits a <see cref="ActivityEventKind.Trade"/> entry with exchanged items and Zen.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TradeEmitsActivityEntryAsync()
    {
        var (partner, _) = await this.EnterAsync("B").ConfigureAwait(false);
        partner.Account!.LoginName = "acct-b";
        await using var _ = partner.ConfigureAwait(false);

        this.Money = 10_000;
        partner.Inventory!.ItemStorage.Money = 10_000;
        var item = await this.AddAsync(Bag, this.Kind()).ConfigureAwait(false);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(this.Player, partner).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        Assert.That(await this.Player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false), Is.True);
        Assert.That(await this.Player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True);
        await new TradeMoneyAction().TradeMoneyAsync(this.Player, 250).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(partner, 100).ConfigureAwait(false);

        var button = new TradeButtonAction();
        await button.TradeButtonChangedAsync(this.Player, TradeButtonState.Checked).ConfigureAwait(false);
        await button.TradeButtonChangedAsync(partner, TradeButtonState.Checked).ConfigureAwait(false);

        var entries = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.Trade });
        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(entries[0].Account, Is.EqualTo("acct-a").Or.EqualTo("acct-b"));
            Assert.That(entries[0].PartnerAccount, Is.EqualTo("acct-b").Or.EqualTo("acct-a"));
            Assert.That(entries[0].BeforeItems.Count + entries[0].AfterItems.Count, Is.EqualTo(1));
        });
    }

    /// <summary>Floor drops and pickups respect the valuable-item filter and record partial stack merges.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FloorDropAndPickupRespectValuableFilterAndStackMergeAsync()
    {
        var junk = this.Kind();
        junk.Name = "Plain Stick";
        junk.IsDroppable = true;
        await this.AddAsync(Bag, junk).ConfigureAwait(false);

        var valuable = this.Kind();
        valuable.Group = 14;
        valuable.Number = 13;
        valuable.Name = "Jewel of Bless";
        valuable.Durability = 10;
        valuable.IsDroppable = true;
        await this.AddAsync((byte)(Bag + 1), valuable, 3).ConfigureAwait(false);

        var dropAction = new DropItemAction();
        await dropAction.DropItemAsync(this.Player, Bag, new Point(101, 100)).ConfigureAwait(false);
        await dropAction.DropItemAsync(this.Player, (byte)(Bag + 1), new Point(101, 101), dropFullStack: false).ConfigureAwait(false);

        var drops = this.World.FirstMap.GetObjects().OfType<DroppedItem>().ToList();
        var jewelDrop = drops.Single(d => d.Item.Definition == valuable);
        await new PickupItemAction().PickupItemAsync(this.Player, jewelDrop.Id).ConfigureAwait(false);

        var dropLogs = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.FloorDrop });
        var pickupLogs = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.FloorPickup });

        Assert.Multiple(() =>
        {
            Assert.That(dropLogs, Has.Count.EqualTo(1));
            Assert.That(dropLogs[0].ItemSummary, Does.Contain("Jewel of Bless"));
            Assert.That(dropLogs[0].Details, Is.EqualTo("PartialDrop"));
            Assert.That(pickupLogs, Has.Count.EqualTo(1));
            Assert.That(pickupLogs[0].PickupQuantity, Is.EqualTo(1));
            Assert.That(pickupLogs[0].Details, Is.EqualTo("StackMerge"));
        });
    }

    /// <summary>Merchant buy and sell emit <see cref="ActivityEventKind.MerchantBuy"/> and <see cref="ActivityEventKind.MerchantSell"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MerchantBuyAndSellEmitEntriesAsync()
    {
        this.Money = 10_000;
        var def = this.Kind();
        def.Value = 1_500;
        def.IsSellableToNpc = true;
        var offer = ModelBuilder.Item(def);
        offer.ItemSlot = 5;
        offer.Durability = 1;

        var npc = this.Npc(NpcWindow.Merchant);
        npc.Definition.MerchantStore = new Model.ItemStorage { Id = Guid.NewGuid() };
        npc.Definition.MerchantStore.Items.Add(offer);
        await new TalkNpcAction().TalkToNpcAsync(this.Player, npc).ConfigureAwait(false);

        await new BuyNpcItemAction().BuyItemAsync(this.Player, 5).ConfigureAwait(false);
        Assert.That(await new SellItemToNpcAction().SellItemAsync(this.Player, Bag).ConfigureAwait(false), Is.True);

        var buys = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.MerchantBuy });
        var sells = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.MerchantSell });
        Assert.Multiple(() =>
        {
            Assert.That(buys, Has.Count.EqualTo(1));
            Assert.That(buys[0].ZenChange, Is.LessThan(0));
            Assert.That(sells, Has.Count.EqualTo(1));
            Assert.That(sells[0].ZenChange, Is.GreaterThan(0));
        });
    }

    /// <summary>Personal store sale emits <see cref="ActivityEventKind.PersonalStoreSale"/> with seller, buyer, and Zen price.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PersonalStoreSaleEmitsEntryAsync()
    {
        var (buyer, _) = await this.EnterAsync("B").ConfigureAwait(false);
        buyer.Account!.LoginName = "acct-b";
        await using var _ = buyer.ConfigureAwait(false);

        buyer.Inventory!.ItemStorage.Money = 10_000;
        this.Player.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(10, HNMO.AttributeSystem.AggregateType.AddRaw), Attributes.Stats.Level);
        var item = await this.AddAsync(204, this.Kind(), 1, this.Player.ShopStorage).ConfigureAwait(false);
        ShopPrice.Set(item, new ShopPrice(500));
        await new OpenStoreAction().OpenStoreAsync(this.Player, "TestShop").ConfigureAwait(false);
        await new StoreItemListRequestAction().RequestStoreItemListAsync(buyer, this.Player).ConfigureAwait(false);
        await new BuyRequestAction().BuyItemAsync(buyer, this.Player, 204).ConfigureAwait(false);

        var sales = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.PersonalStoreSale });
        Assert.That(sales, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(sales[0].Account, Is.EqualTo("acct-a"));
            Assert.That(sales[0].PartnerAccount, Is.EqualTo("acct-b"));
            Assert.That(sales[0].ZenChange, Is.EqualTo(500));
        });
    }

    /// <summary>Chaos mix attempts emit <see cref="ActivityEventKind.CraftingMix"/> with before-item snapshots.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CraftingMixEmitsEntryAsync()
    {
        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100 };
        var required = new Model.ItemCraftingRequiredItem { Id = Guid.NewGuid(), MinimumAmount = 1, MaximumAmount = 1 };
        var ingredient = this.Kind();
        required.PossibleItems.Add(ingredient);
        settings.RequiredItems.Add(required);
        var recipe = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = 3,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        };
        var npc = this.Npc(NpcWindow.ChaosMachine);
        npc.Definition.ItemCraftings.Add(recipe);
        await new TalkNpcAction().TalkToNpcAsync(this.Player, npc).ConfigureAwait(false);
        await this.AddAsync(0, ingredient, 1, this.Player.TemporaryStorage).ConfigureAwait(false);

        await new ItemCraftAction().MixItemsAsync(this.Player, 3, 0).ConfigureAwait(false);
        await this.CloseDialogWithClockAsync().ConfigureAwait(false);

        var mixes = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.CraftingMix });
        Assert.That(mixes, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(mixes[0].BeforeItems, Has.Count.EqualTo(1));
            Assert.That(mixes[0].Details, Does.Contain("Result=Success"));
        });
    }

    /// <summary>Vault Zen deposits and withdrawals emit <see cref="ActivityEventKind.VaultZenTransfer"/> with signed deltas newest-first.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VaultZenTransferEmitsEntriesAsync()
    {
        this.Money = 1_000;
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        Assert.That(this.Player.TryDepositVaultMoney(400), Is.True);
        this.World.Clock.Advance(10);
        Assert.That(this.Player.TryTakeVaultMoney(150), Is.True);

        var transfers = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.VaultZenTransfer });
        Assert.That(transfers, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(transfers[0].ZenChange, Is.EqualTo(150));
            Assert.That(transfers[0].Details, Is.EqualTo("Withdraw"));
            Assert.That(transfers[1].ZenChange, Is.EqualTo(-400));
            Assert.That(transfers[1].Details, Is.EqualTo("Deposit"));
        });
    }

    /// <summary>Explicit reward grants (via mission claim) emit <see cref="ActivityEventKind.Grant"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RewardGrantEmitsEntryAsync()
    {
        var missions = new MissionsPlugIn
        {
            Configuration = new MissionsConfiguration
            {
                FileName = string.Empty,
                Missions =
                [
                    new MissionDefinitionConfig
                    {
                        Id = "m-1",
                        Enabled = true,
                        Period = "Daily",
                        Kind = "LevelUp",
                        Target = 1,
                        TitleEn = "Level up",
                        TitleVi = "Lên cấp",
                        Reward = new HnmoRewardConfig { Zen = 250, Coins = 0 },
                    },
                ],
            },
        };
        await missions.CharacterLeveledUpAsync(this.Player).ConfigureAwait(false);
        var (ok, _) = await missions.ClaimMissionAsync(this.Player, "m-1").ConfigureAwait(false);
        Assert.That(ok, Is.True);

        var grants = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.Grant });
        Assert.That(grants, Has.Count.EqualTo(1));
        Assert.That(grants[0].ZenChange, Is.EqualTo(250));
    }

    /// <summary>Player defeats classify combat mode and bot vault transfers are skipped.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlayerDefeatClassifiesModeAndSkipsBotsAsync()
    {
        await this.KillAsync().ConfigureAwait(false);
        Assert.That(
            () => this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.PlayerDefeat }).Count,
            Is.EqualTo(1).After(2000, 10));
        var defeats = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.PlayerDefeat });
        Assert.That(defeats[0].CombatMode, Is.EqualTo("field"));

        var (bot, _) = await this.EnterAsync("Bot").ConfigureAwait(false);
        bot.Account!.LoginName = "acct-bot";
        bot.Account!.IsBot = true;
        bot.Inventory!.ItemStorage.Money = 1_000;
        await using var _ = bot.ConfigureAwait(false);
        var npc = this.Npc(NpcWindow.VaultStorage);
        await new TalkNpcAction().TalkToNpcAsync(bot, npc).ConfigureAwait(false);
        Assert.That(bot.TryDepositVaultMoney(100), Is.True);

        Assert.That(this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.VaultZenTransfer }), Is.Empty);
    }

    /// <summary>Real save failures enqueue <see cref="ActivityEventKind.SaveFailure"/> without waiting on a slow disk or database inside the save.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveFailureEnqueuesWithoutBlockingOnSlowDiskAsync()
    {
        using var gate = new ManualResetEventSlim(false);
        var blocking = new BlockingActivityLogPersistence(gate);
        this.World.ActivityLog.ConfigurePersistence(blocking);
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        this.Player.Account!.LoginName = "acct-fail";
        provider.IsFailing = true;

        var saveTask = this.Player.SaveProgressAsync().AsTask();
        Assert.That(await saveTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(blocking.AppendCalls, Is.Zero, "Save failure logging must not hit disk/DB synchronously inside the save.");
            var failures = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.SaveFailure });
            Assert.That(failures, Has.Count.EqualTo(1));
            Assert.That(failures[0].Details, Does.Contain("Save returned false"));
        });

        gate.Set();
        Assert.That(this.World.ActivityLog.FlushBatch(), Is.EqualTo(1));
        Assert.That(blocking.AppendCalls, Is.EqualTo(1));
        provider.IsFailing = false;
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Map 30 only classifies as <c>castle siege</c> while the siege battle is running.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CastleSiegeModeRequiresRunningBattleAsync()
    {
        var originalMap = this.World.FirstMap.Definition.Number;
        try
        {
            this.World.FirstMap.Definition.Number = 30;
            await this.KillAsync().ConfigureAwait(false);
            Assert.That(
                () => this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.PlayerDefeat }).Count,
                Is.EqualTo(1).After(2000, 10));
            var defeats = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.PlayerDefeat });
            Assert.That(defeats[0].CombatMode, Is.EqualTo("field"));
        }
        finally
        {
            this.World.FirstMap.Definition.Number = originalMap;
        }
    }

    /// <summary>Guild war combat mode inspects both sides and resolves the owner when a summoned monster kills.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildWarModeChecksBothSidesAndSummonOwnerAsync()
    {
        var (attacker, _) = await this.EnterAsync("Attacker").ConfigureAwait(false);
        var (enemy, _) = await this.EnterAsync("Enemy").ConfigureAwait(false);
        var (victim2, _) = await this.EnterAsync("VictimTwo").ConfigureAwait(false);
        attacker.Account!.LoginName = "acct-att";
        enemy.Account!.LoginName = "acct-enemy";
        victim2.Account!.LoginName = "acct-v2";
        attacker.GuildStatus = new(1u, GuildPosition.GuildMaster);
        enemy.GuildStatus = new(2u, GuildPosition.GuildMaster);
        this.World.Players.Add(attacker);
        this.World.Players.Add(enemy);
        this.World.Players.Add(victim2);
        this.World.Servers.Answers["GetGuildIdByNameAsync"] = args => args[0] switch { "Lions" => 1u, "Bears" => 2u, _ => 0u };
        this.World.Servers.Answers["GetGuildAsync"] = args => new Guild { Name = args[0] switch { 1u => "Lions", _ => "Bears" } };
        await using var _ = attacker.ConfigureAwait(false);
        await using var __ = enemy.ConfigureAwait(false);
        await using var ___ = victim2.ConfigureAwait(false);

        await new GuildWarRequestAction().RequestWarAsync(attacker, "Bears").ConfigureAwait(false);
        Assert.That(this.Player.IsInGuildWar, Is.False);
        Assert.That(attacker.IsInGuildWar, Is.True);

        var summonDef = new Model.MonsterDefinition { Number = 43, Designation = "Summoned Bali" };
        var summonArea = new Model.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 };
        var summon = new Monster(summonArea, summonDef, this.World.FirstMap, RealmKind.SeasonSix) { SummonedBy = attacker };

        await this.Player.TakeHitAsync(new(new HitInfo(500, 0, default)), attacker).ConfigureAwait(false);
        await victim2.TakeHitAsync(new(new HitInfo(500, 0, default)), summon).ConfigureAwait(false);

        Assert.That(
            () => this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.PlayerDefeat }).Count,
            Is.EqualTo(2).After(2000, 10));
        var defeats = this.World.ActivityLog.Query(new ActivityLogQuery { Kind = ActivityEventKind.PlayerDefeat });
        Assert.Multiple(() =>
        {
            Assert.That(defeats[0].CombatMode, Is.EqualTo("guild war"));
            Assert.That(defeats[1].CombatMode, Is.EqualTo("guild war"));
        });
    }

    /// <summary>A failing activity-log persistence writer must never hold up or undo a completed trade.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailingActivityLogPersistenceDoesNotUndoTradeAsync()
    {
        this.World.ActivityLog.ConfigurePersistence(new ThrowingActivityLogPersistence());
        var (partner, _) = await this.EnterAsync("B").ConfigureAwait(false);
        partner.Account!.LoginName = "acct-b";
        await using var _ = partner.ConfigureAwait(false);

        this.Money = 5_000;
        partner.Inventory!.ItemStorage.Money = 5_000;
        var item = await this.AddAsync(Bag, this.Kind()).ConfigureAwait(false);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(this.Player, partner).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        Assert.That(await this.Player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false), Is.True);
        Assert.That(await this.Player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True);
        await new TradeMoneyAction().TradeMoneyAsync(this.Player, 300).ConfigureAwait(false);

        var button = new TradeButtonAction();
        await button.TradeButtonChangedAsync(this.Player, TradeButtonState.Checked).ConfigureAwait(false);
        await button.TradeButtonChangedAsync(partner, TradeButtonState.Checked).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(partner.Inventory.Items, Has.Count.EqualTo(1));
            Assert.That(this.Player.Money, Is.EqualTo(4_700));
            Assert.That(partner.Money, Is.EqualTo(5_300));
            Assert.That(this.World.ActivityLog.FlushBatch(), Is.EqualTo(0));
            Assert.That(this.World.ActivityLog.RetryBufferCount, Is.EqualTo(1));
        });
        this.World.Logger.Errors.Clear();
    }

    /// <summary>A failing activity-log persistence writer or full queue must never hold up or undo a floor drop.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailingActivityLogPersistenceAndFullQueueDoNotUndoDropAsync()
    {
        this.World.ActivityLog.ConfigurePersistence(new ThrowingActivityLogPersistence());
        var valuable = this.Kind();
        valuable.Group = 14;
        valuable.Number = 13;
        valuable.Name = "Jewel of Bless";
        valuable.Durability = 10;
        valuable.IsDroppable = true;
        await this.AddAsync(Bag, valuable, 1).ConfigureAwait(false);

        for (var i = 0; i < ActivityLogService.QueueCapacity; i++)
        {
            this.World.ActivityLog.Enqueue(new ActivityLogEntry
            {
                Kind = ActivityEventKind.Grant,
                Account = "filler",
                ItemSummary = "filler",
            });
        }

        await new DropItemAction().DropItemAsync(this.Player, Bag, new Point(101, 101)).ConfigureAwait(false);
        var drops = this.World.FirstMap.GetObjects().OfType<DroppedItem>().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Inventory!.Items, Is.Empty);
            Assert.That(drops, Has.Count.EqualTo(1));
            Assert.That(drops[0].Item.Definition, Is.EqualTo(valuable));
            Assert.That(this.World.ActivityLog.DroppedCount, Is.EqualTo(1));
            Assert.That(this.World.ActivityLog.FlushBatch(), Is.EqualTo(0));
        });
        this.World.Logger.Errors.Clear();
    }

    private sealed class BlockingActivityLogPersistence(ManualResetEventSlim gate) : IActivityLogPersistence
    {
        private int _appendCalls;

        public int AppendCalls => Volatile.Read(ref this._appendCalls);

        public void AppendRows(string storageKey, IReadOnlyList<ActivityLogEntry> rows)
        {
            Interlocked.Increment(ref this._appendCalls);
            gate.Wait(TimeSpan.FromSeconds(5));
        }

        public IReadOnlyList<ActivityLogEntry> ReadRows(string storageKey, out int corruptRowsSkipped)
        {
            corruptRowsSkipped = 0;
            return [];
        }

        public int ArchiveExpired(string storageKey, string archiveKey, DateTime nowUtc, DateTime retentionCutoffUtc) => 0;
    }

    private sealed class ThrowingActivityLogPersistence : IActivityLogPersistence
    {
        public void AppendRows(string storageKey, IReadOnlyList<ActivityLogEntry> rows)
            => throw new IOException("Simulated activity log write failure.");

        public IReadOnlyList<ActivityLogEntry> ReadRows(string storageKey, out int corruptRowsSkipped)
        {
            corruptRowsSkipped = 0;
            return [];
        }

        public int ArchiveExpired(string storageKey, string archiveKey, DateTime nowUtc, DateTime retentionCutoffUtc)
            => throw new IOException("Simulated activity log archive failure.");
    }
}
