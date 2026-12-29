// <copyright file="Batch25MultiVaultBuyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #25 P0 fixes: MultiVault buy preserves 1.0.9 purchasedExtraVaults and completes carried-over pendingPurchases safely.</summary>
[TestFixture]
internal sealed class Batch25MultiVaultBuyTests
{
    /// <summary>Buying an extra vault page when 1.0.9 feature state has purchasedExtraVaults=2 increments to 3 (5 unlocked) instead of resetting to 1.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BuyPreservesPurchasedExtraVaultsFrom109RowAsync()
    {
        var world = new PlayerWorld();
        var store = new InMemoryTestStateStore();
        var page0Id = Guid.NewGuid();
        var page1Id = Guid.NewGuid();
        var raw109 = $$"""
        {
          "activeVaultIndex": 1,
          "purchasedExtraVaults": 2,
          "storageIds": {
            "0": "{{page0Id}}",
            "1": "{{page1Id}}"
          },
          "futureFlag": "keep-me"
        }
        """;

        var cfg = new MultiVaultConfiguration
        {
            Enabled = true,
            DefaultVaultCount = 2,
            VipExtraVaults = 1,
            MaxVaultsPerAccount = 5,
            PurchaseExtraVaultCost = 100,
            PurchaseCoinType = CashShopCoinType.WCoinC,
        };
        var plugIn = new MultiVaultPlugIn
        {
            Configuration = cfg,
            StateStore = store,
            FeatureStatePayloadLoader = login => string.Equals(login, "buyer109", StringComparison.OrdinalIgnoreCase) ? raw109 : null,
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "buyer109";
            player.Account.WCoinC = 500;

            Assert.That(plugIn.GetUnlockedCount(player), Is.EqualTo(4), "Default 2 + 1.0.9 purchasedExtraVaults 2 = 4 unlocked.");

            await plugIn.HandleCommandAsync(player, "buy").ConfigureAwait(false);

            var saved = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["buyer109"];
            Assert.Multiple(() =>
            {
                Assert.That(saved.PurchasedExtraVaults, Is.EqualTo(3), "Must increment 2 -> 3, never reset to 1.");
                Assert.That(plugIn.GetUnlockedCount(player), Is.EqualTo(5), "Default 2 + 3 bought = 5 unlocked.");
                Assert.That(player.Account.WCoinC, Is.EqualTo(400), "Cost of 100 WCoinC deducted once.");
                Assert.That(saved.StorageIds[0], Is.EqualTo(page0Id));
                Assert.That(saved.StorageIds[1], Is.EqualTo(page1Id));
                Assert.That(saved.ActivePage, Is.EqualTo(1));
                Assert.That(saved.ExtensionData?["futureFlag"].GetString(), Is.EqualTo("keep-me"));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Carried-over 1.0.9 pendingPurchases are completed idempotently without double-charging and are not re-imported from the read-only row.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BuyCompletesCarriedOverPendingPurchasesIdempotentlyAsync()
    {
        var world = new PlayerWorld();
        var store = new InMemoryTestStateStore();
        var raw109 = """
        {
          "purchasedExtraVaults": 1,
          "pendingPurchases": ["tx-legacy-001"]
        }
        """;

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
            FeatureStatePayloadLoader = login => string.Equals(login, "pending109", StringComparison.OrdinalIgnoreCase) ? raw109 : null,
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "pending109";
            player.Account.WCoinC = 300;
            var receipt = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
            receipt.AccountId = player.Account.GetId();
            receipt.CoinType = CashShopCoinType.WCoinC;
            receipt.Amount = -100;
            receipt.Reference = "hnmo-extra-vault:pending109:tx-legacy-001";
            receipt.Reason = "ExtraVault";
            receipt.CreatedAt = world.Clock.UtcNow;
            receipt.AppliedAt = world.Clock.UtcNow;
            Assert.That(await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);

            // First buy verifies the receipt and finalizes the carried-over pending purchase without charging again.
            await plugIn.HandleCommandAsync(player, "buy").ConfigureAwait(false);

            var afterPending = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["pending109"];
            Assert.Multiple(() =>
            {
                Assert.That(afterPending.PurchasedExtraVaults, Is.EqualTo(2));
                Assert.That(afterPending.PendingPurchases, Is.Empty);
                Assert.That(afterPending.CompletedPendingPurchases, Does.Contain("\"tx-legacy-001\""));
                Assert.That(plugIn.GetUnlockedCount(player), Is.EqualTo(4));
                Assert.That(player.Account.WCoinC, Is.EqualTo(300), "Pending purchase must not charge coins a second time.");
            });

            // Second buy must NOT re-import tx-legacy-001 from the read-only 1.0.9 row; it charges normally and unlocks page 5.
            await plugIn.HandleCommandAsync(player, "buy").ConfigureAwait(false);

            var afterNormal = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["pending109"];
            Assert.Multiple(() =>
            {
                Assert.That(afterNormal.PurchasedExtraVaults, Is.EqualTo(3));
                Assert.That(afterNormal.PendingPurchases, Is.Empty);
                Assert.That(plugIn.GetUnlockedCount(player), Is.EqualTo(5));
                Assert.That(player.Account.WCoinC, Is.EqualTo(200));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Stale pendingPurchases on an already-maxed account are cleared safely without exceeding MaxVaultsPerAccount or charging coins.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BuyClearsStalePendingPurchasesAtMaxWithoutOverUnlockingAsync()
    {
        var world = new PlayerWorld();
        var store = new InMemoryTestStateStore();
        var raw109 = """
        {
          "purchasedExtraVaults": 3,
          "pendingPurchases": ["tx-stale"]
        }
        """;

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
            FeatureStatePayloadLoader = _ => raw109,
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "maxed109";
            player.Account.WCoinC = 300;

            await plugIn.HandleCommandAsync(player, "buy").ConfigureAwait(false);

            var saved = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["maxed109"];
            Assert.Multiple(() =>
            {
                Assert.That(saved.PurchasedExtraVaults, Is.EqualTo(3));
                Assert.That(saved.PendingPurchases, Is.Empty);
                Assert.That(saved.CompletedPendingPurchases, Does.Contain("\"tx-stale\""));
                Assert.That(plugIn.GetUnlockedCount(player), Is.EqualTo(5));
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
            var current = this.Read<T>(fileName, sectionKey);
            var next = mutator(current);
            this._data[key] = System.Text.Json.JsonSerializer.Serialize(next);
            return next;
        }
    }
}
