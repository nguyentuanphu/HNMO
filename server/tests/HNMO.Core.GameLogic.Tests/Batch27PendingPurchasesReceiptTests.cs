// <copyright file="Batch27PendingPurchasesReceiptTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;

/// <summary>Regression tests verifying <see cref="MultiVaultPlugIn"/> validates 1.0.9 <c>pendingPurchases</c> receipts before granting extra vault pages.</summary>
[TestFixture]
internal sealed class Batch27PendingPurchasesReceiptTests
{
    /// <summary>Paid pending purchase with a matching <c>hnmo-extra-vault:{login}:{operation}</c> receipt grants the extra page and marks completed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PaidPendingPurchaseGrantsExtraVaultAndCompletesAsync()
    {
        var world = new PlayerWorld();
        var store = new InMemoryTestStateStore();
        var cfg = new MultiVaultConfiguration
        {
            Enabled = true,
            DefaultVaultCount = 2,
            VipExtraVaults = 0,
            MaxVaultsPerAccount = 5,
            PurchaseExtraVaultCost = 100,
            PurchaseCoinType = CashShopCoinType.WCoinC,
        };
        var plugIn = new MultiVaultPlugIn
        {
            Configuration = cfg,
            StateStore = store,
            FeatureStatePayloadLoader = login => string.Equals(login, "paid109", StringComparison.OrdinalIgnoreCase)
                ? """{ "purchasedExtraVaults": 1, "pendingPurchases": ["op-paid-1"] }"""
                : null,
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "paid109";
            player.Account.WCoinC = 300;
            var receipt = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
            receipt.AccountId = player.Account.GetId();
            receipt.CoinType = CashShopCoinType.WCoinC;
            receipt.Amount = -100;
            receipt.Reference = "hnmo-extra-vault:paid109:op-paid-1";
            receipt.Reason = "ExtraVault";
            receipt.CreatedAt = world.Clock.UtcNow;
            receipt.AppliedAt = world.Clock.UtcNow;
            Assert.That(await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);

            await plugIn.HandleCommandAsync(player, "buy").ConfigureAwait(false);

            var saved = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["paid109"];
            Assert.Multiple(() =>
            {
                Assert.That(saved.PurchasedExtraVaults, Is.EqualTo(2));
                Assert.That(saved.PendingPurchases, Is.Empty);
                Assert.That(saved.CompletedPendingPurchases, Does.Contain("\"op-paid-1\""));
                Assert.That(plugIn.GetUnlockedCount(player), Is.EqualTo(4));
                Assert.That(player.Account.WCoinC, Is.EqualTo(300));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Unpaid pending purchase without a matching receipt is dropped without granting an extra vault page or charging coins.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnpaidPendingPurchaseIsDroppedWithoutGrantingAsync()
    {
        var world = new PlayerWorld();
        var store = new InMemoryTestStateStore();
        var cfg = new MultiVaultConfiguration
        {
            Enabled = true,
            DefaultVaultCount = 2,
            VipExtraVaults = 0,
            MaxVaultsPerAccount = 5,
            PurchaseExtraVaultCost = 100,
            PurchaseCoinType = CashShopCoinType.WCoinC,
        };
        var plugIn = new MultiVaultPlugIn
        {
            Configuration = cfg,
            StateStore = store,
            FeatureStatePayloadLoader = login => string.Equals(login, "unpaid109", StringComparison.OrdinalIgnoreCase)
                ? """{ "purchasedExtraVaults": 1, "pendingPurchases": ["op-unpaid-1"] }"""
                : null,
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "unpaid109";
            player.Account.WCoinC = 300;

            await plugIn.HandleCommandAsync(player, "buy").ConfigureAwait(false);

            var saved = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["unpaid109"];
            Assert.Multiple(() =>
            {
                Assert.That(saved.PurchasedExtraVaults, Is.EqualTo(1), "Unpaid pending purchase must NOT grant an extra vault.");
                Assert.That(saved.PendingPurchases, Is.Empty, "Unpaid pending purchase must be dropped.");
                Assert.That(saved.CompletedPendingPurchases, Does.Contain("\"op-unpaid-1\""), "Dropped entry must not re-import from read-only 1.0.9 row.");
                Assert.That(plugIn.GetUnlockedCount(player), Is.EqualTo(3));
                Assert.That(player.Account.WCoinC, Is.EqualTo(300));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>When receipt lookup fails or returns indeterminate (<c>null</c>), the pending purchase is kept safely without granting or dropping.</summary>
    /// <param name="throwError">If <c>true</c>, throws an exception from the checker; otherwise returns <c>null</c>.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task IndeterminateReceiptLookupKeepsPendingPurchaseAsync(bool throwError)
    {
        var world = new PlayerWorld();
        var store = new InMemoryTestStateStore();
        var seenRefs = new List<string>();
        var cfg = new MultiVaultConfiguration
        {
            Enabled = true,
            DefaultVaultCount = 2,
            VipExtraVaults = 0,
            MaxVaultsPerAccount = 5,
            PurchaseExtraVaultCost = 100,
            PurchaseCoinType = CashShopCoinType.WCoinC,
        };
        var plugIn = new MultiVaultPlugIn
        {
            Configuration = cfg,
            StateStore = store,
            FeatureStatePayloadLoader = login => string.Equals(login, "unknown109", StringComparison.OrdinalIgnoreCase)
                ? """{ "purchasedExtraVaults": 1, "pendingPurchases": ["op-unknown-1"] }"""
                : null,
            ReceiptExistsChecker = (_, receiptRef) =>
            {
                seenRefs.Add(receiptRef);
                return throwError
                    ? ValueTask.FromException<bool?>(new InvalidOperationException("DB unreachable"))
                    : ValueTask.FromResult<bool?>(null);
            },
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "unknown109";
            player.Account.WCoinC = 300;

            await plugIn.HandleCommandAsync(player, "buy").ConfigureAwait(false);

            var saved = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["unknown109"];
            Assert.Multiple(() =>
            {
                Assert.That(seenRefs, Is.EqualTo(new[] { "hnmo-extra-vault:unknown109:op-unknown-1" }));
                Assert.That(saved.PurchasedExtraVaults, Is.EqualTo(1), "Must NOT grant on indeterminate lookup.");
                Assert.That(saved.PendingPurchases, Has.Count.EqualTo(1), "Must KEEP pending entry on indeterminate lookup.");
                Assert.That(saved.CompletedPendingPurchases, Is.Empty);
                Assert.That(plugIn.GetUnlockedCount(player), Is.EqualTo(3));
                Assert.That(player.Account.WCoinC, Is.EqualTo(300));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class InMemoryTestStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            var key = $"{fileName}::{sectionKey}";
            return this._data.TryGetValue(key, out var json)
                ? System.Text.Json.JsonSerializer.Deserialize<T>(json)
                : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var key = $"{fileName}::{sectionKey}";
            var next = mutator(this.Read<T>(fileName, sectionKey));
            this._data[key] = System.Text.Json.JsonSerializer.Serialize(next);
            return next;
        }
    }
}
