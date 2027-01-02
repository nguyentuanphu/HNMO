// <copyright file="Batch131TwoSeasonSharedCoinTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;

/// <summary>Tests cross-season shared-coin coordination, delta math, and split-save refusals.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch131TwoSeasonSharedCoinTests
{
    /// <summary>Clears global shared-coin state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        SharedAccountStore.Current = null;
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = (_, _, _, _) => Task.CompletedTask;
        PendingCoinSaveGuard.ClearAll();
    }

    /// <summary>Clears global shared-coin state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = null;
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = null;
        PendingCoinSaveGuard.ClearAll();
    }

    /// <summary>Two seasons concurrently spending 80 from a shared WCoinC balance of 100 commit exactly once and refuse the other.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentTwoSeasonSpendCommitsOnlyOneAndPreservesCanonicalBalanceAsync()
    {
        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(CreateSharedAccount("alice", new CoinBalances(100, 0, 0)));
        SharedAccountStore.Current = store;

        var worldA = new PlayerWorld();
        var worldB = new PlayerWorld();
        var (playerA, _) = await worldA.EnterAsync().ConfigureAwait(false);
        var (playerB, _) = await worldB.EnterAsync().ConfigureAwait(false);
        try
        {
            var accountA = playerA.Account!;
            var accountB = playerB.Account!;
            accountA.LoginName = "alice";
            accountB.LoginName = "alice";
            accountA.WCoinC = 100;
            accountB.WCoinC = 100;
            SharedCoinCoordinator.SetBaseline(accountA, new CoinBalances(100, 0, 0));
            SharedCoinCoordinator.SetBaseline(accountB, new CoinBalances(100, 0, 0));

            accountA.WCoinC = 20;
            accountB.WCoinC = 20;

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var taskA = Task.Run(async () =>
            {
                await gate.Task.ConfigureAwait(false);
                return await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, playerA, "realmA").ConfigureAwait(false);
            });
            var taskB = Task.Run(async () =>
            {
                await gate.Task.ConfigureAwait(false);
                return await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, playerB, "realmB").ConfigureAwait(false);
            });

            gate.SetResult();
            var results = await Task.WhenAll(taskA, taskB).ConfigureAwait(false);

            var committedCount = results.Count(r => r.Outcome == SharedCoinCommitOutcome.Committed && r.IsSaved);
            var refusedCount = results.Count(r => r.Outcome == SharedCoinCommitOutcome.Refused && !r.IsSaved);
            var canonical = await store.FindAsync("alice").ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(committedCount, Is.EqualTo(1), "Exactly one season must commit the 80 WCoinC spend.");
                Assert.That(refusedCount, Is.EqualTo(1), "The competing season must be refused due to insufficient shared funds.");
                Assert.That(canonical, Is.Not.Null);
                Assert.That(canonical!.Coins, Is.EqualTo(new CoinBalances(20, 0, 0)));
            });
        }
        finally
        {
            await playerB.DisposeAsync().ConfigureAwait(false);
            await playerA.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Sequential spends from two seasons apply deltas against each season's baseline so neither spend is lost.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SequentialCrossSeasonSpendUsesDeltaAndPreservesOtherSeasonSpendAsync()
    {
        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(CreateSharedAccount("bob", new CoinBalances(200, 0, 0)));
        SharedAccountStore.Current = store;

        var worldA = new PlayerWorld();
        var worldB = new PlayerWorld();
        var (playerA, _) = await worldA.EnterAsync().ConfigureAwait(false);
        var (playerB, _) = await worldB.EnterAsync().ConfigureAwait(false);
        try
        {
            var accountA = playerA.Account!;
            var accountB = playerB.Account!;
            accountA.LoginName = "bob";
            accountB.LoginName = "bob";
            accountA.WCoinC = 200;
            accountB.WCoinC = 200;
            SharedCoinCoordinator.SetBaseline(accountA, new CoinBalances(200, 0, 0));
            SharedCoinCoordinator.SetBaseline(accountB, new CoinBalances(200, 0, 0));

            // Season B spends 50 first (canonical becomes 150).
            accountB.WCoinC = 150;
            var resultB = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, playerB, "realmB").ConfigureAwait(false);
            var afterB = await store.FindAsync("bob").ConfigureAwait(false);

            // Season A still holds stale balance 200 and spends 30 (delta -30 against baseline 200).
            accountA.WCoinC = 170;
            var resultA = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, playerA, "realmA").ConfigureAwait(false);
            var afterA = await store.FindAsync("bob").ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That((resultB.Outcome, resultB.IsSaved), Is.EqualTo((SharedCoinCommitOutcome.Committed, true)));
                Assert.That(afterB!.Coins, Is.EqualTo(new CoinBalances(150, 0, 0)));
                Assert.That((resultA.Outcome, resultA.IsSaved), Is.EqualTo((SharedCoinCommitOutcome.Committed, true)));
                Assert.That(afterA!.Coins, Is.EqualTo(new CoinBalances(120, 0, 0)), "Season A must apply delta -30 to canonical 150 without losing Season B's spend.");
            });
        }
        finally
        {
            await playerB.DisposeAsync().ConfigureAwait(false);
            await playerA.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>An atomic pair save is refused when a shared store is active and either trader is unbaselined or has unsaved WCoin changes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PairSaveRefusesSplitSaveWhenSharedStoreActiveAndTraderCoinsDirtyOrUnbaselinedAsync()
    {
        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(CreateSharedAccount("buyer", new CoinBalances(100, 0, 0)));
        store.UpsertAccount(CreateSharedAccount("seller", new CoinBalances(50, 0, 0)));
        SharedAccountStore.Current = store;

        var world = new PlayerWorld();
        var buyerChar = world.Character(100, 100);
        buyerChar.Name = "Buyer";
        var sellerChar = world.Character(101, 100);
        sellerChar.Name = "Seller";
        var (buyer, _) = await world.EnterAsync(buyerChar).ConfigureAwait(false);
        var (seller, _) = await world.EnterAsync(sellerChar).ConfigureAwait(false);
        try
        {
            buyer.Account!.LoginName = "buyer";
            buyer.Account.WCoinC = 100;
            seller.Account!.LoginName = "seller";
            seller.Account.WCoinC = 50;

            var buyerPersistence = GetPersistence(buyer);
            var sellerPersistence = GetPersistence(seller);
            SetProp(buyerPersistence, "IsTemporary", false);
            SetProp(sellerPersistence, "IsTemporary", false);

            var buyerRefusals = 0;
            var sellerRefusals = 0;
            SetProp(buyerPersistence, "PairSaveRefusedForCoins", new Action(() => buyerRefusals++));
            SetProp(sellerPersistence, "PairSaveRefusedForCoins", new Action(() => sellerRefusals++));

            // Case 1: unbaselined accounts are refused before committing.
            var unbaselinedResult = await InvokeTrySavePairAsync(buyerPersistence, sellerPersistence).ConfigureAwait(false);
            var unbaselinedBuyerRefusals = buyerRefusals;
            var unbaselinedSellerRefusals = sellerRefusals;

            // Case 2: record baselines matching the loaded Account references, then mutate WCoinC via AccountCoinShopCurrencyExchange.
            var markBaseline = typeof(Player).GetMethod("MarkCoinBaselineKnown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            markBaseline.Invoke(buyer, [buyer.Account]);
            markBaseline.Invoke(seller, [seller.Account]);
            SharedCoinCoordinator.SetBaseline(buyer.Account, CoinBalances.Of(buyer.Account));
            SharedCoinCoordinator.SetBaseline(seller.Account, CoinBalances.Of(seller.Account));

            var exchangeType = typeof(Player).Assembly.GetType("HNMO.GameLogic.PlayerShopCurrencies.AccountCoinShopCurrencyExchange")!;
            var exchange = Activator.CreateInstance(exchangeType, buyer, seller, new ShopPrice(40, CoinType: CashShopCoinType.WCoinC))!;
            var paid = await ((ValueTask<bool>)exchangeType.GetMethod("PayAsync")!.Invoke(exchange, null)!).ConfigureAwait(false);
            var dirtyResult = await InvokeTrySavePairAsync(buyerPersistence, sellerPersistence).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(unbaselinedResult, Is.EqualTo(TradeSaveResult.NotSaved));
                Assert.That(unbaselinedBuyerRefusals, Is.EqualTo(1));
                Assert.That(unbaselinedSellerRefusals, Is.EqualTo(1));
                Assert.That(paid, Is.True);
                Assert.That(buyer.Account.WCoinC, Is.EqualTo(60));
                Assert.That(seller.Account.WCoinC, Is.EqualTo(90));
                Assert.That(dirtyResult, Is.EqualTo(TradeSaveResult.NotSaved));
                Assert.That(buyerRefusals, Is.EqualTo(2));
                Assert.That(sellerRefusals, Is.EqualTo(2));
            });
        }
        finally
        {
            await seller.DisposeAsync().ConfigureAwait(false);
            await buyer.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static SharedAccount CreateSharedAccount(string loginName, CoinBalances coins)
        => new(loginName, "hash", "sec", $"{loginName}@example.invalid", AccountState.Normal, null, null, coins);

    private static PlayerPersistence GetPersistence(Player player)
        => (PlayerPersistence)typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;

    private static void SetProp(PlayerPersistence persistence, string name, object? value)
        => typeof(PlayerPersistence).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.SetValue(persistence, value);

    private static ValueTask<TradeSaveResult> InvokeTrySavePairAsync(PlayerPersistence first, PlayerPersistence second)
    {
        var method = typeof(PlayerPersistence).GetMethod("TrySavePairAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (ValueTask<TradeSaveResult>)method.Invoke(first, [second])!;
    }
}
