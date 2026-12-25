// <copyright file="MarketEngineTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading.Tasks;
using HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>
/// Unit and concurrency tests for the Item Market escrow engine (<see cref="MarketEngine"/>).
/// </summary>
[TestFixture]
public class MarketEngineTest
{
    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated temp directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-mkt-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Cleans up temp files.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Ten concurrent buyers racing on the same listing yield exactly ONE winner;
    /// every other buyer receives <see cref="MarketClaimResult.AlreadySoldOrMissing"/>.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ConcurrentBuyClaimsAllowExactlyOneWinner()
    {
        var engine = this.CreateEngine();
        var listed = engine.CreateListing("seller1", "Knight", SampleSword(), MarketCurrency.WCoinC, 500, DateTime.UtcNow, out var listing);
        Assert.That(listed, Is.EqualTo(MarketListResult.Success));
        Assert.That(listing, Is.Not.Null);

        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(1, 10).Select(i => Task.Run(async () =>
        {
            await startGate.Task.ConfigureAwait(false);
            return engine.TryClaimForBuy($"buyer{i}", listing!.Id, DateTime.UtcNow);
        })).ToArray();

        startGate.SetResult();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);

        Assert.That(results.Count(r => r.Result == MarketClaimResult.Claimed), Is.EqualTo(1));
        Assert.That(results.Count(r => r.Result == MarketClaimResult.AlreadySoldOrMissing), Is.EqualTo(9));
    }

    /// <summary>The desktop window's tests read this answer: own and other listings, a waiting item, waiting zen, a bag.</summary>
    [Test]
    public void TheDesktopGameReadsThisAnswer()
    {
        var now = new DateTime(2026, 12, 25, 1, 0, 0, DateTimeKind.Utc);
        var configuration = new MarketConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
            AllowZen = true,
            AllowWCoinC = true,
            AllowWCoinP = false,
            AllowGoblinPoints = true,
            FeePercent = 2.5,
            AccessFee = 1000,
            BuyerAccessFee = 200,
            ListingZenFee = 10_000,
            BannedItems = ["14:13"],
        };
        var engine = new MarketEngine(configuration, MarketStore.Open(configuration.FileName), enabled: true);
        MarketItemSnapshot Item(byte group, short number, string en, string vi, byte level = 0) =>
            new() { Group = group, Number = number, NameEn = en, NameVi = vi, Level = level, Durability = 20 };
        var sword = Item(0, 3, "Katana", "Kiếm Katana", 7);
        (sword.Skill, sword.Luck, sword.OptionLevel, sword.ExcellentOptions) = (true, true, 3, 4);
        Assert.That(engine.CreateListing("seller1", "Knight", sword, MarketCurrency.Zen, 1_500_000, now, out var other), Is.EqualTo(MarketListResult.Success));
        Assert.That(engine.CreateListing("buyer1", "Elf", Item(4, 0, "Short Bow", "Cung Ngắn"), MarketCurrency.GoblinPoints, 75, now.AddMinutes(1), out var own), Is.EqualTo(MarketListResult.Success));
        engine.Store.Mutate(data =>
        {
            data.PendingZen.Add(new() { SellerLogin = "buyer1", NetZen = 9750 });
            return (true, true);
        });
        DesktopAnswerFiles.Check(
            "market",
            MarketStateWriter.WriteAccountState(
                engine,
                "buyer1",
                [(12, Item(7, 0, "Bronze Helm", "Mũ Đồng", 3)), (30, Item(14, 13, "Jewel of Bless", "Ngọc Ước Nguyện"))],
                now.AddMinutes(2),
                "Listed",
                "Listed.",
                "Đã đăng bán."),
            other!.Id,
            own!.Id);
        DesktopAnswerFiles.Check("market-off", MarketStateWriter.WritePublic(new MarketEngine(new MarketConfiguration(), MarketStore.Open(null), enabled: false), now));
    }

    /// <summary>Banned items and disabled currencies are rejected cleanly.</summary>
    [Test]
    public void BannedItemsAndDisabledCurrenciesAreRejected()
    {
        var cfg = new MarketConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
            AllowWCoinC = true,
            AllowWCoinP = false,
            BannedItems = ["14:14"],
        };
        var engine = new MarketEngine(cfg, MarketStore.Open(cfg.FileName), enabled: true);

        var banned = engine.CreateListing("seller", "Knight", new MarketItemSnapshot { Group = 14, Number = 14, NameEn = "Jewel of Soul" }, MarketCurrency.WCoinC, 50, DateTime.UtcNow, out _);
        var disabledCur = engine.CreateListing("seller", "Knight", SampleSword(), MarketCurrency.WCoinP, 50, DateTime.UtcNow, out _);
        Assert.That(banned, Is.EqualTo(MarketListResult.ItemBanned));
        Assert.That(disabledCur, Is.EqualTo(MarketListResult.CurrencyDisabled));
    }

    /// <summary>Fees, seller self-buy block, rollback restore, escrow delivery, expiry, and audit log work end-to-end.</summary>
    [Test]
    public void EscrowLifecycleFeeRollbackAndExpiry()
    {
        var engine = this.CreateEngine(cfg =>
        {
            cfg.FeePercent = 5.0;
            cfg.MaxListingsPerAccount = 2;
            cfg.ExpiryHours = 24;
        });

        var now = new DateTime(2026, 11, 16, 10, 0, 0, DateTimeKind.Utc);
        Assert.That(engine.CreateListing("alice", "Alice", SampleSword(), MarketCurrency.Zen, 1000, now, out var l1), Is.EqualTo(MarketListResult.Success));
        Assert.That(engine.CreateListing("alice", "Alice", SampleSword(), MarketCurrency.WCoinC, 200, now, out var l2), Is.EqualTo(MarketListResult.Success));
        Assert.That(engine.CreateListing("alice", "Alice", SampleSword(), MarketCurrency.WCoinC, 300, now, out _), Is.EqualTo(MarketListResult.ListingLimitReached));

        // Seller cannot buy own listing
        Assert.That(engine.TryClaimForBuy("alice", l1!.Id, now).Result, Is.EqualTo(MarketClaimResult.CannotBuyOwnListing));

        // Payment failure rollback restores the listing
        var claim1 = engine.TryClaimForBuy("bob", l1.Id, now);
        Assert.That(claim1.Result, Is.EqualTo(MarketClaimResult.Claimed));
        Assert.That(claim1.FeeAmount, Is.EqualTo(50));
        Assert.That(claim1.NetAmount, Is.EqualTo(950));
        engine.RestoreClaimedListing(claim1.Listing!);

        // Successful buy moves item to buyer delivery & Zen payout to seller
        var claim2 = engine.TryClaimForBuy("bob", l1.Id, now.AddMinutes(5));
        Assert.That(claim2.Result, Is.EqualTo(MarketClaimResult.Claimed));
        engine.FinalizePurchase("bob", claim2, "game", now.AddMinutes(5), enqueueItemDelivery: true, enqueueZenPayout: true);

        Assert.That(engine.PeekDeliveries("bob"), Has.Count.EqualTo(1));
        Assert.That(engine.PeekZenPayouts("alice").Sum(z => z.NetZen), Is.EqualTo(950));
        engine.CompleteDelivery(engine.PeekDeliveries("bob")[0].Id);
        Assert.That(engine.PeekDeliveries("bob"), Is.Empty);

        // Expiry returns l2 to alice
        Assert.That(engine.ExpireDueListings(now.AddHours(25)), Is.EqualTo(1));
        Assert.That(engine.PeekDeliveries("alice"), Has.Count.EqualTo(1));
        var audit = engine.Store.Read(d => d.AuditLog.ToList());
        Assert.That(audit.Any(a => a.Action == "Buy" && a.ActorLogin == "bob" && a.NetAmount == 950), Is.True);
        Assert.That(audit.Any(a => a.Action == "Expire" && a.ListingId == l2!.Id), Is.True);
    }

    private static MarketItemSnapshot SampleSword() => new()
    {
        Group = 0,
        Number = 19,
        Level = 13,
        Durability = 255,
        Skill = true,
        Luck = true,
        OptionLevel = 4,
        ExcellentOptions = 3,
        NameEn = "Sword of Archangel",
        NameVi = "Kiếm Thiên Sứ",
    };

    /// <summary>
    /// A listing taken back when its item could not leave the bag is gone, nothing is delivered for it, and
    /// taking it back twice changes nothing.
    /// </summary>
    [Test]
    public void AWithdrawnListingLeavesNoTraceAndNoDelivery()
    {
        var engine = this.CreateEngine();
        var listed = engine.CreateListing("seller1", "Knight", SampleSword(), MarketCurrency.WCoinC, 500, DateTime.UtcNow, out var listing);
        Assert.That(listed, Is.EqualTo(MarketListResult.Success));

        Assert.That(engine.WithdrawListing(listing!.Id), Is.True);
        Assert.That(engine.WithdrawListing(listing.Id), Is.False);
        Assert.That(engine.Store.Read(d => d.Listings.Count), Is.Zero);
        Assert.That(engine.PeekDeliveries("seller1"), Is.Empty, "the item never left the bag, so nothing is owed");
    }

    /// <summary>
    /// Verifies durable pending-purchase records persist across uncertainty and reconcile cleanly by finalizing or restoring.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PendingPurchasePersistsAndReconcilesFinalizeOrRestoreAsync()
    {
        var engine = this.CreateEngine();
        var now = DateTime.UtcNow;
        engine.CreateListing("seller1", "Knight", SampleSword(), MarketCurrency.WCoinC, 500, now, out var l1);
        engine.CreateListing("seller1", "Knight", SampleSword(), MarketCurrency.WCoinC, 700, now, out var l2);
        var claim1 = engine.TryClaimForBuy("buyer1", l1!.Id, now);
        var claim2 = engine.TryClaimForBuy("buyer2", l2!.Id, now);
        var attempt1 = Guid.NewGuid();
        var attempt2 = Guid.NewGuid();

        engine.RecordPendingPurchase(attempt1, "buyer1", claim1, "website", $"market-buy:{l1!.Id}:{attempt1:N}", now);
        engine.RecordPendingPurchase(attempt2, "buyer2", claim2, "website", $"market-buy:{l2!.Id}:{attempt2:N}", now);
        Assert.That(engine.ListPendingPurchases(), Has.Count.EqualTo(2));

        // Probe returning null keeps record intact.
        var stillPending = await engine.ReconcilePendingPurchaseAsync(attempt1, (_, _) => Task.FromResult<bool?>(null), "reconcile", now).ConfigureAwait(false);
        Assert.That(stillPending, Is.False);
        Assert.That(engine.ListPendingPurchases(), Has.Count.EqualTo(2));

        // Probe returning true finalizes delivery and audit.
        var finalized = await engine.ReconcilePendingPurchaseAsync(attempt1, (_, _) => Task.FromResult<bool?>(true), "reconcile", now).ConfigureAwait(false);
        Assert.That(finalized, Is.True);
        Assert.That(engine.PeekDeliveries("buyer1"), Has.Count.EqualTo(1));

        // Probe returning false restores listing to active market.
        var restored = await engine.ReconcilePendingPurchaseAsync(attempt2, (_, _) => Task.FromResult<bool?>(false), "reconcile", now).ConfigureAwait(false);
        Assert.That(restored, Is.True);
        Assert.That(engine.Store.Read(d => d.Listings.Any(l => l.Id == l2.Id)), Is.True);
        Assert.That(engine.ListPendingPurchases(), Is.Empty);
    }

    private MarketEngine CreateEngine(Action<MarketConfiguration>? configure = null)
    {
        var cfg = new MarketConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
        };
        configure?.Invoke(cfg);
        return new MarketEngine(cfg, MarketStore.Open(cfg.FileName), enabled: true);
    }
}
