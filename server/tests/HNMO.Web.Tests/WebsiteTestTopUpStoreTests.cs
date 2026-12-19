// <copyright file="WebsiteTestTopUpStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Moq;

/// <summary>Tests test-only orders against the unified host state store.</summary>
[TestFixture]
public sealed class WebsiteTestTopUpStoreTests
{
    private static readonly TestCoinPackage Package = new("fictional", "Fictional package", "Gói hư cấu", 25_000, 10, CashShopCoinType.WCoinC);

    /// <summary>Checks isolation, retry, immutable amount, and the Sydney-day limit.</summary>
    [Test]
    public void OnlyDemoCreatesOrdersAndRetriesKeepTheirOriginalAmount()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var state = HnmoStateStore.Open(Path.Combine(directory.FullName, HnmoStateStore.StateFileName))!;
            var now = new Clock(new DateTimeOffset(2026, 11, 24, 12, 59, 0, TimeSpan.Zero));
            var demo = new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = true }, now);
            var live = new WebsiteTestTopUpStore(state);
            var owner = Guid.NewGuid();
            var first = Guid.NewGuid();
            var settings = new TestTopUpSettings(true, 1, [Package]);
            demo.SaveSettings(settings);
            Assert.That(live.PublicSettings.Packages, Is.Empty);
            Assert.That(live.TryCreate(owner, first, Package.Id), Is.Null);
            var created = demo.TryCreate(owner, first, Package.Id);
            Assert.That(created, Is.Not.Null);
            Assert.That(demo.TryCreate(owner, Guid.NewGuid(), Package.Id), Is.Null);
            Assert.That(demo.TryCreate(Guid.NewGuid(), first, Package.Id), Is.Null);

            demo.SaveSettings(settings with { Packages = [Package with { PriceVnd = 30_000 }] });
            Assert.That(demo.TryCreate(owner, first, Package.Id)?.Package.PriceVnd, Is.EqualTo(25_000));
            now.Utc = now.Utc.AddMinutes(2);
            Assert.That(demo.TryCreate(owner, Guid.NewGuid(), Package.Id)?.Package.PriceVnd, Is.EqualTo(30_000));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Rejects mismatched transfers and grants the paid package once on replay.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ConfirmationChecksTransferAndGrantsExactlyOnceAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var state = HnmoStateStore.Open(Path.Combine(directory.FullName, HnmoStateStore.StateFileName))!;
            HnmoPlayerStateRowStoreRegistry.RegisterBackend(state.FilePath, new InMemoryHnmoPlayerStateRowBackend());
            var store = new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = true });
            store.SaveSettings(new TestTopUpSettings(true, 2, [Package]));
            var database = new InMemoryPersistenceContextProvider();
            var game = new GameConfiguration();
            var config = new Mock<IDataSource<GameConfiguration>>();
            config.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(game);
            Guid accountId;
            using (var context = database.CreateNewPlayerContext(game))
            {
                var player = context.CreateNew<Account>();
                player.LoginName = "buyer";
                accountId = player.GetId();
                await context.SaveChangesAsync().ConfigureAwait(false);
            }

            var wallet = new CashShopCoinService(database, config.Object);
            var service = new WebsiteTestBankConfirmation(store, database, config.Object, wallet);
            var order = store.TryCreate(accountId, Guid.NewGuid(), Package.Id)!;
            Assert.That(await service.ConfirmAsync(order.Id, "other", Package.PriceVnd).ConfigureAwait(false), Is.False);
            Assert.That(await service.ConfirmAsync(order.Id, order.Reference, Package.PriceVnd - 1).ConfigureAwait(false), Is.False);
            Assert.That((await wallet.GetSummaryAsync("buyer").ConfigureAwait(false))?.Grants, Is.Empty);
            var replay = await Task.WhenAll(
                service.ConfirmAsync(order.Id, order.Reference, Package.PriceVnd),
                service.ConfirmAsync(order.Id, order.Reference, Package.PriceVnd)).ConfigureAwait(false);
            Assert.That(replay, Is.EqualTo(new[] { true, true }));
            var grants = (await wallet.GetSummaryAsync("buyer").ConfigureAwait(false))!.Grants;
            Assert.That(grants.Select(g => g.Amount), Is.EqualTo(new[] { Package.Coins }));
            Assert.That(ActivityLogStore.Open(state.FilePath).Query().Count, Is.EqualTo(1));
        }
        finally
        {
            directory.Delete(true);
        }
    }

        private sealed class Clock(DateTimeOffset utc) : TimeProvider
    {
        public DateTimeOffset Utc { get; set; } = utc;

        public override DateTimeOffset GetUtcNow() => this.Utc;
    }

    /// <summary>Daily order quotas reset at midnight in the host's configured timezone rather than a fixed Sydney day.</summary>
    [Test]
    public void DailyQuotaFollowsConfiguredHostTimeZone()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var state = HnmoStateStore.Open(Path.Combine(directory.FullName, HnmoStateStore.StateFileName))!;
            var now = new Clock(new DateTimeOffset(2026, 11, 24, 16, 59, 0, TimeSpan.Zero)); // 23:59 ICT (+7), already Nov 25 03:59 AEDT (+11)
            var hcm = HNMO.Interfaces.HostSettings.ResolveTimeZone("Asia/Ho_Chi_Minh");
            var store = new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = true }, now, () => hcm);
            store.SaveSettings(new TestTopUpSettings(true, 1, [Package]));

            var owner = Guid.NewGuid();
            Assert.That(store.TryCreate(owner, Guid.NewGuid(), Package.Id), Is.Not.Null);
            Assert.That(store.TryCreate(owner, Guid.NewGuid(), Package.Id), Is.Null);

            now.Utc = now.Utc.AddMinutes(2); // 17:01 UTC -> 00:01 ICT next day -> quota resets
            Assert.That(store.TryCreate(owner, Guid.NewGuid(), Package.Id), Is.Not.Null);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Verifies WebsiteTestTopUpStore caps persisted orders and Stripe flags cleanly.</summary>
    [Test]
    public void CapsStoredOrdersAndStripeFlagsAtMaximumCount()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var state = HnmoStateStore.Open(Path.Combine(directory.FullName, HnmoStateStore.StateFileName))!;
            var now = new Clock(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
            var store = new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = true }, now);
            store.SaveSettings(new TestTopUpSettings(true, 10, [Package]));

            for (var i = 0; i < 510; i++)
            {
                var order = store.TryCreate(Guid.NewGuid(), Guid.NewGuid(), Package.Id)!;
                store.MarkCredited(order.Id);
                store.FlagStripePayment($"pi_{i}", "dup");
                now.Utc = now.Utc.AddSeconds(1);
            }

            var ordersMap = state.ReadSection<Dictionary<Guid, TestTopUpOrder>>("websiteTestTopUpOrders", new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.That(ordersMap, Has.Count.LessThanOrEqualTo(500));
            Assert.That(store.StripeFlags(), Has.Count.LessThanOrEqualTo(500));
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
