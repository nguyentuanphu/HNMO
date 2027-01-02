// <copyright file="Batch132MarketAuctionSharedCoinTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Batch 132 regression tests verifying that caller-supplied <see cref="AssetOperationRequest"/>
/// receipts (used by <see cref="MarketPlugIn"/> and <see cref="ItemAuctionService"/>) coordinate
/// shared-coin deltas through <see cref="SharedCoinCoordinator"/> and advance the baseline so a
/// subsequent <see cref="Player.TrySaveProgressAsync"/> does not double-subtract the spend.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch132MarketAuctionSharedCoinTests
{
    private const int InitialWCoin = 200;
    private const int MarketSpend = 60;
    private const int FollowUpSpend = 25;

    /// <summary>Clears shared-store static state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        SharedAccountStore.Current = null;
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = null;
        PendingCoinSaveGuard.ClearAll();
    }

    /// <summary>Clears shared-store static state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = null;
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = null;
        PendingCoinSaveGuard.ClearAll();
    }

    /// <summary>
    /// Spending via <see cref="SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(ICoordinatedSharedCoinStore, Player, string?, AssetOperationRequest?, CancellationToken)"/>
    /// uses the caller-supplied <see cref="AssetOperationRequest"/>, commits to the canonical store,
    /// and advances the baseline so a follow-up <see cref="Player.TrySaveProgressAsync"/> only deducts
    /// the new delta (no double-subtraction).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CallerReceiptCoordinatesCoinSpendAndPreventsDoubleSubtractionAsync()
    {
        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(CreateSharedAccount("marketuser", new CoinBalances(InitialWCoin, 0, 0)));
        SharedAccountStore.Current = store;

        var world = new PlayerWorld();
        var character = world.Character(100, 100);
        character.Name = "MarketUser";
        var (player, _) = await world.EnterAsync(character).ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "marketuser";
            player.Account.WCoinC = InitialWCoin;
            SharedCoinCoordinator.SetBaseline(player.Account, CoinBalances.Of(player.Account));

            // First spend with caller-supplied AssetOperationRequest (same path as MarketPlugIn & ItemAuctionService).
            player.Account.WCoinC -= MarketSpend;
            var request = new AssetOperationRequest
            {
                OperationId = Guid.NewGuid(),
                AccountId = player.Account.GetId(),
                Kind = "MarketOp",
                PayloadHash = "batch132-market",
                Source = "s1",
                Detail = "batch132-market",
            };
            var first = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, player, request.Source, request).ConfigureAwait(false);
            var afterFirst = (await store.FindAsync("marketuser").ConfigureAwait(false))!.Coins;

            // Follow-up spend through normal Player.TrySaveProgressAsync must deduct only FollowUpSpend.
            player.Account.WCoinC -= FollowUpSpend;
            var second = await player.TrySaveProgressAsync().ConfigureAwait(false);
            var afterSecond = (await store.FindAsync("marketuser").ConfigureAwait(false))!.Coins;

            Assert.Multiple(() =>
            {
                Assert.That(first.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed));
                Assert.That(first.IsSaved, Is.True);
                Assert.That(afterFirst, Is.EqualTo(new CoinBalances(InitialWCoin - MarketSpend, 0, 0)), "Canonical store must reflect MarketSpend immediately.");
                Assert.That(second, Is.True);
                Assert.That(afterSecond, Is.EqualTo(new CoinBalances(InitialWCoin - MarketSpend - FollowUpSpend, 0, 0)), "Follow-up save must not double-subtract MarketSpend.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// <see cref="MarketPlugIn"/>'s internal <c>SavePlayerOutcomeAsync</c> routes through
    /// <see cref="SharedCoinCoordinator"/> when <see cref="SharedAccountStore.Current"/> is an
    /// <see cref="ICoordinatedSharedCoinStore"/>, committing the canonical balance and advancing the baseline.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketPlugInSaveWithOutcomeRoutesThroughSharedCoinCoordinatorAsync()
    {
        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(CreateSharedAccount("mktbuyer", new CoinBalances(InitialWCoin, 0, 0)));
        SharedAccountStore.Current = store;

        var world = new PlayerWorld();
        var character = world.Character(100, 100);
        character.Name = "MktBuyer";
        var (player, _) = await world.EnterAsync(character).ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "mktbuyer";
            player.Account.WCoinC = InitialWCoin;
            SharedCoinCoordinator.SetBaseline(player.Account, CoinBalances.Of(player.Account));

            player.Account.WCoinC -= MarketSpend;
            var market = new MarketPlugIn { UseAssetOperationReceipts = true };
            var saveMethod = typeof(MarketPlugIn).GetMethod("SavePlayerOutcomeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var outcome = await ((ValueTask<MarketSaveOutcome>)saveMethod.Invoke(market, [player, "mkt-ref-1", false])!).ConfigureAwait(false);
            var afterMarket = (await store.FindAsync("mktbuyer").ConfigureAwait(false))!.Coins;

            player.Account.WCoinC -= FollowUpSpend;
            var followUp = await player.TrySaveProgressAsync().ConfigureAwait(false);
            var afterFollowUp = (await store.FindAsync("mktbuyer").ConfigureAwait(false))!.Coins;

            Assert.Multiple(() =>
            {
                Assert.That(outcome, Is.EqualTo(MarketSaveOutcome.Saved));
                Assert.That(afterMarket, Is.EqualTo(new CoinBalances(InitialWCoin - MarketSpend, 0, 0)));
                Assert.That(followUp, Is.True);
                Assert.That(afterFollowUp, Is.EqualTo(new CoinBalances(InitialWCoin - MarketSpend - FollowUpSpend, 0, 0)));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// <see cref="ItemAuctionService"/>'s internal <c>SavePlayerWithReceiptAsync</c> routes through
    /// <see cref="SharedCoinCoordinator"/> when <see cref="SharedAccountStore.Current"/> is an
    /// <see cref="ICoordinatedSharedCoinStore"/>, committing the canonical balance and advancing the baseline.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemAuctionServiceSaveRoutesThroughSharedCoinCoordinatorAsync()
    {
        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(CreateSharedAccount("aucbidder", new CoinBalances(InitialWCoin, 0, 0)));
        SharedAccountStore.Current = store;

        var world = new PlayerWorld();
        var character = world.Character(100, 100);
        character.Name = "AucBidder";
        var (player, _) = await world.EnterAsync(character).ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "aucbidder";
            player.Account.WCoinC = InitialWCoin;
            SharedCoinCoordinator.SetBaseline(player.Account, CoinBalances.Of(player.Account));

            player.Account.WCoinC -= MarketSpend;
            var service = new ItemAuctionService(new MemoryStateStore());
            var saveMethod = typeof(ItemAuctionService).GetMethod("SavePlayerWithReceiptAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var (outcome, alreadyCommitted) = await ((ValueTask<(MarketSaveOutcome Outcome, bool AlreadyCommitted)>)saveMethod.Invoke(service, [player, Guid.NewGuid(), "AuctionBid", "b132-bid"])!).ConfigureAwait(false);
            var afterAuction = (await store.FindAsync("aucbidder").ConfigureAwait(false))!.Coins;

            player.Account.WCoinC -= FollowUpSpend;
            var followUp = await player.TrySaveProgressAsync().ConfigureAwait(false);
            var afterFollowUp = (await store.FindAsync("aucbidder").ConfigureAwait(false))!.Coins;

            Assert.Multiple(() =>
            {
                Assert.That(outcome, Is.EqualTo(MarketSaveOutcome.Saved));
                Assert.That(alreadyCommitted, Is.False);
                Assert.That(afterAuction, Is.EqualTo(new CoinBalances(InitialWCoin - MarketSpend, 0, 0)));
                Assert.That(followUp, Is.True);
                Assert.That(afterFollowUp, Is.EqualTo(new CoinBalances(InitialWCoin - MarketSpend - FollowUpSpend, 0, 0)));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static SharedAccount CreateSharedAccount(string loginName, CoinBalances coins)
        => new(loginName, "hash", "sec", $"{loginName}@example.invalid", AccountState.Normal, null, null, coins);

    private sealed class MemoryStateStore : HNMO.GameLogic.PlugIns.IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}:{sectionKey}", out var value) ? value as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._sections.TryGetValue(key, out var value) ? value as T : null);
            this._sections[key] = next;
            return next;
        }
    }
}
