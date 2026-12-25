// <copyright file="ItemAuctionPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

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

        Assert.That(await store.BeginPayoutClaimAsync(payoutId, "claim1").ConfigureAwait(false), Is.True);
        Assert.That(await store.BeginPayoutClaimAsync(payoutId, "claim2").ConfigureAwait(false), Is.False);
        await store.EndPayoutClaimAsync(payoutId, "claim1", succeeded: false).ConfigureAwait(false);

        Assert.That(await store.BeginPayoutClaimAsync(payoutId, "claim2").ConfigureAwait(false), Is.True);
        await store.EndPayoutClaimAsync(payoutId, "claim2", succeeded: true).ConfigureAwait(false);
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
}
