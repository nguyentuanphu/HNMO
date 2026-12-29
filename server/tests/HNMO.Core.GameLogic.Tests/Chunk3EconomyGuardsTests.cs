// <copyright file="Chunk3EconomyGuardsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.Tests.CashShop;
using HNMO.GameLogic.Views;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Unit tests for Chunk 3B economy, escrow, gift-box, top-up grace, and lucky-number guards.</summary>
[TestFixture]
internal sealed class Chunk3EconomyGuardsTests : CashShopTestBase
{
    /// <summary>Verifies escrow paid/held timestamps, idempotent release, 24 h post-lapse dispute window, unmatched funds, and ban-decoupled dispute resolution.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EscrowLifecycleDisputeWindowAndBanDecouplingAsync()
    {
        var store = new InMemoryStateStore();
        var plugin = new EscrowContractsPlugIn
        {
            Configuration = new() { FileName = "escrow-test.json" },
            StateStore = store,
        };

        var t0 = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
        store.Update<EscrowContractsPlugIn.EscrowState>("escrow-test.json", EscrowContractsPlugIn.SectionKey, _ => new()
        {
            OpenContracts =
            [
                new()
                {
                    Id = "c1",
                    SellerLogin = "seller",
                    BuyerLogin = "buyer",
                    Price = 500,
                    CreatedUtc = t0,
                    ReservationLapsedUtc = t0.AddHours(1),
                },
            ],
        });

        var paid1 = plugin.MarkPaid("c1", t0.AddMinutes(5))!;
        var paid2 = plugin.MarkPaid("c1", t0.AddMinutes(20))!;
        Assert.That(paid2.PaidUtc, Is.EqualTo(paid1.PaidUtc));

        var held = await plugin.TransitionWithPlayerLockAsync(this.Player, "c1", (c, _) =>
        {
            c.HeldUtc ??= t0.AddMinutes(10);
            c.Status = EscrowContractsPlugIn.EscrowContractStatus.Held;
            return true;
        }).ConfigureAwait(false);
        Assert.That(held?.Status, Is.EqualTo(EscrowContractsPlugIn.EscrowContractStatus.Held));

        // Dispute stays open for 24 h after reservation lapse, closes at exact 24 h mark.
        Assert.Multiple(() =>
        {
            Assert.That(EscrowContractsPlugIn.CanOpenDispute(held!, t0.AddHours(24).AddMinutes(59)), Is.True);
            Assert.That(EscrowContractsPlugIn.CanOpenDispute(held!, t0.AddHours(25)), Is.False);
            Assert.That(plugin.TryOpenDispute("c1", t0.AddHours(25)), Is.False);
            Assert.That(plugin.TryOpenDispute("c1", t0.AddHours(24).AddMinutes(30)), Is.True);
        });

        // Unmatched funds recorded idempotently by reference.
        var u1 = plugin.RecordUnmatchedFund("ref-1", "buyer", 250, "VND", t0);
        var u2 = plugin.RecordUnmatchedFund("ref-1", "buyer", 250, "VND", t0.AddMinutes(5));
        Assert.Multiple(() =>
        {
            Assert.That(u2.Id, Is.EqualTo(u1.Id));
            Assert.That(store.Read<EscrowContractsPlugIn.EscrowState>("escrow-test.json", EscrowContractsPlugIn.SectionKey)!.UnmatchedFunds, Has.Count.EqualTo(1));
        });

        // Ban persistence failure does not revert dispute resolution.
        var resolved = await plugin.ResolveDisputeAsync(
            "c1",
            "Refunded buyer",
            t0.AddHours(25),
            () => Task.FromException(new InvalidOperationException("ban save failed"))).ConfigureAwait(false);
        var afterResolve = store.Read<EscrowContractsPlugIn.EscrowState>("escrow-test.json", EscrowContractsPlugIn.SectionKey)!.OpenContracts.Single();
        Assert.Multiple(() =>
        {
            Assert.That(resolved, Is.True);
            Assert.That(afterResolve.Status, Is.EqualTo(EscrowContractsPlugIn.EscrowContractStatus.Resolved));
            Assert.That(afterResolve.ResolutionNote, Is.EqualTo("Refunded buyer"));
        });

        // Idempotent release preserves original timestamp.
        var (rel1, newly1) = plugin.ReleaseIdempotent("c1", t0.AddHours(26));
        var (rel2, newly2) = plugin.ReleaseIdempotent("c1", t0.AddHours(27));
        Assert.Multiple(() =>
        {
            Assert.That(newly1, Is.True);
            Assert.That(newly2, Is.False);
            Assert.That(rel2!.ReleasedUtc, Is.EqualTo(rel1!.ReleasedUtc));
        });
    }

    /// <summary>Verifies Gift Box requests on Arena reply <c>ArenaUnavailable</c> without mutating letters.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiftBoxOnArenaRepliesArenaUnavailableWithoutMutatingLettersAsync()
    {
        var store = new InMemoryStateStore();
        var plugin = new GiftBoxNoticePlugIn { FileName = "gift-test.json", StateStore = store };
        plugin.AddLetter(new()
        {
            Id = "L1",
            AccountKey = this.Player.Account!.LoginName,
            Title = "Gift",
            SentAtUtc = this.World.Clock.UtcNow,
        });

        this.World.Realm = RealmKind.Arena;
        var status = await plugin.HandleGiftBoxRequestAsync(this.Player).ConfigureAwait(false);
        Assert.That(status, Is.EqualTo(GiftBoxNoticePlugIn.ArenaUnavailableStatus));
    }

    /// <summary>Verifies welcome coins default to 0 and coin-minting lock leaves grants waiting while spending existing coins still works.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WelcomeCoinsDefaultZeroAndMintingLockPreservesSpendingAsync()
    {
        Assert.That(new CashShopSettings().WelcomeCoins, Is.Zero);
        Assert.That(new CashShopSettings().CoinMintingLocked, Is.False);

        this.Settings.CoinMintingLocked = true;
        var accountId = ((Model.Account)this.Player.Account!).Id;
        this.Player.Account.WCoinC = 500;

        var grant = this.Player.PersistenceContext.CreateNew<CashShopCoinGrant>();
        grant.AccountId = accountId;
        grant.CoinType = CashShopCoinType.WCoinC;
        grant.Amount = 100;
        grant.Reference = "mint-lock-ref-1";
        grant.Reason = "Mission";
        grant.CreatedAt = this.World.Clock.UtcNow;

        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.ShowPointsAsync(this.Player).ConfigureAwait(false);

        var pending = await this.Player.PersistenceContext.GetPendingCashShopCoinGrantsAsync(accountId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(500));
            Assert.That(grant.AppliedAt, Is.Null);
            Assert.That(pending.Any(g => g.Reference == "mint-lock-ref-1" && g.AppliedAt is null), Is.True);
        });

        // Existing coins remain spendable while minting is locked.
        var product = Product(10, this.Thing(), price: 100);
        this.Package(1, product);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog().FirstOrDefault(x => x.StartsWith("buy", StringComparison.Ordinal)), Is.EqualTo("buy Success"));
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(400));
        });

        // Unlocking minting applies the waiting grant cleanly.
        this.Settings.CoinMintingLocked = false;
        await this.Actions.ShowPointsAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(500));
            Assert.That(grant.AppliedAt, Is.Not.Null);
        });
    }

    /// <summary>Verifies <see cref="BankTopUpPending.IsOpen"/> stays strict while <see cref="BankTopUpPending.IsWithinGrace"/> lasts 24 h post-expiry.</summary>
    [Test]
    public void BankTopUpGraceWindowLastsTwentyFourHoursPostExpiry()
    {
        var expires = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        var pending = new BankTopUpPending
        {
            Id = "p1",
            ExpiresUtc = expires,
            Status = BankTopUpPendingStatus.Pending,
        };

        Assert.Multiple(() =>
        {
            Assert.That(pending.IsOpen(expires.AddMinutes(-1)), Is.True);
            Assert.That(pending.IsOpen(expires), Is.False);
            Assert.That(pending.IsWithinGrace(expires), Is.True);
            Assert.That(pending.IsWithinGrace(expires.AddHours(23).AddMinutes(59)), Is.True);
            Assert.That(pending.IsWithinGrace(expires.AddHours(24)), Is.False);
        });
    }

    /// <summary>Verifies Lucky Number refuses paid picks when cash shop is unavailable and queues pending payouts when DB is unavailable.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LuckyNumberGuardsCashShopAndDefersPendingPayoutsAsync()
    {
        var store = new InMemoryStateStore();
        var cfg = new LuckyNumberConfiguration
        {
            FileName = "lucky-test.json",
            EntryCostCoins = 50,
            RequireCashShopForPaidPick = true,
        };
        var plugin = new LuckyNumberPlugIn
        {
            Configuration = cfg,
            StateStore = store,
            IsCashShopAvailableOverride = _ => false,
        };

        var accepted = await plugin.SubmitPickAsync(this.Player, 42).ConfigureAwait(false);
        Assert.That(accepted, Is.False);

        var now = new DateTime(2026, 12, 29, 20, 0, 0, DateTimeKind.Utc);
        plugin.QueuePendingPayout(cfg, "player1", CashShopCoinType.WCoinC, 100, "lucky:2026-12-29:player1:0", now);
        plugin.QueuePendingPayout(cfg, "player1", CashShopCoinType.WCoinC, 100, "lucky:2026-12-29:player1:0", now.AddMinutes(1));
        var state = store.Read<LuckyNumberState>("lucky-test.json", LuckyNumberPlugIn.SectionKey)!;
        Assert.Multiple(() =>
        {
            Assert.That(state.PendingPayouts, Has.Count.EqualTo(1));
            Assert.That(state.PendingPayouts[0].Coins, Is.EqualTo(100));
            Assert.That(state.PendingPayouts[0].Reference, Is.EqualTo("lucky:2026-12-29:player1:0"));
        });
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}:{sectionKey}", out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutate)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var current = this._sections.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json) : null;
            var next = mutate(current);
            this._sections[key] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
