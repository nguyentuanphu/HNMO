// <copyright file="ItemTraceK4Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Dashboard;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// K4 tests: valuable item classification, origins and moves (potions get an origin only), the trace queue's retries,
/// and the weekly admin gift summary on real audit rows, shown to Administrators only. The PostgreSQL store and scan
/// tests are in <c>HNMO.Tests.ItemTraceK4PostgresTests</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ItemTraceK4Tests
{
    private static readonly DateTime Now = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Resets the registry before each test.</summary>
    [SetUp]
    public void SetUp() => ItemTraceRegistry.ResetForTests();

    /// <summary>Resets the registry after each test.</summary>
    [TearDown]
    public void TearDown() => ItemTraceRegistry.ResetForTests();

    /// <summary>Valuable vs potion/low-item classification rules.</summary>
    [Test]
    public void IsValuableClassifiesValuableVsPotionsAndLowItems()
    {
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 9, false, false, 0, false), Is.True, "+9 item is valuable");
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 0, true, false, 0, false), Is.True, "Excellent item is valuable");
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 0, false, true, 0, false), Is.True, "Ancient item is valuable");
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 0, false, false, 1, false), Is.True, "Socket item is valuable");
        Assert.That(ItemTraceRegistry.IsValuable(14, 13, 0, false, false, 0, false), Is.True, "Jewel of Bless is valuable");
        Assert.That(ItemTraceRegistry.IsValuable(12, 0, 0, false, false, 0, false), Is.True, "Wings are valuable");
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 0, false, false, 0, true), Is.True, "Gift/admin item is valuable");

        Assert.That(ItemTraceRegistry.IsValuable(14, 0, 0, false, false, 0, false), Is.False, "Small Healing Potion is not valuable");
        Assert.That(ItemTraceRegistry.IsValuable(0, 0, 3, false, false, 0, false), Is.False, "+3 normal Kris is not valuable");
    }

    /// <summary>A potion gets its origin but no moves; a valuable item gets the whole timeline and is found by the buyer's name.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PotionsGetAnOriginOnlyValuableItemsGetATimelineAsync()
    {
        var potion = Guid.NewGuid();
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(potion, ItemOriginKinds.MonsterDrop, "Spider", "Lorencia", "Spider", null, null, DateTimeOffset.UtcNow.AddMinutes(-5), 14, 0, 0, "Apple"));
        ItemTraceRegistry.RecordMove(new ItemTraceEvent(Guid.NewGuid(), potion, ItemMoveKinds.Pickup, "acc1", "Hero", null, null, "Lorencia", DateTimeOffset.UtcNow), isValuable: false);

        var sword = Guid.NewGuid();
        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(sword, ItemOriginKinds.MonsterDrop, "Kundun", "Kalima", "Illusion of Kundun", null, null, DateTimeOffset.UtcNow.AddMinutes(-4), 0, 19, 9, "Divine Sword of Archangel"));
        ItemTraceRegistry.RecordMove(new ItemTraceEvent(Guid.NewGuid(), sword, ItemMoveKinds.Pickup, "acc1", "Hero", null, null, "Kalima", DateTimeOffset.UtcNow.AddMinutes(-3)), isValuable: true);
        ItemTraceRegistry.RecordMove(new ItemTraceEvent(Guid.NewGuid(), sword, ItemMoveKinds.Trade, "acc1", "Hero", "acc2", "Buyer", string.Empty, DateTimeOffset.UtcNow.AddMinutes(-2)), isValuable: true);
        Assert.That(await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.True);

        Assert.That(await ItemTraceRegistry.GetOriginAsync(potion).ConfigureAwait(false), Is.Not.Null);
        Assert.That(await ItemTraceRegistry.GetTimelineAsync(potion).ConfigureAwait(false), Is.Empty);
        var timeline = await ItemTraceRegistry.GetTimelineAsync(sword).ConfigureAwait(false);
        Assert.That(timeline.Select(t => t.EventKind), Is.EqualTo(new[] { ItemMoveKinds.Pickup, ItemMoveKinds.Trade }));
        Assert.That(await ItemTraceRegistry.SearchSerialsAsync("buyer").ConfigureAwait(false), Does.Contain(sword));
    }

    /// <summary>
    /// A store that keeps failing: the record is retried, then dropped and counted, and the problem is reported to the
    /// log hook. Recording itself never throws.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AFailingStoreIsRetriedThenDroppedAndCountedAsync()
    {
        var problems = new List<string>();
        ItemTraceRegistry.RetryDelays = [TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)];
        ItemTraceRegistry.OnWriteProblem = (message, _) =>
        {
            lock (problems)
            {
                problems.Add(message);
            }
        };
        var store = new Mock<IItemTraceStore>();
        store.Setup(s => s.WriteBatchAsync(It.IsAny<IReadOnlyList<ItemOriginRecord>>(), It.IsAny<IReadOnlyList<ItemTraceEvent>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database down"));
        store.Setup(s => s.GetAdminMadeSerialsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Guid>());
        ItemTraceRegistry.Configure(store.Object);

        Assert.DoesNotThrow(() => ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(Guid.NewGuid(), ItemOriginKinds.Quest, "q", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "x")));
        Assert.That(await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.True);

        store.Verify(s => s.WriteBatchAsync(It.IsAny<IReadOnlyList<ItemOriginRecord>>(), It.IsAny<IReadOnlyList<ItemTraceEvent>>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
        Assert.That(ItemTraceRegistry.FailedAttemptCount, Is.EqualTo(3));
        Assert.That(ItemTraceRegistry.DroppedCount, Is.EqualTo(1));
        Assert.That(ItemTraceRegistry.WrittenCount, Is.Zero);
        Assert.That(problems, Is.Not.Empty);
    }

    /// <summary>A store that fails once is retried and the record is written (negative control of the drop test).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AStoreThatRecoversGetsTheRecordAsync()
    {
        ItemTraceRegistry.RetryDelays = [TimeSpan.FromMilliseconds(1)];
        var calls = 0;
        var store = new Mock<IItemTraceStore>();
        store.Setup(s => s.WriteBatchAsync(It.IsAny<IReadOnlyList<ItemOriginRecord>>(), It.IsAny<IReadOnlyList<ItemTraceEvent>>(), It.IsAny<CancellationToken>()))
            .Returns(() => Interlocked.Increment(ref calls) == 1 ? Task.FromException(new InvalidOperationException("blip")) : Task.CompletedTask);
        store.Setup(s => s.GetAdminMadeSerialsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Guid>());
        ItemTraceRegistry.Configure(store.Object);

        ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(Guid.NewGuid(), ItemOriginKinds.Quest, "q", null, null, null, null, DateTimeOffset.UtcNow, 0, 0, 0, "x"));
        Assert.That(await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.True);

        Assert.That(ItemTraceRegistry.DroppedCount, Is.Zero);
        Assert.That(ItemTraceRegistry.WrittenCount, Is.EqualTo(1));
    }

    /// <summary>
    /// The weekly summary sums every gift operation of the last 7 days per admin from real audit rows, also when they
    /// are more than one audit page; rows older than 7 days, refused rows, the delegate's reservation row and other
    /// operations are not counted.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheWeeklySummaryCountsTheLastSevenDaysOfGiftsAsync()
    {
        var audit = new InMemoryAdminAuditRepository();
        for (var i = 0; i < 150; i++)
        {
            await audit.AddAsync(Entry("alice", "gift_box_send", Now.AddHours(-i), "{\"itemCount\":1,\"coinCount\":10}")).ConfigureAwait(false);
        }

        await audit.AddAsync(Entry("bob", "players_give_item", Now.AddDays(-6.9), "{\"itemCount\":4}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("bob", "players_give_item", Now.AddDays(-7.1), "{\"itemCount\":100}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("bob", "players_give_item", Now.AddDays(-1), "{\"itemCount\":50}", outcome: "Refused")).ConfigureAwait(false);
        await audit.AddAsync(Entry("bob", "gift_reservation", Now.AddDays(-1), "{\"itemCount\":4}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("bob", "players_ban", Now.AddDays(-1), "{\"itemCount\":9}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("carol", "cashshop_grant", Now.AddDays(-2), "{\"coinCount\":500}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("dave", "gift_box_send", Now.AddDays(-2), "{}")).ConfigureAwait(false);

        var rows = await WeeklyAdminGiftSummary.BuildAsync(audit, Now).ConfigureAwait(false);

        Assert.That(rows, Is.EqualTo(new[]
        {
            new WeeklyAdminGiftRow("alice", 150, 1500, 150),
            new WeeklyAdminGiftRow("carol", 0, 500, 1),
            new WeeklyAdminGiftRow("bob", 4, 0, 1),
        }));
    }

    /// <summary>The dashboard shows the weekly gift card to an Administrator only, and doesn't load it for anyone else.</summary>
    /// <param name="administrator">Whether the user has the Administrator policy.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void TheWeeklyCardIsForAdministratorsOnly(bool administrator)
    {
        var audit = new ReadCountingAudit();
        audit.AddAsync(Entry("alice", "gift_box_send", DateTime.UtcNow.AddHours(-1), "{\"itemCount\":3}")).AsTask().GetAwaiter().GetResult();
        using var context = CreateDashboardContext(audit, administrator);

        var page = context.Render<Index>();
        page.WaitForState(
            () => page.FindAll(".statistic-value").Select(v => v.TextContent.Trim()).ToList() is { Count: > 0 } values && !values.Contains("…"),
            TimeSpan.FromSeconds(10));

        Assert.That(page.FindAll("#dashboard-weekly-admin-gifts"), Has.Count.EqualTo(administrator ? 1 : 0));
        Assert.That(audit.GiftReads, Is.EqualTo(administrator ? 1 : 0));
        if (administrator)
        {
            Assert.That(page.Find("#dashboard-weekly-admin-gifts").TextContent, Does.Contain("alice"));
        }
    }

    /// <summary>The item trace search box and the weekly gift card's admin column follow the panel language.</summary>
    /// <param name="culture">The UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void ItemTraceAndWeeklyCardTextsFollowTheLanguage(string culture)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            var vi = culture == "vi";
            using (var traceContext = new BunitContext())
            {
                traceContext.JSInterop.Mode = JSRuntimeMode.Loose;
                traceContext.Services.AddSingleton<NavigationHistory>();
                var trace = traceContext.Render<ItemTrace>();
                Assert.That(
                    trace.Find("#it-search").GetAttribute("placeholder"),
                    Is.EqualTo(vi ? "vd. 00000000-... hoặc Hero" : "e.g. 00000000-... or Hero"));
            }

            var audit = new ReadCountingAudit();
            audit.AddAsync(Entry("alice", "gift_box_send", DateTime.UtcNow.AddHours(-1), "{\"itemCount\":3}")).AsTask().GetAwaiter().GetResult();
            using var context = CreateDashboardContext(audit, administrator: true);
            var page = context.Render<Index>();
            page.WaitForState(() => page.FindAll("#dashboard-weekly-admin-gifts th").Count > 0, TimeSpan.FromSeconds(10));
            Assert.That(
                page.FindAll("#dashboard-weekly-admin-gifts th").Select(th => th.TextContent.Trim()).First(),
                Is.EqualTo(vi ? "Quản trị viên" : "Admin"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    private static AdminAuditEntry Entry(string admin, string operation, DateTime started, string arguments, string outcome = "Succeeded") => new()
    {
        Id = Guid.NewGuid(),
        StartedAt = started,
        CompletedAt = started,
        PrincipalId = admin + "-id",
        PrincipalName = admin,
        Frontend = "panel",
        Operation = operation,
        ArgumentsJson = arguments,
        ResultJson = "{}",
        Outcome = outcome,
    };

    private static BunitContext CreateDashboardContext(IAdminAuditRepository audit, bool administrator)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var auth = context.AddAuthorization();
        auth.SetAuthorized("user");
        if (administrator)
        {
            auth.SetPolicies(AdminPolicies.Administrator);
        }

        context.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.Dashboard.HostOverviewPanel>();
        var serverProvider = TestServers.CreateProvider(TestServers.Create(ServerType.GameServer, ServerState.Started, 10));
        var playerContext = new Mock<IPlayerContext>();
        playerContext.Setup(c => c.GetAccountStatisticsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync(new AccountStatistics(1, 1, 1, 1));
        var guildContext = new Mock<IGuildServerContext>();
        guildContext.Setup(c => c.GetGuildStatisticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new GuildStatistics(1, 1));
        var configurations = new Mock<IDataSource<GameConfiguration>>();
        configurations.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());
        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CreateNewGuildContext()).Returns(guildContext.Object);
        contextProvider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerContext.Object);
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        context.Services.AddSingleton(audit);
        context.Services.AddSingleton(serverProvider);
        context.Services.AddSingleton(new OnlinePlayerHistory(serverProvider, NullLogger<OnlinePlayerHistory>.Instance));
        context.Services.AddSingleton(configurations.Object);
        context.Services.AddSingleton(Mock.Of<ILoginServer>());
        context.Services.AddSingleton<IAdminReadModel, TestReadModel>();
        context.Services.AddAdminReadOperations();
        context.Services.AddSingleton(contextProvider.Object);
        context.Services.AddSingleton<IPersistenceContextProvider>(contextProvider.Object);
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, new PlugInManager(null, NullLoggerFactory.Instance, null, null)));
        context.Services.AddSingleton(new CastleSiegeManagementService(serverProvider));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        return context;
    }

    /// <summary>An in-memory audit that counts the weekly-summary reads.</summary>
    private sealed class ReadCountingAudit : IAdminAuditRepository
    {
        private readonly InMemoryAdminAuditRepository _inner = new();
        private int _giftReads;

        public int GiftReads => Volatile.Read(ref this._giftReads);

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default) => this._inner.GetAsync(id, cancellationToken);

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default) => this._inner.AddAsync(entry, cancellationToken);

        public ValueTask CompleteAsync(Guid id, string outcome, string resultJson, CancellationToken cancellationToken = default) => this._inner.CompleteAsync(id, outcome, resultJson, cancellationToken);

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken = default) => this._inner.ReadAsync(offset, limit, cancellationToken);

        public ValueTask<IReadOnlyList<AdminAuditEntry>> ReadSucceededSinceAsync(DateTime sinceUtc, IReadOnlyCollection<string> operations, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref this._giftReads);
            return ((IAdminAuditRepository)this._inner).ReadSucceededSinceAsync(sinceUtc, operations, cancellationToken);
        }
    }
}
