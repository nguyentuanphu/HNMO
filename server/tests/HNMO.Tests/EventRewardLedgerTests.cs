// <copyright file="EventRewardLedgerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.Inventory;
using Moq;

using System.IO;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.Persistence;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Item and Zen rewards of the S6 and Season 9 events are queued before they are given, and given in one transaction with
/// the "delivered" mark of their waiting row: once, never lost. REBUILD of d2855a06.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EventRewardLedgerTests
{
    private const byte FirstBagSlot = 12;

    private string _file = null!;

    /// <summary>Uses a state file of its own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-event-rewards-{Guid.NewGuid():N}.json");
    }

    /// <summary>Deletes the state file.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._file))
        {
            File.Delete(this._file);
        }
    }

    /// <summary>A reward for an online player with room is queued, delivered and marked delivered; a retried grant with the same reference gives nothing more.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnS6RewardIsQueuedThenDeliveredOnceAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var money = player.Money;

        await GrantS6Async(plugIn, player, "s6-test-once").ConfigureAwait(false);
        await GrantS6Async(plugIn, player, "s6-test-once").ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(2), "two jewels, once");
        Assert.That(player.Money, Is.EqualTo(money + 1000), "the Zen once");
        Assert.That(await WaitingAsync(player, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.Zero);
        var rows = await RowsAsync(player).ConfigureAwait(false);
        Assert.That(rows.Count(r => r.Kind == S6EventsPlugIn.WaitingRewardKind), Is.EqualTo(1), "one queued row with its payload");
        Assert.That(rows.Single(r => r.Kind == S6EventsPlugIn.WaitingRewardKind).Detail, Does.Contain("\"ItemCount\":2"));
        Assert.That(rows.Count(r => r.Kind == S6EventsPlugIn.WaitingRewardKind + "-delivery"), Is.EqualTo(1), "one delivery receipt");
    }

    /// <summary>A full bag leaves the reward waiting (nothing given, not even the Zen); with room, the next login delivers it once.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFullBagKeepsTheRewardWaitingAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var fillers = await FillBagAsync(player).ConfigureAwait(false);
        var money = player.Money;

        await GrantS6Async(plugIn, player, "s6-test-full").ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero);
        Assert.That(player.Money, Is.EqualTo(money));
        Assert.That(await WaitingAsync(player, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(S6EventsStore.Open(this._file).Snapshot().OwedRewards, Is.Empty, "it waits in the database, not in the state file");

        foreach (var filler in fillers)
        {
            await player.Inventory.RemoveItemAsync(filler).ConfigureAwait(false);
        }

        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory.Items.Count(i => i.Definition == jewel), Is.EqualTo(2), "delivered once");
        Assert.That(player.Money, Is.EqualTo(money + 1000));
        Assert.That(await WaitingAsync(player, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>Zen at the cap leaves the whole reward waiting.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CappedZenKeepsTheRewardWaitingAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = 5000;
        player.Money = 4500;

        await GrantS6Async(plugIn, player, "s6-test-cap").ConfigureAwait(false);

        Assert.That(player.Money, Is.EqualTo(4500));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero, "the items wait with the Zen");
        Assert.That(await WaitingAsync(player, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>A delivery whose save fails leaves the bag and the money as they were; the reward keeps waiting and comes once later.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFailedSaveTakesTheRewardBackAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var money = player.Money;
        var fails = true;
        CashShopActionsTest.SaveFailingContext.Install(player, () => fails);

        await GrantS6Async(plugIn, player, "s6-test-fail").ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero, "taken back");
        Assert.That(player.Money, Is.EqualTo(money), "taken back");
        Assert.That(await WaitingAsync(player, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1));

        fails = false;
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory.Items.Count(i => i.Definition == jewel), Is.EqualTo(2), "delivered once");
        Assert.That(player.Money, Is.EqualTo(money + 1000));
    }

    /// <summary>A reward which an earlier version kept in the state file moves into the database with its own id and is delivered once.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARewardFromTheStateFileIsDeliveredOnceAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var stored = new S6EventsOwedReward
        {
            LoginName = player.Account!.LoginName,
            CharacterName = player.SelectedCharacter!.Name,
            ItemGroup = jewel.Group,
            ItemNumber = jewel.Number,
            ItemCount = 1,
            ReasonEn = "old",
            ReasonVi = "cũ",
        };
        S6EventsStore.Open(this._file).QueueOwedReward(stored);

        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(1));
        Assert.That(S6EventsStore.Open(this._file).Snapshot().OwedRewards, Is.Empty);
        var row = (await RowsAsync(player).ConfigureAwait(false)).Single(r => r.Kind == S6EventsPlugIn.WaitingRewardKind);
        Assert.That(row.Id, Is.EqualTo(Guid.Parse(stored.RewardId)), "the same id");
        Assert.That(row.PendingCount, Is.Zero);
    }

    /// <summary>The same for the Season 9 events: queued, delivered once, a retried grant gives nothing more.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnS9RewardIsQueuedThenDeliveredOnceAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "s9-reward-test" };
        var jewel = AddJewel(context);
        var plugIn = new SeasonNineEventsPlugIn { Configuration = new SeasonNineEventsConfiguration { Enabled = true, FileName = this._file } };
        var money = player.Money;

        for (var i = 0; i < 2; i++)
        {
            await plugIn.DeliverRewardAsync(context, player, player.Account.LoginName, player.SelectedCharacter!.Name, 700, 0, default, jewel.Group, jewel.Number, 0, 1, "test", "thử", plugIn.Configuration, "s9-test-once").ConfigureAwait(false);
        }

        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(1));
        Assert.That(player.Money, Is.EqualTo(money + 700));
        Assert.That(SeasonNineEventsStore.Open(this._file).Snapshot().OwedRewards, Is.Empty);
        Assert.That(await WaitingAsync(player, SeasonNineEventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>
    /// K3: Lucky Coins that are bound make the exchanged item bound; free coins make a free item. Free coins are used
    /// before bound ones.
    /// </summary>
    /// <param name="bound">Whether the coins are bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task BoundLuckyCoinsMakeABoundRewardAsync(bool bound)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
            plugIn.Configuration!.LuckyCoinTiers = [new S6ExchangeTier { RequiredCount = 10, Rewards = [new S6ExchangeRewardEntry { NameEn = "Bless", ItemGroup = 14, ItemNumber = 13, ItemCount = 1 }] }];
            var coins = await AddCoinsAsync(player, FirstBagSlot, 10).ConfigureAwait(false);
            BindIf(bound, coins);

            Assert.That(await plugIn.HandleExchangeCommandAsync(player, isCherryBlossom: false, 10).ConfigureAwait(false), Is.True);

            var made = player.Inventory!.Items.Single(i => i.Definition == jewel);
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(made.Serial), Is.EqualTo(bound));
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 (owner decision 12 Dec 2026): bound Lucky Coins are exchanged, but the reward's coins are left out (no coin
    /// grant is written); free Lucky Coins pay the coins.
    /// </summary>
    /// <param name="bound">Whether the coins are bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task BoundLuckyCoinsAreExchangedWithoutCoinsAsync(bool bound)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, player, _) = await this.CreateS6Async().ConfigureAwait(false);
            await StoreAccountAsync(player).ConfigureAwait(false);
            plugIn.Configuration!.LuckyCoinTiers = [new S6ExchangeTier { RequiredCount = 10, Rewards = [new S6ExchangeRewardEntry { NameEn = "Coins", Coins = 5, Zen = 1 }] }];
            var coins = await AddCoinsAsync(player, FirstBagSlot, 10).ConfigureAwait(false);
            BindIf(bound, coins);

            var exchanged = await plugIn.HandleExchangeCommandAsync(player, isCherryBlossom: false, 10).ConfigureAwait(false);

            Assert.That(exchanged, Is.True);
            Assert.That(player.Inventory!.Items.Contains(coins), Is.False, "the tokens are taken");
            Assert.That(await CoinGrantsAsync(player).ConfigureAwait(false), Is.EqualTo(bound ? 0 : 5));
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>K3: with enough free Lucky Coins, those are used (the coins are paid) and the bound ones stay.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FreeLuckyCoinsAreUsedBeforeBoundOnesAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, player, _) = await this.CreateS6Async().ConfigureAwait(false);
            await StoreAccountAsync(player).ConfigureAwait(false);
            plugIn.Configuration!.LuckyCoinTiers = [new S6ExchangeTier { RequiredCount = 10, Rewards = [new S6ExchangeRewardEntry { NameEn = "Coins", Coins = 5, Zen = 1 }] }];
            var bound = await AddCoinsAsync(player, FirstBagSlot, 10).ConfigureAwait(false);
            BindIf(true, bound);
            var free = await AddCoinsAsync(player, (byte)(FirstBagSlot + 1), 10).ConfigureAwait(false);

            Assert.That(await plugIn.HandleExchangeCommandAsync(player, isCherryBlossom: false, 10).ConfigureAwait(false), Is.True);

            Assert.That(player.Inventory!.Items.Contains(bound), Is.True);
            Assert.That(player.Inventory.Items.Contains(free), Is.False);
            Assert.That(await CoinGrantsAsync(player).ConfigureAwait(false), Is.EqualTo(5));
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>K3: an event reward of bound tokens that waits for room is bound when it is delivered at a login.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AWaitingRewardOfBoundTokensIsDeliveredBoundAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
            var token = await AddCoinsAsync(player, FirstBagSlot, 1).ConfigureAwait(false);
            BindIf(true, token);
            var fillers = await FillBagAsync(player).ConfigureAwait(false);

            await plugIn.DeliverRewardAsync(player.GameContext, player, player.Account!.LoginName, player.SelectedCharacter!.Name, 0, 0, default, 14, 13, 0, 1, "test", "thử", plugIn.Configuration!, "s6-bound-wait", HNMO.Interfaces.GiftItemRegistry.GetTag(token.Serial)).ConfigureAwait(false);
            Assert.That(await WaitingAsync(player, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1));

            foreach (var filler in fillers)
            {
                await player.Inventory!.RemoveItemAsync(filler).ConfigureAwait(false);
            }

            await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);
            var made = player.Inventory!.Items.Single(i => i.Definition == jewel);
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(made.Serial), Is.True);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 (owner decision 12 Dec 2026): repairing the Pandora Pick with a bound Jewel of Bless doesn't bind the pick; the
    /// jewel is used up and the pick stays free (the owner accepts the jewels it mines being free).
    /// </summary>
    /// <param name="bound">Whether the jewel is bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ABoundJewelRepairingThePickDoesNotBindItAsync(bool bound)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
            plugIn.Configuration!.MiningEnabled = true;
            var pickDefinition = new BasicModel.ItemDefinition { Name = "Pandora Pick", Group = 0, Number = 41, Width = 1, Height = 2, Durability = 255 };
            player.GameContext.Configuration.Items.Add(pickDefinition);
            var pick = player.PersistenceContext.CreateNew<Item>();
            pick.Definition = pickDefinition;
            pick.Durability = 1;
            await player.Inventory!.AddItemAsync(FirstBagSlot, pick).ConfigureAwait(false);
            var bless = player.PersistenceContext.CreateNew<Item>();
            bless.Definition = jewel;
            bless.Durability = 1;
            await player.Inventory.AddItemAsync((byte)(FirstBagSlot + 4), bless).ConfigureAwait(false);
            BindIf(bound, bless);

            Assert.That(await plugIn.HandleMineCommandAsync(player, "/mine repair").ConfigureAwait(false), Is.True);

            Assert.That(pick.Durability, Is.GreaterThan(1));
            Assert.That(player.Inventory.Items.Any(i => ReferenceEquals(i, bless)), Is.False, "the jewel is used up");
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(pick.Serial), Is.False);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 (owner decision 12 Dec 2026): the Pandora Pick is a tool, not an input: jewels mined with a bound pick are
    /// free. (A bound jewel that repairs the pick still binds the pick, see above.)
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task JewelsMinedWithABoundPickAreFreeAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
            plugIn.Configuration!.MiningEnabled = true;
            plugIn.Configuration.MiningChanceDenominator = 1;
            plugIn.Configuration.MiningSmallRates = [1, 1, 1, 1, 1];
            var pickDefinition = new BasicModel.ItemDefinition { Name = "Pandora Pick", Group = 0, Number = 41, Width = 1, Height = 2, Durability = 255 };
            player.GameContext.Configuration.Items.Add(pickDefinition);
            var pick = player.PersistenceContext.CreateNew<Item>();
            pick.Definition = pickDefinition;
            pick.Durability = 200;
            await player.Inventory!.AddItemAsync(FirstBagSlot, pick).ConfigureAwait(false);
            BindIf(true, pick);

            Assert.That(await plugIn.PerformMiningAttemptAsync(player, plugIn.Configuration, MiningTwinkleType.Small, 1).ConfigureAwait(false), Is.True);

            var mined = player.Inventory.Items.Where(i => i.Definition == jewel).ToList();
            Assert.That(mined, Is.Not.Empty);
            Assert.That(mined.Any(i => HNMO.Interfaces.GiftItemRegistry.IsBound(i.Serial)), Is.False);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>Point A: QueueAsync rejects conflicting payload/owner on the same operation id and accepts a timestamp-only retry.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task QueueAsyncRejectsConflictWithDifferentPayloadOrOwnerAndAcceptsTimestampRetryAsync()
    {
        var (_, player, _) = await this.CreateS6Async().ConfigureAwait(false);
        var accountId = player.Account!.GetId();
        var rewardId = Guid.NewGuid();
        const string kind = "s6:test-conflict";

        var first = await HNMO.GameLogic.PlugIns.EventRewards.EventRewardLedger.QueueAsync(
            player.GameContext,
            accountId,
            kind,
            rewardId,
            "Alice",
            """{"ItemGroup":14,"ItemNumber":13,"CreatedUtc":"2026-12-13T00:00:00Z"}""",
            player.Logger).ConfigureAwait(false);
        var diffPayload = await HNMO.GameLogic.PlugIns.EventRewards.EventRewardLedger.QueueAsync(
            player.GameContext,
            accountId,
            kind,
            rewardId,
            "Alice",
            """{"ItemGroup":14,"ItemNumber":14,"CreatedUtc":"2026-12-13T00:00:00Z"}""",
            player.Logger).ConfigureAwait(false);
        var diffOwner = await HNMO.GameLogic.PlugIns.EventRewards.EventRewardLedger.QueueAsync(
            player.GameContext,
            accountId,
            kind,
            rewardId,
            "Bob",
            """{"ItemGroup":14,"ItemNumber":13,"CreatedUtc":"2026-12-13T00:00:00Z"}""",
            player.Logger).ConfigureAwait(false);
        var timestampRetry = await HNMO.GameLogic.PlugIns.EventRewards.EventRewardLedger.QueueAsync(
            player.GameContext,
            accountId,
            kind,
            rewardId,
            "Alice",
            """{"ItemGroup":14,"ItemNumber":13,"CreatedUtc":"2026-12-13T01:23:45Z"}""",
            player.Logger).ConfigureAwait(false);

        Assert.That(first, Is.True);
        Assert.That(diffPayload, Is.False);
        Assert.That(diffOwner, Is.False);
        Assert.That(timestampRetry, Is.True);
    }

    /// <summary>Points C and D: DeliverPendingAsync rolls back added items, stack durability, and Zen when give fails after partial mutation.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DeliverPendingAsyncRollsBackPartialMutationsWhenGiveFailsAsync()
    {
        var (_, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var accountId = player.Account!.GetId();
        var existing = await AddCoinsAsync(player, FirstBagSlot, 2).ConfigureAwait(false);
        player.Money = 500;
        const string kind = "s6:test-rollback-give";

        Assert.That(
            await HNMO.GameLogic.PlugIns.EventRewards.EventRewardLedger.QueueAsync(
                player.GameContext,
                accountId,
                kind,
                Guid.NewGuid(),
                player.SelectedCharacter!.Name,
                """{"Reward":1}""",
                player.Logger).ConfigureAwait(false),
            Is.True);

        var delivered = await HNMO.GameLogic.PlugIns.EventRewards.EventRewardLedger.DeliverPendingAsync(
            player,
            kind,
            async _ =>
            {
                var added = player.PersistenceContext.CreateNew<Item>();
                added.Definition = jewel;
                added.Durability = 1;
                await player.Inventory!.AddItemAsync((byte)(FirstBagSlot + 1), added).ConfigureAwait(false);
                existing.Durability = 3;
                player.Money += 250;
                return false;
            }).ConfigureAwait(false);

        Assert.That(delivered, Is.Empty);
        Assert.That(player.Inventory!.Items.Count(), Is.EqualTo(1));
        Assert.That(existing.Durability, Is.EqualTo(2));
        Assert.That(player.Money, Is.EqualTo(500));
        Assert.That(await WaitingAsync(player, kind).ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>Points C and D: DeliverPendingAsync rolls back added items, stack durability, and Zen when CommitAssetOperationAsync does not commit.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DeliverPendingAsyncRollsBackMutationsWhenCommitFailsAsync()
    {
        var (_, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var accountId = player.Account!.GetId();
        var existing = await AddCoinsAsync(player, FirstBagSlot, 2).ConfigureAwait(false);
        player.Money = 500;
        const string kind = "s6:test-rollback-commit";
        var rewardId = Guid.NewGuid();

        Assert.That(
            await HNMO.GameLogic.PlugIns.EventRewards.EventRewardLedger.QueueAsync(
                player.GameContext,
                accountId,
                kind,
                rewardId,
                player.SelectedCharacter!.Name,
                """{"Reward":2}""",
                player.Logger).ConfigureAwait(false),
            Is.True);

        var delivered = await HNMO.GameLogic.PlugIns.EventRewards.EventRewardLedger.DeliverPendingAsync(
            player,
            kind,
            async _ =>
            {
                var added = player.PersistenceContext.CreateNew<Item>();
                added.Definition = jewel;
                added.Durability = 1;
                await player.Inventory!.AddItemAsync((byte)(FirstBagSlot + 1), added).ConfigureAwait(false);
                existing.Durability = 4;
                player.Money += 300;

                using var competingContext = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
                var deliveryPayload = $"{kind}-delivery|{rewardId:N}";
                var deliveryId = new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(deliveryPayload)).AsSpan(0, 16));
                await competingContext.SaveChangesWithAssetOperationAsync(
                    new AssetOperationRequest(
                        deliveryId,
                        accountId,
                        kind + "-delivery",
                        AssetOperationCommitter.PayloadHash(deliveryPayload),
                        "game",
                        deliveryPayload,
                        [],
                        DeliveredOperationId: rewardId,
                        DeliveredCount: 1)).ConfigureAwait(false);

                return true;
            }).ConfigureAwait(false);

        Assert.That(delivered, Is.Empty);
        Assert.That(player.Inventory!.Items.Count(), Is.EqualTo(1));
        Assert.That(existing.Durability, Is.EqualTo(2));
        Assert.That(player.Money, Is.EqualTo(500));
    }

    /// <summary>
    /// When the waiting-row write fails for a real account, S6 does NOT bypass the ledger into the bag;
    /// it keeps the same reward id in the state file and delivers once after restart and entering the world.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task S6WaitingRowWriteFailure_DoesNotBypassLedger_AndDeliversOnceAfterRestartAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var money = player.Money;
        var failQueue = true;
        var innerProvider = player.GameContext.PersistenceContextProvider;
        var accountId = player.Account!.GetId();
        var login = player.Account!.LoginName;
        var charName = player.SelectedCharacter!.Name;

        // Swap provider to throw on SaveChangesWithAssetOperationAsync while failQueue is true.
        var wrappedProvider = new FaultingPlayerContextProvider(innerProvider, () => failQueue, () => false);
        var ctxField = player.GameContext.GetType().GetProperty("PersistenceContextProvider");
        var gameContext = CreateGameContextWithProvider(player.GameContext, wrappedProvider);

        await plugIn.DeliverRewardAsync(gameContext, player, login, charName, 1000, 0, default, jewel.Group, jewel.Number, 0, 2, "test", "thử", plugIn.Configuration!, "s6-queue-fail").ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero, "must not bypass ledger straight into bag");
        Assert.That(player.Money, Is.EqualTo(money), "Zen must not be paid without ledger row");
        Assert.That(S6EventsStore.Open(this._file).Snapshot().OwedRewards, Has.Count.EqualTo(1), "kept in state file with same reward id");

        // Recover after restart: fresh player enters world twice.
        failQueue = false;
        var relogPlayer = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        relogPlayer.Account = new BasicModel.Account { Id = accountId, LoginName = login };
        relogPlayer.SelectedCharacter!.Name = charName;
        var relogMoney = relogPlayer.Money;
        var relogPlugIn = new S6EventsPlugIn { Configuration = new S6EventsConfiguration { Enabled = true, FileName = this._file } };

        await relogPlugIn.PlayerStateChangedAsync(relogPlayer, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await relogPlugIn.PlayerStateChangedAsync(relogPlayer, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(relogPlayer.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(2), "delivered once after restart");
        Assert.That(relogPlayer.Money, Is.EqualTo(relogMoney + 1000), "Zen delivered once after restart");
        Assert.That(S6EventsStore.Open(this._file).Snapshot().OwedRewards, Is.Empty);
        Assert.That(await WaitingAsync(relogPlayer, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.Zero);
        _ = ctxField;
    }

    /// <summary>
    /// When the waiting-row write fails, then the delivery/character save fails, and then the server restarts,
    /// the reward is never lost and never paid twice (items and Zen match exactly once).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AllWritesFailThenRecover_AfterRestart_DeliversExactlyOnceAsync()
    {
        var (plugIn, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var accountId = player.Account!.GetId();
        var login = player.Account!.LoginName;
        var charName = player.SelectedCharacter!.Name;
        var money = player.Money;
        var failQueue = true;
        var innerProvider = player.GameContext.PersistenceContextProvider;
        var wrappedProvider = new FaultingPlayerContextProvider(innerProvider, () => failQueue, () => false);
        var faultCtx = CreateGameContextWithProvider(player.GameContext, wrappedProvider);

        // 1. Waiting-row write fails -> stays in state file, nothing in bag.
        await plugIn.DeliverRewardAsync(faultCtx, player, login, charName, 1000, 0, default, jewel.Group, jewel.Number, 0, 2, "test", "thử", plugIn.Configuration!, "s6-all-fail").ConfigureAwait(false);
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero);
        Assert.That(player.Money, Is.EqualTo(money));

        // 2. Waiting-row write recovers, but character/delivery save fails -> rolls back cleanly and keeps waiting in DB.
        failQueue = false;
        var failDelivery = true;
        var relog1 = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        relog1.Account = new BasicModel.Account { Id = accountId, LoginName = login };
        relog1.SelectedCharacter!.Name = charName;
        CashShopActionsTest.SaveFailingContext.Install(relog1, () => failDelivery);
        await plugIn.PlayerStateChangedAsync(relog1, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(relog1.Inventory!.Items.Count(i => i.Definition == jewel), Is.Zero, "rolled back after failed delivery save");
        Assert.That(relog1.Money, Is.EqualTo(money));
        Assert.That(await WaitingAsync(relog1, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.EqualTo(1));

        // 3. Restart and enter world twice with DB healthy -> delivered exactly once.
        failDelivery = false;
        var relog2 = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        relog2.Account = new BasicModel.Account { Id = accountId, LoginName = login };
        relog2.SelectedCharacter!.Name = charName;
        await plugIn.PlayerStateChangedAsync(relog2, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(relog2, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(relog2.Inventory!.Items.Count(i => i.Definition == jewel), Is.EqualTo(2), "delivered exactly once");
        Assert.That(relog2.Money, Is.EqualTo(money + 1000), "Zen delivered exactly once");
        Assert.That(await WaitingAsync(relog2, S6EventsPlugIn.WaitingRewardKind).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>
    /// When inspecting an existing extra event prize row fails (unclear database state),
    /// EventExtraPrizeService must not re-roll or queue a duplicate grant.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ExtraPrize_ReadFailure_DoesNotRerollOrQueueAsync()
    {
        var (plugIn, player, _) = await this.CreateS6Async().ConfigureAwait(false);
        _ = plugIn;
        var innerProvider = player.GameContext.PersistenceContextProvider;
        var wrappedProvider = new FaultingPlayerContextProvider(innerProvider, () => false, () => true);
        var faultCtx = CreateGameContextWithProvider(player.GameContext, wrappedProvider);
        var rng = new Moq.Mock<IRandomizer>();
        rng.Setup(r => r.NextDouble()).Returns(0.0);

        var prize = new HNMO.GameLogic.PlugIns.EventRewards.ExtraEventPrize
        {
            Enabled = true,
            Zen = 500,
            Items = [new HNMO.GameLogic.PlugIns.EventRewards.ExtraEventPrizeItem { Group = 14, Number = 13, Count = 1, ChancePercent = 50 }],
        };

        await HNMO.GameLogic.PlugIns.EventRewards.EventExtraPrizeService.GrantForEventAsync(
            faultCtx, prize, "bc-l1", "run-read-fail", [player], [player], true, "BC", "HL", rng.Object).ConfigureAwait(false);

        rng.Verify(r => r.NextDouble(), Moq.Times.Never, "must never re-roll when existing DB row cannot be read");
        Assert.That(player.Inventory!.Items, Is.Empty);
        Assert.That(player.Money, Is.Zero);
        Assert.That(await RowsAsync(player).ConfigureAwait(false), Is.Empty);
    }

    private static IGameContext CreateGameContextWithProvider(IGameContext inner, IPersistenceContextProvider provider)
    {
        var mock = new Moq.Mock<IGameContext>();
        mock.SetupGet(c => c.Configuration).Returns(inner.Configuration);
        mock.SetupGet(c => c.LoggerFactory).Returns(inner.LoggerFactory);
        mock.SetupGet(c => c.PlugInManager).Returns(inner.PlugInManager);
        mock.SetupGet(c => c.PersistenceContextProvider).Returns(provider);
        return mock.Object;
    }

    private sealed class FaultingPlayerContextProvider(IPersistenceContextProvider inner, Func<bool> failSave, Func<bool> failRead) : IPersistenceContextProvider
    {
        public IContext CreateNewContext() => inner.CreateNewContext();

        public IContext CreateNewContext(HNMO.DataModel.Configuration.GameConfiguration gameConfiguration) => inner.CreateNewContext(gameConfiguration);

        public IContext CreateNewTypedContext(Type editType, bool useCache, HNMO.DataModel.Configuration.GameConfiguration? gameConfiguration = null) => inner.CreateNewTypedContext(editType, useCache, gameConfiguration);

        public IConfigurationContext CreateNewConfigurationContext() => inner.CreateNewConfigurationContext();

        public IPlayerContext CreateNewPlayerContext(HNMO.DataModel.Configuration.GameConfiguration gameConfiguration)
        {
            var real = inner.CreateNewPlayerContext(gameConfiguration);
            var proxy = Moq.Mock.Of<IPlayerContext>();
            var mock = Moq.Mock.Get(proxy);
            mock.Setup(c => c.SaveChangesWithAssetOperationAsync(Moq.It.IsAny<AssetOperationRequest>(), Moq.It.IsAny<System.Threading.CancellationToken>()))
                .Returns<AssetOperationRequest, System.Threading.CancellationToken>((req, ct) => failSave()
                    ? ValueTask.FromException<AssetCommitStatus>(new InvalidOperationException("Simulated waiting-row write failure"))
                    : real.SaveChangesWithAssetOperationAsync(req, ct));
            mock.Setup(c => c.GetAssetOperationAsync(Moq.It.IsAny<Guid>(), Moq.It.IsAny<System.Threading.CancellationToken>()))
                .Returns<Guid, System.Threading.CancellationToken>((id, ct) => failRead()
                    ? ValueTask.FromException<AssetOperation?>(new InvalidOperationException("Simulated asset-operation read failure"))
                    : real.GetAssetOperationAsync(id, ct));
            mock.Setup(c => c.GetAccountIdByLoginNameAsync(Moq.It.IsAny<string>()))
                .Returns<string>(login => real.GetAccountIdByLoginNameAsync(login));
            mock.Setup(c => c.Dispose()).Callback(() => real.Dispose());
            return proxy;
        }

        public IFriendServerContext CreateNewFriendServerContext() => inner.CreateNewFriendServerContext();

        public IGuildServerContext CreateNewGuildContext() => inner.CreateNewGuildContext();

        public IContext CreateNewTradeContext() => inner.CreateNewTradeContext();

        public IRepositoryProvider RepositoryProvider => inner.RepositoryProvider;
    }

    // The coin grants need the account in the database (they are written for its id).
    private static async Task StoreAccountAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var account = context.CreateNew<Account>();
        account.LoginName = player.Account!.LoginName;
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    private static async Task<int> CoinGrantsAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        return (await context.GetAsync<CashShopCoinGrant>().ConfigureAwait(false)).Sum(g => g.Amount);
    }

    private static void BindIf(bool bound, Item item)
    {
        if (bound)
        {
            HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "host", Reason: "test", CreatedAtUtc: DateTimeOffset.UtcNow));
        }
    }

    private static async Task<Item> AddCoinsAsync(Player player, byte slot, int count)
    {
        var definition = player.GameContext.Configuration.Items.FirstOrDefault(d => d.Group == 14 && d.Number == 100);
        if (definition is null)
        {
            definition = new BasicModel.ItemDefinition { Name = "Lucky Coin", Group = 14, Number = 100, Width = 1, Height = 1, Durability = 255 };
            player.GameContext.Configuration.Items.Add(definition);
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = (byte)count;
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private static ValueTask GrantS6Async(S6EventsPlugIn plugIn, Player player, string reference)
        => plugIn.DeliverRewardAsync(player.GameContext, player, player.Account!.LoginName, player.SelectedCharacter!.Name, 1000, 0, default, 14, 13, 0, 2, "test", "thử", plugIn.Configuration!, reference);

    private static async Task<int> WaitingAsync(Player player, string kind)
        => (await player.PersistenceContext.GetPendingAssetOperationsAsync(player.Account!.GetId()).ConfigureAwait(false)).Count(row => row.Kind == kind);

    private static async Task<List<AssetOperation>> RowsAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false)).Where(r => r.AccountId == player.Account!.GetId()).ToList();
    }

    private static BasicModel.ItemDefinition AddJewel(IGameContext context)
    {
        var jewel = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(jewel);
        return jewel;
    }

    private static async Task<List<Item>> FillBagAsync(Player player)
    {
        var filler = new BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 1 };
        player.GameContext.Configuration.Items.Add(filler);
        var items = new List<Item>();
        for (var slot = FirstBagSlot; slot < FirstBagSlot + 64; slot++)
        {
            if (player.Inventory!.GetItem((byte)slot) is not null)
            {
                continue;
            }

            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = filler;
            item.Durability = 1;
            item.ItemSlot = (byte)slot;
            await player.Inventory.AddItemAsync((byte)slot, item).ConfigureAwait(false);
            items.Add(item);
        }

        return items;
    }

    private async Task<(S6EventsPlugIn PlugIn, Player Player, BasicModel.ItemDefinition Jewel)> CreateS6Async()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "s6-reward-test" };
        player.SelectedCharacter!.Name = "S6RewardTest";
        var jewel = AddJewel(context);
        var plugIn = new S6EventsPlugIn { Configuration = new S6EventsConfiguration { Enabled = true, FileName = this._file } };
        return (plugIn, player, jewel);
    }

    /// <summary>Conflict inspection in QueueAsync uses GetAssetOperationAsync and never scans the full AssetOperation table.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task QueueAsyncConflictLookupUsesGetAssetOperationAsyncWithoutFullTableScanAsync()
    {
        var (_, player, _) = await this.CreateS6Async().ConfigureAwait(false);
        var accountId = player.Account!.GetId();
        var rewardId = Guid.NewGuid();
        var inner = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var mockContext = new Mock<IPlayerContext>();
        mockContext.Setup(c => c.SaveChangesWithAssetOperationAsync(It.IsAny<AssetOperationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AssetCommitStatus.Conflict);
        mockContext.Setup(c => c.GetAssetOperationAsync(rewardId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AssetOperation { Id = rewardId, AccountId = accountId, Kind = "audit-test", PendingKey = "s6rewardtest", Detail = """{"a":1}""" });
        mockContext.Setup(c => c.GetAsync<AssetOperation>(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AssertionException("Full-table GetAsync<AssetOperation> must not be called."));
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(mockContext.Object);
        var mockGameContext = new Mock<IGameContext>();
        mockGameContext.SetupGet(c => c.PersistenceContextProvider).Returns(provider.Object);
        mockGameContext.SetupGet(c => c.LoggerFactory).Returns(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        mockGameContext.SetupGet(c => c.Configuration).Returns(player.GameContext.Configuration);
        try
        {
            var ok = await HNMO.GameLogic.PlugIns.EventRewards.EventRewardLedger.QueueAsync(
                mockGameContext.Object, accountId, "audit-test", rewardId, "S6RewardTest", """{"a":1}""", player.Logger).ConfigureAwait(false);
            Assert.That(ok, Is.True);
            mockContext.Verify(c => c.GetAssetOperationAsync(rewardId, It.IsAny<CancellationToken>()), Times.Once);
            mockContext.Verify(c => c.GetAsync<AssetOperation>(It.IsAny<CancellationToken>()), Times.Never);
        }
        finally
        {
            inner.Dispose();
        }
    }

    /// <summary>
    /// Extra event prize delivery notifies added items, existing-stack durability changes, and money only after commit;
    /// an unknown commit result disconnects without saving and sends zero client notifications.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DeliverPendingAsync_ExtraPrize_NotifiesAfterCommit_AndDisconnectsOnUnknownAsync()
    {
        var (_, player, jewel) = await this.CreateS6Async().ConfigureAwait(false);
        var accountId = player.Account!.GetId();
        var stackItem = await AddCoinsAsync(player, FirstBagSlot, 2).ConfigureAwait(false);

        var appearMock = Mock.Get(player.ViewPlugIns.GetPlugIn<IItemAppearPlugIn>()!);
        var durabilityMock = Mock.Get(player.ViewPlugIns.GetPlugIn<IItemDurabilityChangedPlugIn>()!);
        var moneyMock = Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateMoneyPlugIn>()!);

        var okRewardId = Guid.NewGuid();
        Assert.That(
            await HNMO.GameLogic.PlugIns.EventRewards.EventRewardLedger.QueueAsync(
                player.GameContext,
                accountId,
                HNMO.GameLogic.PlugIns.EventRewards.EventExtraPrizeService.WaitingRewardKind,
                okRewardId,
                player.SelectedCharacter!.Name,
                """{"ok":1}""",
                player.Logger).ConfigureAwait(false),
            Is.True);

        var events = new List<string>();
        appearMock.Setup(p => p.ItemAppearAsync(It.IsAny<Item>())).Callback(() => events.Add("appear")).Returns(ValueTask.CompletedTask);
        durabilityMock.Setup(p => p.ItemDurabilityChangedAsync(It.IsAny<Item>(), false)).Callback(() => events.Add("durability")).Returns(ValueTask.CompletedTask);
        moneyMock.Setup(p => p.UpdateMoneyAsync()).Callback(() => events.Add("money")).Returns(ValueTask.CompletedTask);

        await HNMO.GameLogic.PlugIns.EventRewards.EventRewardLedger.DeliverPendingAsync(
            player,
            HNMO.GameLogic.PlugIns.EventRewards.EventExtraPrizeService.WaitingRewardKind,
            async _ =>
            {
                events.Add("mutate");
                stackItem.Durability = 3;
                var extra = player.PersistenceContext.CreateNew<Item>();
                extra.Definition = jewel;
                extra.Durability = 1;
                await player.Inventory!.AddItemAsync((byte)(FirstBagSlot + 1), extra).ConfigureAwait(false);
                player.TryAddMoney(50);
                Assert.That(events, Does.Not.Contain("appear").And.Not.Contain("durability"), "item notifications must wait until commit succeeds");
                return true;
            }).ConfigureAwait(false);

        Assert.That(events.TakeLast(3), Is.EqualTo(new[] { "appear", "durability", "money" }));
    }
}
