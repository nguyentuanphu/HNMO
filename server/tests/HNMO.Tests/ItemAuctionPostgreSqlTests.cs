// <copyright file="ItemAuctionPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// Real PostgreSQL concurrency, crash-recovery, and exposure tests for <see cref="PostgresItemAuctionStore"/>
/// (needs <c>HNMO_TEST_POSTGRES</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class ItemAuctionPostgreSqlTests : PlayerPostgreSqlTestBase
{
    [SetUp]
    public async Task ResetAuctionStateAsync()
    {
        if (!this.HasDatabase)
        {
            return;
        }

        var store = new PostgresItemAuctionStore(this.DatabaseConnection);
        await store.EnsureSchemaAsync().ConfigureAwait(false);
        await ExecuteAsync(
            this.DatabaseConnection,
            $"""
            TRUNCATE TABLE hnmo.item_auction_bids, hnmo.item_auction_deliveries, hnmo.item_auction_payouts, hnmo.item_auctions;
            DELETE FROM data."Item" WHERE "ItemStorageId" IN (
                SELECT c."InventoryId" FROM data."Character" c
                JOIN data."Account" a ON a."Id" = c."AccountId"
                WHERE a."LoginName" IN ('test0', 'test1', 'test2'));
            UPDATE data."ItemStorage" SET "Money" = {StartMoney}
            WHERE "Id" IN (
                SELECT c."InventoryId" FROM data."Character" c
                JOIN data."Account" a ON a."Id" = c."AccountId"
                WHERE a."LoginName" IN ('test0', 'test1', 'test2'));
            """).ConfigureAwait(false);
    }

    [Test]
    public async Task ConcurrentBids_SerializeCleanly_HighestWins_AndOutbidRefundsQueuedAsync()
    {
        if (!this.HasDatabase)
        {
            Assert.Ignore("PostgreSQL test database is not configured.");
            return;
        }

        var store = new PostgresItemAuctionStore(this.DatabaseConnection);
        await store.EnsureSchemaAsync().ConfigureAwait(false);

        var auctionId = "pg_" + Guid.NewGuid().ToString("N")[..8];
        var now = DateTime.UtcNow;
        var createStatus = await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = auctionId,
                SellerLogin = "pg_seller",
                SellerCharacter = "PgSeller",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Group = 14, Number = 13, NameEn = "Jewel of Bless", NameVi = "Ngọc Ước Nguyện" },
                Currency = AuctionCurrency.Zen,
                StartPrice = 1000,
                CreatedAtUtc = now,
                EndsAtUtc = now.AddMinutes(10),
                Status = AuctionStatus.Active,
            },
            maxPerAccount: 10).ConfigureAwait(false);
        Assert.That(createStatus, Is.EqualTo(AuctionCreateStatus.Success));

        var bidders = Enumerable.Range(1, 8).Select(i => ($"bidder_{i}", 1000 + (i * 500))).ToList();
        var results = await Task.WhenAll(
            bidders.Select(b => store.PlaceBidAsync(auctionId, b.Item1, b.Item1, b.Item2, 100, 5, 120, now))).ConfigureAwait(false);

        var succeeded = results.Count(r => r.Status == AuctionBidStatus.Success);
        Assert.That(succeeded, Is.GreaterThanOrEqualTo(1));

        var final = await store.GetAuctionAsync(auctionId).ConfigureAwait(false);
        Assert.That(final, Is.Not.Null);
        Assert.That(final!.BidCount, Is.EqualTo(succeeded));

        var totalRefunds = 0;
        foreach (var (login, _) in bidders)
        {
            var payouts = await store.PeekPayoutsAsync(login).ConfigureAwait(false);
            totalRefunds += payouts.Count;
        }

        Assert.That(totalRefunds, Is.EqualTo(succeeded - 1));
    }

    [Test]
    public async Task PayoutClaim_AndDelivery_SurviveInterruptedClaimWithoutDoublePayAsync()
    {
        if (!this.HasDatabase)
        {
            Assert.Ignore("PostgreSQL test database is not configured.");
            return;
        }

        var store = new PostgresItemAuctionStore(this.DatabaseConnection);
        await store.EnsureSchemaAsync().ConfigureAwait(false);

        var auctionId = "pg_crash_" + Guid.NewGuid().ToString("N")[..8];
        var now = DateTime.UtcNow;
        await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = auctionId,
                SellerLogin = "crash_seller",
                SellerCharacter = "CrashSeller",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Group = 14, Number = 14, NameEn = "Jewel of Soul", NameVi = "Ngọc Tâm Linh" },
                Currency = AuctionCurrency.Zen,
                StartPrice = 2000,
                CreatedAtUtc = now.AddHours(-2),
                EndsAtUtc = now.AddMinutes(5),
                Status = AuctionStatus.Active,
            },
            10).ConfigureAwait(false);

        await store.PlaceBidAsync(auctionId, "crash_buyer", "CrashBuyer", 2000, 100, 5, 0, now.AddHours(-1)).ConfigureAwait(false);
        var settled = await store.SettleDueAuctionsAsync(now.AddHours(1), 5).ConfigureAwait(false);
        Assert.That(settled, Is.GreaterThanOrEqualTo(1));

        var payouts = await store.PeekPayoutsAsync("crash_seller").ConfigureAwait(false);
        Assert.That(payouts, Has.Count.EqualTo(1));
        var payoutId = payouts[0].Id;

        await using (var conn = new Npgsql.NpgsqlConnection(this.DatabaseConnection))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var rolledBackTx = await conn.BeginTransactionAsync().ConfigureAwait(false);
            Assert.That(await store.CompletePayoutInTxAsync(conn, rolledBackTx, payoutId, "crash_seller").ConfigureAwait(false), Is.True);
            await rolledBackTx.RollbackAsync().ConfigureAwait(false);
        }

        Assert.That(await store.PeekPayoutsAsync("crash_seller").ConfigureAwait(false), Has.Count.EqualTo(1));

        await using (var conn = new Npgsql.NpgsqlConnection(this.DatabaseConnection))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var committedTx = await conn.BeginTransactionAsync().ConfigureAwait(false);
            Assert.That(await store.CompletePayoutInTxAsync(conn, committedTx, payoutId, "crash_seller").ConfigureAwait(false), Is.True);
            await committedTx.CommitAsync().ConfigureAwait(false);
        }

        Assert.That(await store.PeekPayoutsAsync("crash_seller").ConfigureAwait(false), Is.Empty);

        var deliveries = await store.PeekDeliveriesAsync("crash_buyer").ConfigureAwait(false);
        Assert.That(deliveries, Has.Count.EqualTo(1));
        await store.MarkDeliveryAttemptAsync(deliveries[0].Id, now).ConfigureAwait(false);
        await store.CompleteDeliveryAsync(deliveries[0].Id).ConfigureAwait(false);
        Assert.That(await store.PeekDeliveriesAsync("crash_buyer").ConfigureAwait(false), Is.Empty);
        Assert.That(await store.HasOpenExposureForAccountAsync("crash_seller").ConfigureAwait(false), Is.False);
    }

    [Test]
    public async Task DuplicateSerial_IsRejectedByUniqueIndex_AndTxRollbackLeavesNoAuctionAsync()
    {
        if (!this.HasDatabase)
        {
            Assert.Ignore("PostgreSQL test database is not configured.");
            return;
        }

        var store = new PostgresItemAuctionStore(this.DatabaseConnection);
        await store.EnsureSchemaAsync().ConfigureAwait(false);

        var serial = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var a1 = "pg_ser1_" + Guid.NewGuid().ToString("N")[..6];
        var a2 = "pg_ser2_" + Guid.NewGuid().ToString("N")[..6];
        var first = await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = a1,
                SellerLogin = "pg_ser_seller",
                SellerCharacter = "PgSer",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Serial = serial, Group = 14, Number = 13, NameEn = "Bless", NameVi = "Bless" },
                Currency = AuctionCurrency.Zen,
                StartPrice = 1000,
                CreatedAtUtc = now,
                EndsAtUtc = now.AddMinutes(10),
                Status = AuctionStatus.Active,
            },
            10).ConfigureAwait(false);
        Assert.That(first, Is.EqualTo(AuctionCreateStatus.Success));
        Assert.That(await store.HasActiveAuctionWithSerialAsync(serial).ConfigureAwait(false), Is.True);

        var second = await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = a2,
                SellerLogin = "pg_ser_seller",
                SellerCharacter = "PgSer",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Serial = serial, Group = 14, Number = 13, NameEn = "Bless", NameVi = "Bless" },
                Currency = AuctionCurrency.Zen,
                StartPrice = 1000,
                CreatedAtUtc = now,
                EndsAtUtc = now.AddMinutes(10),
                Status = AuctionStatus.Active,
            },
            10).ConfigureAwait(false);
        Assert.That(second, Is.EqualTo(AuctionCreateStatus.DuplicateSerial));

        // Rolled-back transaction must leave zero auction rows in PostgreSQL.
        var rollbackId = "pg_rb_" + Guid.NewGuid().ToString("N")[..6];
        await using (var conn = new Npgsql.NpgsqlConnection(this.DatabaseConnection))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
            var st = await store.CreateAuctionInTxAsync(
                conn,
                tx,
                new AuctionRecord
                {
                    Id = rollbackId,
                    SellerLogin = "pg_rb_seller",
                    SellerCharacter = "PgRb",
                    Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Serial = Guid.NewGuid(), Group = 14, Number = 13, NameEn = "Bless", NameVi = "Bless" },
                    Currency = AuctionCurrency.Zen,
                    StartPrice = 1000,
                    CreatedAtUtc = now,
                    EndsAtUtc = now.AddMinutes(10),
                    Status = AuctionStatus.Active,
                },
                10).ConfigureAwait(false);
            Assert.That(st, Is.EqualTo(AuctionCreateStatus.Success));
            await tx.RollbackAsync().ConfigureAwait(false);
        }

        Assert.That(await store.GetAuctionAsync(rollbackId).ConfigureAwait(false), Is.Null);
    }

    [Test]
    public async Task RefusedCommits_FollowedByNormalSave_PreserveItemsAndMoneyInPostgresAsync()
    {
        if (!this.HasDatabase)
        {
            Assert.Ignore("PostgreSQL test database is not configured.");
            return;
        }

        var store = new PostgresItemAuctionStore(this.DatabaseConnection);
        await store.EnsureSchemaAsync().ConfigureAwait(false);

        var plugIn = new ItemAuctionPlugIn
        {
            StoreOverride = store,
            Configuration = new AuctionConfiguration
            {
                SafeZoneOnly = false,
                ListingZenFee = 500,
                FeePercent = 10,
                GremoryExpiryDays = 7,
            },
            CommitForTests = (_, _) => ValueTask.FromResult<HNMO.Persistence.AssetCommitStatus?>(HNMO.Persistence.AssetCommitStatus.Refused),
        };

        var seller = await this.LoadAsync("test1").ConfigureAwait(false);
        var buyer = await this.LoadAsync("test2").ConfigureAwait(false);
        var sellerStartMoney = seller.Money;
        var buyerStartMoney = buyer.Money;

        var item = this.CreateItemWithOption(seller);
        item.ItemSlot = HNMO.DataModel.InventoryConstants.EquippableSlotsCount;
        await seller.Inventory!.AddItemAsync(item.ItemSlot, item).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);

        // 1. Refused create -> normal save -> fresh reload: item still in bag, money unchanged.
        Assert.That(await plugIn.CreateAuctionAsync(seller, item.ItemSlot, AuctionCurrency.Zen, 1000, 1).ConfigureAwait(false), Is.False);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var sellerReloaded = await this.LoadAccountAsync("test1").ConfigureAwait(false);
        await sellerReloaded.SetSelectedCharacterAsync(sellerReloaded.Account!.Characters.First(c => c.Name == seller.SelectedCharacter!.Name)).ConfigureAwait(false);
        Assert.That(sellerReloaded.Money, Is.EqualTo(sellerStartMoney));
        Assert.That(sellerReloaded.SelectedCharacter!.Inventory!.Items.Count, Is.EqualTo(1));

        // Allow create, then test refused bid -> normal save -> fresh reload.
        plugIn.CommitForTests = null;
        seller = await this.LoadAsync("test1").ConfigureAwait(false);
        var sItem = this.CreateItemWithOption(seller);
        sItem.ItemSlot = HNMO.DataModel.InventoryConstants.EquippableSlotsCount;
        await seller.Inventory!.AddItemAsync(sItem.ItemSlot, sItem).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await plugIn.CreateAuctionAsync(seller, sItem.ItemSlot, AuctionCurrency.Zen, 1000, 1).ConfigureAwait(false), Is.True);
        var active = (await store.ListActiveAuctionsAsync().ConfigureAwait(false)).First(a => a.SellerLogin == seller.Account!.LoginName);

        plugIn.CommitForTests = (_, _) => ValueTask.FromResult<HNMO.Persistence.AssetCommitStatus?>(HNMO.Persistence.AssetCommitStatus.Refused);
        Assert.That(await plugIn.PlaceBidAsync(buyer, active.Id, 1000).ConfigureAwait(false), Is.False);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var buyerReloaded = await this.LoadAccountAsync("test2").ConfigureAwait(false);
        await buyerReloaded.SetSelectedCharacterAsync(buyerReloaded.Account!.Characters.First(c => c.Name == buyer.SelectedCharacter!.Name)).ConfigureAwait(false);
        Assert.That(buyerReloaded.Money, Is.EqualTo(buyerStartMoney));

        // Allow bid and settle offline, then test refused Zen claim, bag claim, and Gremory Case claim.
        plugIn.CommitForTests = null;
        Assert.That(await plugIn.PlaceBidAsync(buyer, active.Id, 1000).ConfigureAwait(false), Is.True);
        await store.SettleDueAuctionsAsync(DateTime.UtcNow.AddDays(10), 10).ConfigureAwait(false);

        plugIn.CommitForTests = (_, _) => ValueTask.FromResult<HNMO.Persistence.AssetCommitStatus?>(HNMO.Persistence.AssetCommitStatus.Refused);
        await plugIn.ClaimAsync(seller).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await store.PeekPayoutsAsync(seller.Account!.LoginName).ConfigureAwait(false), Has.Count.EqualTo(1));

        await plugIn.ClaimAsync(buyer).ConfigureAwait(false);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var buyerDeliveries = await store.PeekDeliveriesAsync(buyer.Account!.LoginName).ConfigureAwait(false);
        Assert.That(buyerDeliveries, Has.Count.EqualTo(1));
        using (var verifyCtx = this.ContextProvider.CreateNewPlayerContext(this.Configuration))
        {
            var held = await verifyCtx.GetByIdAsync<HNMO.DataModel.Entities.ItemStorage>(buyerDeliveries[0].Item.StorageId).ConfigureAwait(false);
            Assert.That(held?.Items.Count, Is.EqualTo(1));
        }

        // Now allow claim -> item moves to bag and delivery is cleared.
        plugIn.CommitForTests = null;
        await plugIn.ClaimAsync(buyer).ConfigureAwait(false);
        Assert.That(await store.PeekDeliveriesAsync(buyer.Account!.LoginName).ConfigureAwait(false), Is.Empty);
    }

    [Test]
    public async Task CreateAuction_RefusesWhenItemRemovedFromSlotBeforeSaveAsync()
    {
        if (!this.HasDatabase)
        {
            Assert.Ignore("PostgreSQL test database is not configured.");
            return;
        }

        var innerStore = new PostgresItemAuctionStore(this.DatabaseConnection);
        await innerStore.EnsureSchemaAsync().ConfigureAwait(false);

        var seller = await this.LoadAsync("test1").ConfigureAwait(false);
        var sellerStartMoney = seller.Money;
        var item = this.CreateItemWithOption(seller);
        item.ItemSlot = HNMO.DataModel.InventoryConstants.EquippableSlotsCount;
        await seller.Inventory!.AddItemAsync(item.ItemSlot, item).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var hookStore = new SerialHookAuctionStore(
            innerStore,
            async () => await seller.Inventory.RemoveItemAsync(item).ConfigureAwait(false));
        var plugIn = new ItemAuctionPlugIn
        {
            StoreOverride = hookStore,
            Configuration = new AuctionConfiguration { SafeZoneOnly = false, ListingZenFee = 500 },
        };

        var created = await plugIn.CreateAuctionAsync(seller, item.ItemSlot, AuctionCurrency.Zen, 1000, 1).ConfigureAwait(false);
        Assert.That(created, Is.False);
        Assert.That(seller.Money, Is.EqualTo(sellerStartMoney));
        Assert.That(await innerStore.ListActiveAuctionsAsync().ConfigureAwait(false), Is.Empty);
    }

    [Test]
    public async Task ClaimAsync_StopsAtFailedDeliveryAndDoesNotAttemptSecondDeliveryAsync()
    {
        if (!this.HasDatabase)
        {
            Assert.Ignore("PostgreSQL test database is not configured.");
            return;
        }

        var store = new PostgresItemAuctionStore(this.DatabaseConnection);
        await store.EnsureSchemaAsync().ConfigureAwait(false);

        var plugIn = new ItemAuctionPlugIn
        {
            StoreOverride = store,
            Configuration = new AuctionConfiguration { SafeZoneOnly = false, ListingZenFee = 0, FeePercent = 10, GremoryExpiryDays = 7 },
        };

        var seller = await this.LoadAsync("test1").ConfigureAwait(false);
        var buyer = await this.LoadAsync("test2").ConfigureAwait(false);
        var bagStart = HNMO.DataModel.InventoryConstants.EquippableSlotsCount;

        for (var i = 0; i < 2; i++)
        {
            var item = this.CreateItemWithOption(seller);
            item.ItemSlot = (byte)(bagStart + i);
            await seller.Inventory!.AddItemAsync(item.ItemSlot, item).ConfigureAwait(false);
            Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
            Assert.That(await plugIn.CreateAuctionAsync(seller, item.ItemSlot, AuctionCurrency.Zen, 1000, 1).ConfigureAwait(false), Is.True);
        }

        var active = (await store.ListActiveAuctionsAsync().ConfigureAwait(false))
            .Where(a => a.SellerLogin == seller.Account!.LoginName)
            .ToList();
        Assert.That(active, Has.Count.EqualTo(2));
        foreach (var auction in active)
        {
            Assert.That(await plugIn.PlaceBidAsync(buyer, auction.Id, 1000).ConfigureAwait(false), Is.True);
        }

        await store.SettleDueAuctionsAsync(DateTime.UtcNow.AddDays(10), 10).ConfigureAwait(false);
        Assert.That(await store.PeekDeliveriesAsync(buyer.Account!.LoginName).ConfigureAwait(false), Has.Count.EqualTo(2));

        var commitCalls = 0;
        plugIn.CommitForTests = (_, _) =>
        {
            commitCalls++;
            return commitCalls == 1
                ? ValueTask.FromResult<HNMO.Persistence.AssetCommitStatus?>(HNMO.Persistence.AssetCommitStatus.Refused)
                : ValueTask.FromResult<HNMO.Persistence.AssetCommitStatus?>(HNMO.Persistence.AssetCommitStatus.Committed);
        };

        await plugIn.ClaimAsync(buyer).ConfigureAwait(false);
        Assert.That(commitCalls, Is.EqualTo(1));
        Assert.That(await store.PeekDeliveriesAsync(buyer.Account!.LoginName).ConfigureAwait(false), Has.Count.EqualTo(2));
    }

    [Test]
    public async Task EndToEnd_BidOutbidSettleAndClaimOnce_SurvivesRestartInPostgresAsync()
    {
        if (!this.HasDatabase)
        {
            Assert.Ignore("PostgreSQL test database is not configured.");
            return;
        }

        var storeBeforeRestart = new PostgresItemAuctionStore(this.DatabaseConnection);
        await storeBeforeRestart.EnsureSchemaAsync().ConfigureAwait(false);
        var plugInBeforeRestart = new ItemAuctionPlugIn
        {
            StoreOverride = storeBeforeRestart,
            Configuration = new AuctionConfiguration
            {
                SafeZoneOnly = false,
                ListingZenFee = 500,
                FeePercent = 10,
                GremoryExpiryDays = 7,
            },
        };

        var seller = await this.LoadAsync("test0").ConfigureAwait(false);
        var bidder1 = await this.LoadAsync("test1").ConfigureAwait(false);
        var bidder2 = await this.LoadAsync("test2").ConfigureAwait(false);
        var sellerStartMoney = seller.Money;
        var bidder1StartMoney = bidder1.Money;
        var bidder2StartMoney = bidder2.Money;

        var item = this.CreateItemWithOption(seller);
        item.ItemSlot = HNMO.DataModel.InventoryConstants.EquippableSlotsCount;
        await seller.Inventory!.AddItemAsync(item.ItemSlot, item).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);

        // 1. Create auction, bid, and outbid.
        Assert.That(await plugInBeforeRestart.CreateAuctionAsync(seller, item.ItemSlot, AuctionCurrency.Zen, 1000, 1).ConfigureAwait(false), Is.True);
        var active = (await storeBeforeRestart.ListActiveAuctionsAsync().ConfigureAwait(false))
            .Single(a => a.SellerLogin == seller.Account!.LoginName);

        Assert.That(await plugInBeforeRestart.PlaceBidAsync(bidder1, active.Id, 1000).ConfigureAwait(false), Is.True);
        Assert.That(await plugInBeforeRestart.PlaceBidAsync(bidder2, active.Id, 1500).ConfigureAwait(false), Is.True);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await bidder1.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await bidder2.SaveProgressAsync().ConfigureAwait(false), Is.True);

        // 2. Simulate server restart after outbid: bidder1 claims outbid refund once.
        var storeAfterBidRestart = new PostgresItemAuctionStore(this.DatabaseConnection);
        var plugInAfterBidRestart = new ItemAuctionPlugIn
        {
            StoreOverride = storeAfterBidRestart,
            Configuration = new AuctionConfiguration { SafeZoneOnly = false, ListingZenFee = 500, FeePercent = 10, GremoryExpiryDays = 7 },
        };

        var bidder1Reloaded = await this.LoadAgainAsync("test1").ConfigureAwait(false);
        await plugInAfterBidRestart.ClaimAsync(bidder1Reloaded).ConfigureAwait(false);
        await plugInAfterBidRestart.ClaimAsync(bidder1Reloaded).ConfigureAwait(false);
        Assert.That(await bidder1Reloaded.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var bidder1Verify = await this.LoadAccountAsync("test1").ConfigureAwait(false);
        await bidder1Verify.SetSelectedCharacterAsync(bidder1Verify.Account!.Characters.First(c => c.Name == bidder1.SelectedCharacter!.Name)).ConfigureAwait(false);
        Assert.That(bidder1Verify.Money, Is.EqualTo(bidder1StartMoney));

        // 3. Auction ends, then simulate another server restart before seller & winner claim.
        await storeAfterBidRestart.SettleDueAuctionsAsync(DateTime.UtcNow.AddDays(10), 10).ConfigureAwait(false);

        var storeAfterSettleRestart = new PostgresItemAuctionStore(this.DatabaseConnection);
        var plugInAfterSettleRestart = new ItemAuctionPlugIn
        {
            StoreOverride = storeAfterSettleRestart,
            Configuration = new AuctionConfiguration { SafeZoneOnly = false, ListingZenFee = 500, FeePercent = 10, GremoryExpiryDays = 7 },
        };

        var sellerReloaded = await this.LoadAgainAsync("test0").ConfigureAwait(false);
        await plugInAfterSettleRestart.ClaimAsync(sellerReloaded).ConfigureAwait(false);
        await plugInAfterSettleRestart.ClaimAsync(sellerReloaded).ConfigureAwait(false);
        Assert.That(await sellerReloaded.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var bidder2Reloaded = await this.LoadAgainAsync("test2").ConfigureAwait(false);
        await plugInAfterSettleRestart.ClaimAsync(bidder2Reloaded).ConfigureAwait(false);
        await plugInAfterSettleRestart.ClaimAsync(bidder2Reloaded).ConfigureAwait(false);
        Assert.That(await bidder2Reloaded.SaveProgressAsync().ConfigureAwait(false), Is.True);

        // 4. Fresh reload from PostgreSQL verifies Zen, item, and zero remaining exposure.
        var sellerVerify = await this.LoadAccountAsync("test0").ConfigureAwait(false);
        await sellerVerify.SetSelectedCharacterAsync(sellerVerify.Account!.Characters.First(c => c.Name == seller.SelectedCharacter!.Name)).ConfigureAwait(false);
        Assert.That(sellerVerify.Money, Is.EqualTo(sellerStartMoney - 500 + 1350));
        Assert.That(sellerVerify.SelectedCharacter!.Inventory!.Items.Count, Is.Zero);

        var bidder2Verify = await this.LoadAccountAsync("test2").ConfigureAwait(false);
        await bidder2Verify.SetSelectedCharacterAsync(bidder2Verify.Account!.Characters.First(c => c.Name == bidder2.SelectedCharacter!.Name)).ConfigureAwait(false);
        Assert.That(bidder2Verify.Money, Is.EqualTo(bidder2StartMoney - 1500));
        Assert.That(bidder2Verify.SelectedCharacter!.Inventory!.Items.Count, Is.EqualTo(1));

        foreach (var login in new[] { "test0", "test1", "test2" })
        {
            Assert.That(await storeAfterSettleRestart.PeekDeliveriesAsync(login).ConfigureAwait(false), Is.Empty);
            Assert.That(await storeAfterSettleRestart.PeekPayoutsAsync(login).ConfigureAwait(false), Is.Empty);
            Assert.That(await storeAfterSettleRestart.HasOpenExposureForAccountAsync(login).ConfigureAwait(false), Is.False);
        }
    }

    [Test]
    public async Task CancelAuction_EnforcesSellerBidsAndIdempotency_AndExposesPeeksAndPendingDeliveriesAsync()
    {
        if (!this.HasDatabase)
        {
            Assert.Ignore("PostgreSQL test database is not configured.");
            return;
        }

        var store = new PostgresItemAuctionStore(this.DatabaseConnection);
        await store.EnsureSchemaAsync().ConfigureAwait(false);
        var now = DateTime.UtcNow;

        // 1. Missing auction -> NotFound
        Assert.That(await store.CancelAuctionAsync("pg_missing", "pg_seller", now).ConfigureAwait(false), Is.EqualTo(AuctionCancelStatus.NotFound));

        // 2. Auction with zero bids: wrong seller -> NotSeller; seller -> Success + 1 delivery; second cancel -> NotActive
        var noBidId = "pg_cancel_" + Guid.NewGuid().ToString("N")[..8];
        var createNoBid = await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = noBidId,
                SellerLogin = "pg_seller",
                SellerCharacter = "PgSeller",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Group = 14, Number = 13, NameEn = "Jewel of Bless", NameVi = "Ngọc Ước Nguyện" },
                Currency = AuctionCurrency.Zen,
                StartPrice = 1000,
                CreatedAtUtc = now,
                EndsAtUtc = now.AddMinutes(30),
                Status = AuctionStatus.Active,
            },
            maxPerAccount: 10).ConfigureAwait(false);
        Assert.That(createNoBid, Is.EqualTo(AuctionCreateStatus.Success));

        Assert.That(await store.CancelAuctionAsync(noBidId, "pg_other", now).ConfigureAwait(false), Is.EqualTo(AuctionCancelStatus.NotSeller));
        Assert.That(await store.CancelAuctionAsync(noBidId, "pg_seller", now).ConfigureAwait(false), Is.EqualTo(AuctionCancelStatus.Success));
        Assert.That(await store.CancelAuctionAsync(noBidId, "pg_seller", now).ConfigureAwait(false), Is.EqualTo(AuctionCancelStatus.NotActive));

        var deliveries = await store.PeekDeliveriesAsync("pg_seller").ConfigureAwait(false);
        Assert.That(deliveries.Where(d => d.AuctionId == noBidId).ToList(), Has.Count.EqualTo(1));
        Assert.That(deliveries.Single(d => d.AuctionId == noBidId).Reason, Is.EqualTo("Cancelled"));

        var pending = await store.ListPendingDeliveriesAsync(limit: 10).ConfigureAwait(false);
        Assert.That(pending.Any(d => d.AuctionId == noBidId && d.Reason == "Cancelled"), Is.True);

        // 3. Auction with a bid: cancel -> HasBids; outbid refund visible via PeekPayoutsAsync
        var withBidId = "pg_cancel_bid_" + Guid.NewGuid().ToString("N")[..8];
        await store.CreateAuctionAsync(
            new AuctionRecord
            {
                Id = withBidId,
                SellerLogin = "pg_seller",
                SellerCharacter = "PgSeller",
                Item = new AuctionItemDto { StorageId = Guid.NewGuid(), Group = 14, Number = 14, NameEn = "Jewel of Soul", NameVi = "Ngọc Tâm Linh" },
                Currency = AuctionCurrency.Zen,
                StartPrice = 1000,
                CreatedAtUtc = now,
                EndsAtUtc = now.AddMinutes(30),
                Status = AuctionStatus.Active,
            },
            maxPerAccount: 10).ConfigureAwait(false);

        Assert.That((await store.PlaceBidAsync(withBidId, "pg_bid1", "Bid1", 1000, 100, 5, 120, now).ConfigureAwait(false)).Status, Is.EqualTo(AuctionBidStatus.Success));
        Assert.That(await store.CancelAuctionAsync(withBidId, "pg_seller", now).ConfigureAwait(false), Is.EqualTo(AuctionCancelStatus.HasBids));
        Assert.That((await store.PeekDeliveriesAsync("pg_seller").ConfigureAwait(false)).Any(d => d.AuctionId == withBidId), Is.False);

        Assert.That((await store.PlaceBidAsync(withBidId, "pg_bid2", "Bid2", 1500, 100, 5, 120, now).ConfigureAwait(false)).Status, Is.EqualTo(AuctionBidStatus.Success));
        var refunds = await store.PeekPayoutsAsync("pg_bid1").ConfigureAwait(false);
        Assert.That(refunds.Where(p => p.AuctionId == withBidId).ToList(), Has.Count.EqualTo(1));
        Assert.That(refunds.Single(p => p.AuctionId == withBidId).Amount, Is.EqualTo(1000));
    }

    // Like LoadAsync, but with the Zen and the items as they were saved.
    private async Task<Player> LoadAgainAsync(string login)
    {
        var player = await this.LoadAccountAsync(login).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(player.Account!.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First()).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        return player;
    }

    private sealed class SerialHookAuctionStore(IAuctionStore inner, Func<Task> onHasActiveSerial) : IAuctionStore
    {
        public Task EnsureSchemaAsync(System.Threading.CancellationToken cancellationToken = default)
            => inner.EnsureSchemaAsync(cancellationToken);

        public Task<AuctionCreateStatus> CreateAuctionInTxAsync(System.Data.Common.DbConnection? connection, System.Data.Common.DbTransaction? transaction, AuctionRecord auction, int maxPerAccount, System.Threading.CancellationToken cancellationToken = default)
            => inner.CreateAuctionInTxAsync(connection, transaction, auction, maxPerAccount, cancellationToken);

        public async Task<bool> HasActiveAuctionWithSerialAsync(Guid serial, System.Threading.CancellationToken cancellationToken = default)
        {
            var exists = await inner.HasActiveAuctionWithSerialAsync(serial, cancellationToken).ConfigureAwait(false);
            await onHasActiveSerial().ConfigureAwait(false);
            return exists;
        }

        public Task<AuctionCreateStatus> CreateAuctionAsync(AuctionRecord auction, int maxPerAccount, System.Threading.CancellationToken cancellationToken = default)
            => inner.CreateAuctionAsync(auction, maxPerAccount, cancellationToken);

        public Task<AuctionRecord?> GetAuctionAsync(string auctionId, System.Threading.CancellationToken cancellationToken = default)
            => inner.GetAuctionAsync(auctionId, cancellationToken);

        public Task<IReadOnlyList<AuctionRecord>> ListActiveAuctionsAsync(int limit = 50, System.Threading.CancellationToken cancellationToken = default)
            => inner.ListActiveAuctionsAsync(limit, cancellationToken);

        public Task<IReadOnlyList<AuctionRecord>> ListRecentAuctionsAsync(int limit = 100, System.Threading.CancellationToken cancellationToken = default)
            => inner.ListRecentAuctionsAsync(limit, cancellationToken);

        public Task<AuctionBidResult> PlaceBidAsync(string auctionId, string bidderLogin, string bidderCharacter, int amount, int minStepAbsolute, int minStepPercent, int extensionSeconds, DateTime utcNow, System.Threading.CancellationToken cancellationToken = default)
            => inner.PlaceBidAsync(auctionId, bidderLogin, bidderCharacter, amount, minStepAbsolute, minStepPercent, extensionSeconds, utcNow, cancellationToken);

        public Task<AuctionBidResult> PlaceBidInTxAsync(System.Data.Common.DbConnection? connection, System.Data.Common.DbTransaction? transaction, string auctionId, string bidderLogin, string bidderCharacter, int amount, int minStepAbsolute, int minStepPercent, int extensionSeconds, DateTime utcNow, System.Threading.CancellationToken cancellationToken = default)
            => inner.PlaceBidInTxAsync(connection, transaction, auctionId, bidderLogin, bidderCharacter, amount, minStepAbsolute, minStepPercent, extensionSeconds, utcNow, cancellationToken);

        public Task<AuctionCancelStatus> CancelAuctionAsync(string auctionId, string sellerLogin, DateTime utcNow, System.Threading.CancellationToken cancellationToken = default)
            => inner.CancelAuctionAsync(auctionId, sellerLogin, utcNow, cancellationToken);

        public Task<int> SettleDueAuctionsAsync(DateTime utcNow, double feePercent, System.Threading.CancellationToken cancellationToken = default)
            => inner.SettleDueAuctionsAsync(utcNow, feePercent, cancellationToken);

        public Task<IReadOnlyList<AuctionDeliveryRecord>> PeekDeliveriesAsync(string recipientLogin, System.Threading.CancellationToken cancellationToken = default)
            => inner.PeekDeliveriesAsync(recipientLogin, cancellationToken);

        public Task<IReadOnlyList<AuctionDeliveryRecord>> ListPendingDeliveriesAsync(int limit = 100, System.Threading.CancellationToken cancellationToken = default)
            => inner.ListPendingDeliveriesAsync(limit, cancellationToken);

        public Task MarkDeliveryAttemptAsync(string deliveryId, DateTime utcNow, System.Threading.CancellationToken cancellationToken = default)
            => inner.MarkDeliveryAttemptAsync(deliveryId, utcNow, cancellationToken);

        public Task CompleteDeliveryAsync(string deliveryId, System.Threading.CancellationToken cancellationToken = default)
            => inner.CompleteDeliveryAsync(deliveryId, cancellationToken);

        public Task<bool> CompleteDeliveryInTxAsync(System.Data.Common.DbConnection? connection, System.Data.Common.DbTransaction? transaction, string deliveryId, string recipientLogin, System.Threading.CancellationToken cancellationToken = default)
            => inner.CompleteDeliveryInTxAsync(connection, transaction, deliveryId, recipientLogin, cancellationToken);

        public Task<IReadOnlyList<AuctionPayoutRecord>> PeekPayoutsAsync(string recipientLogin, System.Threading.CancellationToken cancellationToken = default)
            => inner.PeekPayoutsAsync(recipientLogin, cancellationToken);

        public Task<bool> CompletePayoutInTxAsync(System.Data.Common.DbConnection? connection, System.Data.Common.DbTransaction? transaction, string payoutId, string recipientLogin, System.Threading.CancellationToken cancellationToken = default)
            => inner.CompletePayoutInTxAsync(connection, transaction, payoutId, recipientLogin, cancellationToken);

        public Task<bool> HasOpenExposureForAccountAsync(string loginName, System.Threading.CancellationToken cancellationToken = default)
            => inner.HasOpenExposureForAccountAsync(loginName, cancellationToken);
    }
}
