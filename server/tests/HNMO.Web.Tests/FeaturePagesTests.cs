// <copyright file="FeaturePagesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The pages of the features which only had a switch on the Plugins list (#506 Phase 2, i047), and the new
/// Payments overview: their place in the menu, their badge and permission, and that they edit the plug-in's own
/// settings and switch.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class FeaturePagesTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private CultureInfo _previousCulture = null!;

    /// <summary>Runs every test in English unless it says otherwise.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    /// <summary>Each new page sits in the group of the mock, with the right badge and the right permission.</summary>
    /// <param name="route">The page.</param>
    /// <param name="group">Its menu group.</param>
    /// <param name="policy">The policy it needs.</param>
    /// <param name="shared">Whether it is shared by every season.</param>
    [TestCase("coins-currencies", "profile", AdminPolicies.Administrator, false)]
    [TestCase("payments", "profile", AdminPolicies.CashShop, true)]
    [TestCase("stat-reset", "rules", AdminPolicies.Administrator, false)]
    [TestCase("monster-strength", "world", AdminPolicies.Administrator, false)]
    [TestCase("server-announcements", "events", AdminPolicies.Administrator, false)]
    [TestCase("connection-limits", "system", AdminPolicies.Administrator, false)]
    public void NewPagesAreInTheirGroups(string route, string group, string policy, bool shared)
    {
        var entry = AdminNavCatalog.FindByRoute(route)!;
        Assert.That(AdminNavCatalog.FindGroupOf(route)!.Id, Is.EqualTo(group));
        Assert.That(entry.Scope, Is.EqualTo(shared ? AdminNavScope.Shared : AdminNavScope.ThisSeason), "plug-in settings are saved in this season's database");
        Assert.That(AdminNavAccess.PolicyFor(route), Is.EqualTo(policy), "the same permission as the Plugins page (Bank top-ups for payments)");
        Assert.That(entry.TitleVi, Is.Not.Empty.And.Not.EqualTo(entry.TitleEn));
        Assert.That(entry.DescriptionVi, Is.Not.Empty.And.Not.EqualTo(entry.DescriptionEn));
    }

    /// <summary>The Money, Top-ups &amp; VIP section holds payments, bank top-ups, Stripe, milestones, VIP and coins.</summary>
    [Test]
    public void MoneySectionOrder()
    {
        var profile = AdminNavCatalog.Groups.Single(g => g.Id == "profile").Entries.ToList();
        var money = profile.FindIndex(e => e.SectionEn == "Money, Top-ups & VIP");
        var next = profile.FindIndex(money + 1, e => e.SectionEn is not null);
        Assert.That(profile.GetRange(money, next - money).Select(e => e.Route), Is.EqualTo(new[] { "payments", "bank-topups", "stripe", "topup-milestones", "vip", "coins-currencies" }));
    }

    /// <summary>Every plug-in with its own page maps to a catalogued route; the Plugins list links there.</summary>
    [Test]
    public void PlugInsLinkToTheirPages()
    {
        Assert.That(PlugInPages.All.Count, Is.GreaterThanOrEqualTo(75));
        foreach (var (id, route) in PlugInPages.All)
        {
            Assert.That(AdminNavCatalog.FindByRoute(route), Is.Not.Null, route);
        }

        foreach (var type in PlugInPages.SettingsEditorPlugIns)
        {
            Assert.That(type.GetCustomConfigurationType(), Is.Not.Null, type.Name);
            Assert.That(PlugInPages.For(type.GUID), Is.Not.Null, type.Name);
        }

        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.Bots.BotFeaturePlugIn).GUID), Is.EqualTo("bots"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.MuHelper.MuHelperFeaturePlugIn).GUID), Is.EqualTo("autoplay"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.PlugIns.UltimateAutoPlay.UltimateAutoPlayPlugIn).GUID), Is.EqualTo("autoplay"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.PlugIns.ChatCommands.OfflineLevelingChatCommandPlugIn).GUID), Is.EqualTo("autoplay"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.Crywolf.CrywolfPlugIn).GUID), Is.EqualTo("s6-events"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.PlugIns.MossMerchant.MossGamblePlugIn).GUID), Is.EqualTo("s6-events"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.MiniGames.Doppelganger.DoppelgangerFeaturePlugIn).GUID), Is.EqualTo("timetable"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.MiniGames.ImperialGuardian.ImperialGuardianFeaturePlugIn).GUID), Is.EqualTo("timetable"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.Raklion.RaklionPlugIn).GUID), Is.EqualTo("timetable"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.PlugIns.KundunHealthRefillPlugIn).GUID), Is.EqualTo("world-bosses-rankings"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.PlugIns.Arena.ArenaShopPlugIn).GUID), Is.EqualTo("arena"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.PlugIns.GameplayRules.GuildLimitsPlugIn).GUID), Is.EqualTo("gameplay-rules"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.Resets.ResetFeaturePlugIn).GUID), Is.EqualTo("resets-relife"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.Discord.DiscordIntegrationFeaturePlugIn).GUID), Is.EqualTo("discord"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogPlugIn).GUID), Is.EqualTo("activity-log"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.PlugIns.Chat.ChatSpamGuardPlugIn).GUID), Is.EqualTo("banned-words"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.PlugIns.Chat.OfflineWhisperPlugIn).GUID), Is.EqualTo("chat-log"));
        Assert.That(PlugInPages.For(typeof(HNMO.GameLogic.PlugIns.ChatCommands.PostChatCommandPlugIn).GUID), Is.EqualTo("chat-commands"));
        Assert.That(PlugInPages.For(Guid.NewGuid()), Is.Null);
    }

    /// <summary>The Connection limits page edits the plug-in's own value and switch, through the checked plug-in operations.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConnectionLimitsSavesTheSettingAndTheSwitchAsync()
    {
        var (context, provider) = await CreateContextAsync(new MaximumConnectionsPerIpPlugInConfiguration { MaximumConnectionsPerIp = 3 }, active: false).ConfigureAwait(false);
        using var bunit = context;
        var page = bunit.Render<ConnectionLimits>();

        page.WaitForElement("#connection-limits-per-ip input[type=number]", LoadTimeout);
        Assert.That(page.Find("#connection-limits-per-ip-state").TextContent, Is.EqualTo("Off now"));
        Assert.That(page.Find("#connection-limits-login-timeout-missing").TextContent, Does.Contain("not in this season's game data"), "no row for the login timeout in this database");
        Assert.That(page.Find("#connection-limits-per-ip").TextContent, Does.Contain("Maximum connections per IP").IgnoreCase.Or.Contain("connections"));

        page.Find("#connection-limits-per-ip input[type=number]").Change("5");
        page.Find("#connection-limits-per-ip-active").Change(true);
        page.Find("#connection-limits-per-ip form").Submit();

        page.WaitForAssertion(() => Assert.That(page.Find("#connection-limits-per-ip-state").TextContent, Is.EqualTo("On now")), LoadTimeout);
        var (_, active, saved) = await ReadAsync(provider).ConfigureAwait(false);
        Assert.That(active, Is.True);
        Assert.That(saved!.MaximumConnectionsPerIp, Is.EqualTo(5));
    }

    /// <summary>The page and the editor's captions are in Vietnamese on the Vietnamese panel.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConnectionLimitsInVietnameseAsync()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var (context, _) = await CreateContextAsync(new MaximumConnectionsPerIpPlugInConfiguration(), active: true).ConfigureAwait(false);
        using var bunit = context;
        var page = bunit.Render<ConnectionLimits>();

        page.WaitForElement("#connection-limits-per-ip input[type=number]", LoadTimeout);
        Assert.That(page.Find("h1").TextContent, Is.EqualTo("Giới hạn kết nối"));
        Assert.That(page.Find("#connection-limits-per-ip h2").TextContent, Is.EqualTo("Kết nối mỗi địa chỉ IP"));
        Assert.That(page.Find("#connection-limits-per-ip").TextContent, Does.Contain("Số kết nối tối đa mỗi IP"));
        Assert.That(page.Find("#connection-limits-per-ip-state").TextContent, Is.EqualTo("Đang bật"));
    }

    /// <summary>The Goblin Points settings have English and Vietnamese captions.</summary>
    [Test]
    public void GoblinPointsCaptionsInBothLanguages()
    {
        Assert.That(typeof(GoblinPointsForPlayTimeConfiguration).GetPropertyCaption(nameof(GoblinPointsForPlayTimeConfiguration.Points), CultureInfo.GetCultureInfo("en")), Is.EqualTo("Goblin Points per reward"));
        Assert.That(typeof(GoblinPointsForPlayTimeConfiguration).GetPropertyCaption(nameof(GoblinPointsForPlayTimeConfiguration.Points), CultureInfo.GetCultureInfo("vi")), Is.EqualTo("Goblin Point mỗi lần thưởng"));
        Assert.That(typeof(GoblinPointsForPlayTimeConfiguration).GetPropertyCaption(nameof(GoblinPointsForPlayTimeConfiguration.Interval), CultureInfo.GetCultureInfo("vi")), Is.EqualTo("Thời gian chơi mỗi lần thưởng"));
    }

    /// <summary>The payments totals: credited in the last 30 days, waiting, rejected, and per day in the host's timezone.</summary>
    [Test]
    public void PaymentsSummaryTotals()
    {
        var now = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus7", TimeSpan.FromHours(7), "UTC+7", "UTC+7");
        var topUps = new[]
        {
            TopUp(BankTopUpPendingStatus.Credited, 100_000, 100, now.AddHours(-1)),
            TopUp(BankTopUpPendingStatus.Credited, 50_000, 50, new DateTime(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc)), // 6 Dec 01:00 at UTC+7
            TopUp(BankTopUpPendingStatus.Credited, 20_000, 20, now.AddDays(-40)),
            TopUp(BankTopUpPendingStatus.Rejected, 30_000, 30, now.AddDays(-1)),
            TopUp(BankTopUpPendingStatus.Pending, 40_000, 40, null, expires: now.AddHours(1)),
            TopUp(BankTopUpPendingStatus.Pending, 40_000, 40, null, expires: now.AddHours(-1)),
        };

        var summary = PaymentsSummary.From(topUps, zone, now);

        Assert.That(summary.CreditedVnd30Days, Is.EqualTo(150_000));
        Assert.That(summary.CreditedCoins30Days, Is.EqualTo(150));
        Assert.That(summary.CreditedCount30Days, Is.EqualTo(2));
        Assert.That(summary.CreditedVndAll, Is.EqualTo(170_000));
        Assert.That(summary.PendingCount, Is.EqualTo(1), "an expired one no longer waits");
        Assert.That(summary.RejectedCount, Is.EqualTo(1));
        Assert.That(summary.Days[0], Is.EqualTo(new PaymentsDay(new DateOnly(2026, 12, 6), PaymentsSummary.BankMethod, 2, 150_000, 150)));
        Assert.That(summary.Days, Has.Count.EqualTo(2));
    }

    /// <summary>The Payments overview shows the kept top-ups, in both languages.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="title">The page title.</param>
    /// <param name="credited">The status text of a credited top-up.</param>
    [TestCase("en", "Payments overview", "Credited")]
    [TestCase("vi", "Tổng quan thanh toán", "Đã cộng")]
    public void PaymentsOverviewLists(string culture, string title, string credited)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-payments-{Guid.NewGuid():N}.json");
        try
        {
            var store = BankTopUpPendingStore.Open(file);
            var account = new BankTopUpAccount { Bin = "970436", Number = "0001", Holder = "TEST" };
            var (topUp, _) = store.Create("player1", 100_000, 100, account, "HN", "ticket", DateTime.UtcNow);
            store.Finish(topUp!.Id, BankTopUpPendingStatus.Credited, "admin", null, DateTime.UtcNow);

            using var context = new BunitContext();
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            var page = context.Render<PaymentsOverview>(p => p.Add(c => c.Store, store));

            Assert.That(page.Find("h1").TextContent, Is.EqualTo(title));
            Assert.That(page.FindAll("#payments-latest tbody tr"), Has.Count.EqualTo(1));
            Assert.That(page.Find("#payments-latest").TextContent, Does.Contain("player1").And.Contain(credited));
            Assert.That(page.FindAll("#payments-days tbody tr"), Has.Count.EqualTo(1));
            Assert.That(page.Find("#payments-pending").TextContent, Is.EqualTo("0"));
        }
        finally
        {
            File.Delete(file);
            File.Delete(file + ".bak");
        }
    }

    /// <summary>The Payments overview explains host plans vs player packages in EN and VI without duplicating the shared Beta notice.</summary>
    /// <param name="culture">The UI language.</param>
    /// <param name="expectedHostPlanWord">Expected host plan link text.</param>
    [TestCase("en", "Server plan")]
    [TestCase("vi", "Gói máy chủ")]
    public void PaymentsOverviewExplainsHostVsPlayerPlansWithoutDuplicateBetaCopy(string culture, string expectedHostPlanWord)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-payments-scope-{Guid.NewGuid():N}.json");
        try
        {
            var store = BankTopUpPendingStore.Open(file);
            using var context = new BunitContext();
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            var page = context.Render<PaymentsOverview>(p => p.Add(c => c.Store, store));

            var scopeNote = page.Find("#payments-scope-note");
            Assert.That(scopeNote.TextContent, Does.Contain(expectedHostPlanWord));
            Assert.That(scopeNote.QuerySelector("a[href='server-plan']"), Is.Not.Null);
            Assert.That(scopeNote.QuerySelector("a[href='bank-topups']"), Is.Not.Null);
            Assert.That(page.Markup, Does.Not.Contain("Beta: host checks and is responsible"));
            var footer = page.Find("#payments-other-methods").TextContent;
            Assert.That(footer, Does.Contain($" {expectedHostPlanWord}."));
            Assert.That(footer, Does.Not.Contain($"on{expectedHostPlanWord}"));
        }
        finally
        {
            File.Delete(file);
            File.Delete(file + ".bak");
        }
    }

    private static BankTopUpPending TopUp(BankTopUpPendingStatus status, long vnd, int coins, DateTime? done, DateTime? expires = null) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Login = "p",
        AmountVnd = vnd,
        Coins = coins,
        Status = status,
        CreatedUtc = (done ?? DateTime.UtcNow).AddMinutes(-5),
        DoneUtc = done,
        ExpiresUtc = expires ?? DateTime.MaxValue,
    };

    private static async Task<(BunitContext Context, InMemoryPersistenceContextProvider Provider)> CreateContextAsync(MaximumConnectionsPerIpPlugInConfiguration settings, bool active)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = setup.CreateNew<GameConfiguration>();
        var plugin = setup.CreateNew<PlugInConfiguration>();
        plugin.TypeId = typeof(MaximumConnectionsPerIpPlugIn).GUID;
        plugin.IsActive = active;
        plugin.CustomConfiguration = JsonSerializer.Serialize(settings);
        config.PlugInConfigurations.Add(plugin);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IPlayerStateChangingPlugIn, MaximumConnectionsPerIpPlugIn>();
        var writes = new PluginWriteOperations(
            provider,
            source.Object,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        context.Services.AddSingleton(source.Object);
        context.Services.AddSingleton(writes);
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        context.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        return (context, provider);
    }

    private static Task<(bool Exists, bool IsActive, MaximumConnectionsPerIpPlugInConfiguration? Settings)> ReadAsync(IPersistenceContextProvider provider) =>
        HNMO.Web.AdminPanel.API.PlugInSettings.ReadStoredAsync<MaximumConnectionsPerIpPlugInConfiguration>(provider, typeof(MaximumConnectionsPerIpPlugIn), default);
}
