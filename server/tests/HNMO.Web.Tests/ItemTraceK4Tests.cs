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

    /// <summary>
    /// The weekly report reads every gift row of the last 7 days per admin through the shared audit contract, also
    /// past one audit page. Delivered gifts and obligations stay apart, and so does every currency.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheWeeklySummaryKeepsDeliveredObligationsAndCurrenciesApartAsync()
    {
        var audit = new InMemoryAdminAuditRepository();
        for (var i = 0; i < 150; i++)
        {
            await audit.AddAsync(Entry("alice", "gift_box_send", Now.AddHours(-i), "{\"itemCount\":1,\"coinCount\":10,\"coinType\":\"WCoinC\",\"zen\":5}")).ConfigureAwait(false);
        }

        await audit.AddAsync(Entry("bob", "players_give_item", Now.AddDays(-6.9), "{\"itemCount\":4,\"coinCount\":0}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("bob", "players_give_item", Now.AddDays(-7.1), "{\"itemCount\":100,\"coinCount\":0}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("bob", "players_give_item", Now.AddDays(-1), "{\"itemCount\":50,\"coinCount\":0}", outcome: "Refused")).ConfigureAwait(false);
        await audit.AddAsync(Entry("bob", "gift_reservation", Now.AddDays(-1), "{\"itemCount\":4,\"coinCount\":0}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("bob", "players_ban", Now.AddDays(-1), "{\"itemCount\":9}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("bob", "gm_command", Now.AddDays(-1), "{\"command\":\"/setlevel\",\"itemCount\":0,\"coinCount\":0}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("bob", "gm_command", Now.AddDays(-1), "{\"command\":\"/item\",\"itemCount\":1,\"coinCount\":0}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("carol", "cashshop_grant", Now.AddDays(-2), "{\"itemCount\":0,\"coinCount\":500,\"coinType\":\"WCoinC\"}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("carol", "cashshop_grant", Now.AddDays(-2), "{\"itemCount\":0,\"coinCount\":70,\"coinType\":\"GoblinPoints\"}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("carol", "cashshop_set_balance", Now.AddDays(-2), "{\"itemCount\":0,\"coinCount\":9000,\"coinType\":1}", result: "{\"amount\":300}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("dave", "players_give_item", Now.AddDays(-2), "{}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("erin", "gift_code_save", Now.AddDays(-3), "{\"id\":\"c1\",\"itemCount\":40,\"coinCount\":0}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("erin", "gift_code_save", Now.AddDays(-2), "{\"id\":\"c1\",\"itemCount\":20,\"coinCount\":0}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("erin", "gift_code_claim", Now.AddDays(-1), "{\"itemCount\":2,\"coinCount\":0}")).ConfigureAwait(false);

        var report = await WeeklyAdminGiftSummary.BuildReportAsync(audit, Now).ConfigureAwait(false);

        Assert.That(report.Status, Is.EqualTo(WeeklyGiftSummaryStatus.Incomplete));
        Assert.That((report.IncompleteActions, report.RejectedActions), Is.EqualTo((1, 0)));
        Assert.That(report.ToUtc - report.FromUtc, Is.EqualTo(TimeSpan.FromDays(7)));
        var delivered = report.Delivered.ToDictionary(l => l.AdminName);
        Assert.That(delivered.Keys, Is.EquivalentTo(new[] { "bob", "carol", "dave", "erin" }));
        Assert.That((delivered["bob"].Items, delivered["bob"].Actions), Is.EqualTo((5L, 2)), "4 given and one /item; /setlevel isn't a gift");
        Assert.That(delivered["carol"].CoinsByType, Is.EquivalentTo(new Dictionary<string, long> { ["WCoinC"] = 500, ["WCoinP"] = 300, ["GoblinPoints"] = 70 }), "only the balance increase, each coin type apart");
        Assert.That((delivered["dave"].Items, delivered["dave"].UnknownAmounts), Is.EqualTo((0L, 1)), "a row without amounts is unknown, not zero");
        Assert.That(delivered["erin"].Items, Is.EqualTo(2), "a code's claims are delivered");
        var promised = report.Obligations.ToDictionary(l => l.AdminName);
        Assert.That((promised["alice"].Items, promised["alice"].Zen, promised["alice"].Actions), Is.EqualTo((150L, 750L, 150)), "Gift Box letters are promised, past one audit page");
        Assert.That(promised["alice"].CoinsByType["WCoinC"], Is.EqualTo(1500));
        Assert.That(promised["erin"].Items, Is.EqualTo(20), "only the code's latest save");
        Assert.That(delivered.ContainsKey("alice"), Is.False, "a letter sent isn't counted as delivered");
    }

    /// <summary>An audit that can't be read gives an "unavailable" report, never an empty one that reads as no gifts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnUnreadableAuditIsUnavailableNotZeroAsync()
    {
        var audit = new ReadCountingAudit { Fail = true };
        Exception? seen = null;

        var report = await WeeklyAdminGiftSummary.TryBuildReportAsync(audit, Now, ex => seen = ex).ConfigureAwait(false);

        Assert.That(report.Status, Is.EqualTo(WeeklyGiftSummaryStatus.Unavailable));
        Assert.That(seen, Is.Not.Null);
        Assert.That((await WeeklyAdminGiftSummary.TryBuildReportAsync(new InMemoryAdminAuditRepository(), Now).ConfigureAwait(false)).Status, Is.EqualTo(WeeklyGiftSummaryStatus.NoGifts));
    }

    /// <summary>The contract reads amounts as unknown when missing, refuses negative ones, and keeps 64-bit values.</summary>
    [Test]
    public void TheContractReadsAmountsStrictly()
    {
        var big = GiftAuditContract.Read(Entry("a", "players_give_item", Now, "{\"itemCount\":9000000000000,\"coinCount\":0}"));
        Assert.That((big.Items, big.Invalid), Is.EqualTo(((long?)9_000_000_000_000, false)));
        var negative = GiftAuditContract.Read(Entry("a", "cashshop_grant", Now, "{\"itemCount\":0,\"coinCount\":-5}"));
        Assert.That((negative.Coins, negative.Invalid), Is.EqualTo(((long?)null, true)));
        var missing = GiftAuditContract.Read(Entry("a", "players_give_item", Now, "{}"));
        Assert.That((missing.Items, missing.Coins, missing.Bound), Is.EqualTo(((long?)null, (long?)null, (bool?)null)));
        var broken = GiftAuditContract.Read(Entry("a", "players_give_item", Now, "not json"));
        Assert.That(broken.Invalid, Is.True);
        var delegated = GiftAuditContract.Read(Entry("a", "gm_command", Now, "{\"itemCount\":1,\"coinCount\":0,\"zenCount\":7,\"pointCount\":3}"));
        Assert.That((delegated.Zen, delegated.Points), Is.EqualTo(((long?)7, (long?)3)));
    }

    /// <summary>F1-F2: overflow preserves prior totals atomically and counts the row once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OverflowPreservesPriorTotalsAtomicallyAndCountsRowOnceAsync()
    {
        var audit = new ReadCountingAudit();
        await audit.AddAsync(Entry("alice", "players_give_item", Now.AddHours(-1), "{\"itemCount\":100}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("alice", "cashshop_grant", Now.AddHours(-1), "{\"coinCount\":500,\"coinType\":\"WCoinC\"}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("alice", "gift_code_claim", Now.AddHours(-1), $"{{\"zen\":{long.MaxValue}}}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("alice", "gift_code_claim", Now.AddHours(-2), "{\"itemCount\":10,\"coinCount\":50,\"coinType\":\"WCoinC\",\"zen\":1}")).ConfigureAwait(false);

        var report = await WeeklyAdminGiftSummary.BuildReportAsync(audit, Now).ConfigureAwait(false);

        Assert.That(report.Status, Is.EqualTo(WeeklyGiftSummaryStatus.Incomplete));
        var alice = report.Delivered.Single(l => l.AdminName == "alice");
        Assert.That((alice.Items, alice.CoinsByType["WCoinC"], alice.Zen), Is.EqualTo((100L, 500L, long.MaxValue)));
        Assert.That((alice.ObservedActions, alice.AcceptedActions, alice.IncompleteActions, alice.RejectedActions, alice.UnknownAmounts), Is.EqualTo((4, 3, 0, 1, 1)));
    }

    /// <summary>F3, F6, F7: strict coinType, strict JSON, and operation-specific applicability.</summary>
    [Test]
    public void StrictValidationAndOperationApplicabilityWorkAsExpected()
    {
        Assert.That(GiftAuditContract.Read(Entry("a", "cashshop_grant", Now, "{\"coinCount\":10,\"coinType\":\"wcoinc\"}")).CoinType, Is.EqualTo("WCoinC"));
        Assert.That(GiftAuditContract.Read(Entry("a", "cashshop_grant", Now, "{\"coinCount\":10,\"coinType\":2}")).CoinType, Is.EqualTo("GoblinPoints"));
        foreach (var bad in new[] { "\"?\"", "\"WCoinX\"", "\"0\"", "\"\"", "99", "true", "[]" })
        {
            var r = GiftAuditContract.Read(Entry("a", "cashshop_grant", Now, $"{{\"coinCount\":10,\"coinType\":{bad}}}"));
            Assert.That(r.Invalid, Is.True, $"expected invalid for coinType={bad}");
        }

        var coinOnly = GiftAuditContract.Read(Entry("a", "cashshop_grant", Now, "{\"coinCount\":50,\"coinType\":\"WCoinP\"}"));
        Assert.That((coinOnly.Invalid, coinOnly.Incomplete), Is.EqualTo((false, false)));
        var negSet = Entry("a", "cashshop_set_balance", Now, "{\"coinType\":\"WCoinC\"}", result: "{\"amount\":-5}");
        Assert.That(GiftAuditContract.Classify(negSet, GiftAuditContract.Read(negSet)), Is.EqualTo(GiftAuditKind.NotAGift));
        var badGm = Entry("a", "gm_command", Now, "{\"itemCount\":\"five\"}");
        var badGmAmounts = GiftAuditContract.Read(badGm);
        Assert.That((badGmAmounts.Invalid, GiftAuditContract.Classify(badGm, badGmAmounts)), Is.EqualTo((true, GiftAuditKind.Delivered)));

        Assert.That(GiftAuditContract.Read(Entry("a", "players_give_item", Now, "{\"itemCount\":1,\"itemCount\":2}")).Invalid, Is.True);
        Assert.That(GiftAuditContract.Read(Entry("a", "gift_box_send", Now, "{\"zen\":10,\"zenCount\":20}")).Invalid, Is.True);
        Assert.That(GiftAuditContract.Read(Entry("a", "players_give_item", Now, "{\"itemCount\":1.5}")).Invalid, Is.True);
        Assert.That(GiftAuditContract.Read(Entry("a", "players_give_item", Now, "{\"itemCount\":999999999999999999999}")).Invalid, Is.True);
        Assert.That(GiftAuditContract.Read(Entry("a", "players_give_item", Now, "{\"itemCount\":1,\"bound\":\"yes\"}")).Invalid, Is.True);
    }

    /// <summary>F4 &amp; F5: alphabetical ranking (no mixed-currency sum) and deterministic gift_code_save identity/tie-break.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AlphabeticalRankingAndDeterministicCodeIdentityWorkAsync()
    {
        var audit = new ReadCountingAudit();
        await audit.AddAsync(Entry("zoe", "cashshop_grant", Now.AddHours(-1), "{\"coinCount\":9999,\"coinType\":\"GoblinPoints\"}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("amy", "cashshop_grant", Now.AddHours(-1), "{\"coinCount\":10,\"coinType\":\"WCoinC\"}")).ConfigureAwait(false);
        var sameTime = Now.AddHours(-2);
        await audit.AddAsync(Entry("amy", "gift_code_save", sameTime, "{\"id\":\"c1\",\"itemCount\":10}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("amy", "gift_code_save", sameTime, "{\"id\":\"c1\",\"itemCount\":25}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("amy", "gift_code_save", sameTime, "{\"id\":123,\"itemCount\":3}")).ConfigureAwait(false);
        await audit.AddAsync(Entry("amy", "gift_code_save", sameTime, "{\"id\":123,\"itemCount\":4}")).ConfigureAwait(false);

        var report = await WeeklyAdminGiftSummary.BuildReportAsync(audit, Now).ConfigureAwait(false);

        Assert.That(report.Status, Is.EqualTo(WeeklyGiftSummaryStatus.Ok));
        Assert.That(report.Delivered.Select(l => l.AdminName).ToArray(), Is.EqualTo(new[] { "amy", "zoe" }));
        Assert.That(report.Obligations.Single().ObservedActions, Is.EqualTo(3), "c1 deduplicated + 2 malformed-id rows kept separate");
    }

    /// <summary>Dashboard shows incomplete warning banner alongside known subtotals when an audit row is malformed.</summary>
    [Test]
    public void DashboardShowsIncompleteBannerWhenAuditRowIsMalformed()
    {
        var audit = new ReadCountingAudit();
        audit.AddAsync(Entry("alice", "players_give_item", DateTime.UtcNow.AddHours(-1), "{\"itemCount\":3}")).AsTask().GetAwaiter().GetResult();
        audit.AddAsync(Entry("bob", "players_give_item", DateTime.UtcNow.AddHours(-1), "not json")).AsTask().GetAwaiter().GetResult();
        using var context = CreateDashboardContext(audit, administrator: true);

        var page = context.Render<Index>();
        page.WaitForState(() => page.FindAll("[data-weekly-incomplete]").Count > 0, TimeSpan.FromSeconds(10));

        Assert.That(page.Find("[data-weekly-incomplete]").TextContent, Does.Contain("1"));
        Assert.That(page.Find("#dashboard-weekly-admin-gifts").TextContent, Does.Contain("alice"));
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

    /// <summary>A collected Gift Box letter writes a <c>gift_box_collect</c> row and counts as delivered.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CollectedGiftBoxLetterCountsAsDeliveredAsync()
    {
        var audit = new InMemoryAdminAuditRepository();
        var at = Now.AddHours(-1);
        var entry = GiftBoxCollectAuditWriter.ToEntry(new GiftBoxCollect(
            Guid.NewGuid(),
            "player1",
            "Alice",
            "admin1",
            ItemCount: 2,
            CoinCount: 150,
            CoinType: "WCoinC",
            Zen: 5000,
            Title: "Event Reward",
            AtUtc: at));

        await audit.AddAsync(entry).ConfigureAwait(false);
        var report = await WeeklyAdminGiftSummary.BuildReportAsync(audit, Now).ConfigureAwait(false);

        Assert.That(report.Obligations, Is.Empty);
        Assert.That(report.Delivered, Has.Count.EqualTo(1));
        var row = report.Delivered[0];
        Assert.That(row.AdminName, Is.EqualTo("admin1"));
        Assert.That((row.Items, row.Zen, row.Actions), Is.EqualTo((2L, 5000L, 1)));
        Assert.That(row.CoinsByType, Is.EquivalentTo(new Dictionary<string, long> { ["WCoinC"] = 150 }));
    }

    /// <summary>A gift code coin claim writes its <c>coinType</c> and never falls into <see cref="GiftAuditContract.UnknownCurrency"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiftCodeClaimWritesCoinTypeAndBucketsExactCurrencyAsync()
    {
        var audit = new InMemoryAdminAuditRepository();
        var at = Now.AddHours(-1);
        var entry = GiftCodeClaimAuditWriter.ToEntry(new GiftCodeClaim(
            Reference: "claim-ref-1",
            Code: "SPRING2026",
            GrantedBy: "admin1",
            Reason: "Spring event",
            AccountLogin: "player1",
            CharacterName: "Alice",
            ItemCount: 0,
            CoinCount: 250,
            AtUtc: at,
            CoinType: "WCoinP",
            Zen: 0));

        await audit.AddAsync(entry).ConfigureAwait(false);
        var report = await WeeklyAdminGiftSummary.BuildReportAsync(audit, Now).ConfigureAwait(false);

        Assert.That(report.Delivered, Has.Count.EqualTo(1));
        var row = report.Delivered[0];
        Assert.That(row.CoinsByType, Is.EquivalentTo(new Dictionary<string, long> { ["WCoinP"] = 250 }));
        Assert.That(row.CoinsByType.ContainsKey(GiftAuditContract.UnknownCurrency), Is.False);
    }

    /// <summary>A GM command is recorded only after execution: failed commands are logged as <c>Failed</c> and do not count as delivered.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedGmCommandIsRecordedAsFailedAndExcludedFromDeliveredSummaryAsync()
    {
        var audit = new InMemoryAdminAuditRepository();
        var authority = new GmGiftAuthority(audit, users: null, isDemo: false, logger: null)
        {
            SettingsOverride = new HostSettings { HostGameAccounts = ["hostgm"] },
        };

        var refusal = await authority.CheckAsync("hostgm", "/item", "Alice", "0:1+0", "prize", itemCount: 1, coinCount: 0, hostOnly: false).ConfigureAwait(false);
        Assert.That(refusal, Is.Null);
        var pendingRows = (await audit.ReadAsync(0, 10).ConfigureAwait(false)).Items;
        Assert.That(pendingRows, Has.Count.EqualTo(1));
        Assert.That(pendingRows[0].Outcome, Is.EqualTo("Pending"), "CheckAsync must not record Succeeded before the command runs");

        var reportWhilePending = await WeeklyAdminGiftSummary.BuildReportAsync(audit, DateTime.UtcNow.AddMinutes(1)).ConfigureAwait(false);
        Assert.That(reportWhilePending.Status, Is.EqualTo(WeeklyGiftSummaryStatus.Incomplete));
        Assert.That(reportWhilePending.IncompleteActions, Is.EqualTo(1));
        Assert.That(reportWhilePending.Delivered, Has.Count.EqualTo(1));
        Assert.That((reportWhilePending.Delivered[0].Items, reportWhilePending.Delivered[0].UnknownAmounts), Is.EqualTo((0L, 1)));

        await authority.RecordOutcomeAsync("hostgm", "/item", "Alice", "0:1+0", "prize", itemCount: 1, coinCount: 0, succeeded: false, failureReason: "The bag changed before the item could be added.").ConfigureAwait(false);
        var failedRows = (await audit.ReadAsync(0, 10).ConfigureAwait(false)).Items;
        Assert.That(failedRows, Has.Count.EqualTo(1));
        Assert.That(failedRows[0].Outcome, Is.EqualTo("Failed"));

        var reportAfterFailure = await WeeklyAdminGiftSummary.BuildReportAsync(audit, DateTime.UtcNow.AddMinutes(1)).ConfigureAwait(false);
        Assert.That(reportAfterFailure.Status, Is.EqualTo(WeeklyGiftSummaryStatus.NoGifts));
        Assert.That(reportAfterFailure.Delivered, Is.Empty);

        await authority.CheckAsync("hostgm", "/item", "Alice", "0:1+0", "prize", itemCount: 1, coinCount: 0, hostOnly: false).ConfigureAwait(false);
        await authority.RecordOutcomeAsync("hostgm", "/item", "Alice", "0:1+0", "prize", itemCount: 1, coinCount: 0, succeeded: true).ConfigureAwait(false);
        var reportAfterSuccess = await WeeklyAdminGiftSummary.BuildReportAsync(audit, DateTime.UtcNow.AddMinutes(1)).ConfigureAwait(false);
        Assert.That(reportAfterSuccess.Delivered, Has.Count.EqualTo(1));
        Assert.That((reportAfterSuccess.Delivered[0].Items, reportAfterSuccess.Delivered[0].Actions), Is.EqualTo((1L, 1)));
    }

    /// <summary>A delegate's <c>/item</c> counts once even when game account matches login name, and keeps the delegate as principal.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DelegateSlashItemCountsOnceWithSameLoginNameAndKeepsDelegatePrincipalAsync()
    {
        var audit = new InMemoryAdminAuditRepository();
        var authority = new GmGiftAuthority(audit, users: null, isDemo: false, logger: null)
        {
            SettingsOverride = new HostSettings
            {
                GiftDelegates =
                [
                    new GiftDelegateRule
                    {
                        LoginName = "alice",
                        GameAccounts = ["alice", "alice_gm"],
                        DailyItemLimit = 2,
                    },
                ],
            },
        };

        Assert.That(await authority.CheckAsync("alice", "/item", "Bob", "0:1+0", "valid reason 1", itemCount: 1, coinCount: 0, hostOnly: false).ConfigureAwait(false), Is.Null);
        await authority.RecordOutcomeAsync("alice", "/item", "Bob", "0:1+0", "valid reason 1", itemCount: 1, coinCount: 0, succeeded: true).ConfigureAwait(false);

        Assert.That(await authority.CheckAsync("alice_gm", "/item", "Bob", "0:2+0", "valid reason 2", itemCount: 1, coinCount: 0, hostOnly: false).ConfigureAwait(false), Is.Null);
        await authority.RecordOutcomeAsync("alice_gm", "/item", "Bob", "0:2+0", "valid reason 2", itemCount: 1, coinCount: 0, succeeded: true).ConfigureAwait(false);

        var thirdRefusal = await authority.CheckAsync("alice", "/item", "Bob", "0:3+0", "valid reason 3", itemCount: 1, coinCount: 0, hostOnly: false).ConfigureAwait(false);
        Assert.That(thirdRefusal, Does.Contain("Daily item gift limit (2)"));

        var gmRows = (await audit.ReadAsync(0, 20).ConfigureAwait(false)).Items
            .Where(e => e.Operation == GmGiftAuthority.AuditOperation)
            .ToList();
        Assert.That(gmRows, Has.Count.EqualTo(2));
        Assert.That(gmRows.Select(r => r.PrincipalName), Is.All.EqualTo("alice"));
        Assert.That(gmRows[0].ArgumentsJson, Does.Contain("alice_gm"));

        var report = await WeeklyAdminGiftSummary.BuildReportAsync(audit, DateTime.UtcNow.AddMinutes(1)).ConfigureAwait(false);
        Assert.That(report.Delivered, Has.Count.EqualTo(1));
        Assert.That((report.Delivered[0].AdminName, report.Delivered[0].Items, report.Delivered[0].Actions), Is.EqualTo(("alice", 2L, 2)));
    }

    private static AdminAuditEntry Entry(string admin, string operation, DateTime started, string arguments, string outcome = "Succeeded", string result = "{}") => new()
    {
        Id = Guid.NewGuid(),
        StartedAt = started,
        CompletedAt = started,
        PrincipalId = admin + "-id",
        PrincipalName = admin,
        Frontend = "panel",
        Operation = operation,
        ArgumentsJson = arguments,
        ResultJson = result,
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

        public bool Fail { get; set; }

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default) => this._inner.GetAsync(id, cancellationToken);

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default) => this._inner.AddAsync(entry, cancellationToken);

        public ValueTask CompleteAsync(Guid id, string outcome, string resultJson, CancellationToken cancellationToken = default) => this._inner.CompleteAsync(id, outcome, resultJson, cancellationToken);

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken = default) => this._inner.ReadAsync(offset, limit, cancellationToken);

        public ValueTask<IReadOnlyList<AdminAuditEntry>> ReadForSummarySinceAsync(DateTime sinceUtc, IReadOnlyCollection<string> operations, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref this._giftReads);
            if (this.Fail)
            {
                throw new InvalidOperationException("audit store offline");
            }

            return ((IAdminAuditRepository)this._inner).ReadForSummarySinceAsync(sinceUtc, operations, cancellationToken);
        }

        public ValueTask<IReadOnlyList<AdminAuditEntry>> ReadSucceededSinceAsync(DateTime sinceUtc, IReadOnlyCollection<string> operations, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref this._giftReads);
            if (this.Fail)
            {
                throw new InvalidOperationException("audit store offline");
            }

            return ((IAdminAuditRepository)this._inner).ReadSucceededSinceAsync(sinceUtc, operations, cancellationToken);
        }
    }
}
