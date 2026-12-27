// <copyright file="AntiCheatPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Integration checks for <see cref="AntiCheat"/> route and audit log storage.
/// </summary>
[TestFixture]
[NonParallelizable]
public class AntiCheatPageTests
{
    /// <summary>
    /// The strike limit setting says in English and Vietnamese that it only logs (owner decision 5 Dec 2026): no "kick"
    /// label, and a note that nobody is disconnected.
    /// </summary>
    /// <param name="culture">The page language.</param>
    /// <param name="label">The expected label.</param>
    /// <param name="note">The expected note.</param>
    /// <returns>The task.</returns>
    [TestCase("en", "Strike Limit (log only)", "Only logs. Nobody is disconnected.")]
    [TestCase("vi", "Ngưỡng Vi Phạm (chỉ ghi lại)", "Chỉ ghi lại. Không ai bị ngắt kết nối.")]
    public async Task TheStrikeLimitSaysItOnlyLogsAsync(string culture, string label, string note)
    {
        var previous = CultureInfo.CurrentUICulture;
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-ac-page-{Guid.NewGuid():N}.json");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration configuration;
            using (var setup = provider.CreateNewContext())
            {
                configuration = setup.CreateNew<GameConfiguration>();
                var plugin = setup.CreateNew<PlugInConfiguration>();
                plugin.TypeId = typeof(AntiCheatPlugIn).GUID;
                plugin.IsActive = true;
                plugin.CustomConfiguration = JsonSerializer.Serialize(new AntiCheatConfiguration { FileName = file });
                configuration.PlugInConfigurations.Add(plugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            var writes = new PluginWriteOperations(provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton(Mock.Of<ILogger<AntiCheat>>());
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var cut = context.Render<AntiCheat>();
            cut.WaitForAssertion(() => Assert.That(cut.FindAll("#acStrikeLimit"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));

            Assert.That(cut.Find("label[for=acStrikeLimit]").TextContent.Trim(), Is.EqualTo(label));
            Assert.That(cut.Find("#acStrikeLimitHelp").TextContent.Trim(), Is.EqualTo(note));
            Assert.That(cut.FindAll("[role=status] a[href=host-profile]"), Is.Empty, "nothing is held back here");
            HNMO.GameLogic.HostFeatureSource.Use(now => new HNMO.Integrity.HostFeatureRules(false, null, now));
            cut.Render();
            Assert.That(cut.FindAll("[role=status] a[href=host-profile]"), Has.Count.EqualTo(1), "a host without a linked account is told what is held back");
            Assert.That(cut.FindAll("#acStrikeLimit"), Has.Count.EqualTo(1), "the settings stay on the page");
            Assert.That(cut.Find("#acMaxAgi").GetAttribute("max"), Is.EqualTo("16777216"), "a server whose players have more than 65,535 agility can set the limit above them");
            Assert.That(cut.Markup, Does.Not.Contain("Strikes Before Kick").And.Not.Contain("Ngưỡng Vi Phạm Ngắt"));
        }
        finally
        {
            HNMO.GameLogic.HostFeatureSource.Use(null);
            CultureInfo.CurrentUICulture = previous;
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    /// <summary>Verifies <see cref="AntiCheat"/> exposes route <c>/anti-cheat</c> and audit store clear/append works cleanly.</summary>
    [Test]
    public void RegistersRouteAndManagesAuditEntries()
    {
        var routeAttr = typeof(AntiCheat)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .FirstOrDefault();
        Assert.That(routeAttr?.Template, Is.EqualTo("/anti-cheat"));

        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-ac-page-{Guid.NewGuid():N}.json");
        try
        {
            var store = AntiCheatAuditStore.Open(tempFile);
            store.Append(
                new AntiCheatViolationEntry
                {
                    OccurredAtUtc = DateTime.UtcNow,
                    Account = "test1",
                    Character = "Knight1",
                    IpAddress = "198.51.100.5",
                    ViolationType = "SafeZoneAttack",
                    Details = "Blocked in Lorencia",
                    ActionTaken = "Blocked",
                },
                50);
            Assert.That(store.ListRecent(), Has.Count.EqualTo(1));
            store.Clear();
            Assert.That(store.ListRecent(), Is.Empty);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>Only administrators open the page: it has addresses and computer ids.</summary>
    [Test]
    public void OnlyAdministratorsOpenThePage()
    {
        var authorize = typeof(AntiCheat).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>();
        Assert.That(authorize.Select(a => a.Policy), Does.Contain(HNMO.Web.AdminPanel.Auth.AdminPolicies.Administrator));
    }

    /// <summary>
    /// Verifies that <see cref="AntiCheat"/> exposes bot-like play flag settings in EN/VI
    /// and renders the flagged-players review table with Dismiss and Open in /bans actions.
    /// </summary>
    /// <param name="culture">The UI culture.</param>
    /// <param name="expectedSettingsHeader">Expected settings header text.</param>
    /// <param name="expectedReviewHeader">Expected review header prefix.</param>
    /// <param name="expectedDismissText">Expected Dismiss button text.</param>
    /// <param name="expectedBanLinkText">Expected ban page link text.</param>
    /// <param name="expectedSignal">Expected name of the signal.</param>
    /// <param name="expectedWindows">Expected windows of the computer.</param>
    /// <param name="expectedReason">Expected reason.</param>
    /// <param name="expectedBadge">Expected text above the checks.</param>
    /// <param name="expectedWindowsNote">Expected note below the windows check.</param>
    /// <returns>The task.</returns>
    [TestCase("en", "Bot-Like Play Flags (Flag Only — Host Decides)", "Flagged Players Review (1)", "Dismiss", "Open in Bans", "Robotic attack rhythm", "Windows: 3 (allowed: 2)", "The reason.", "These checks only mark", "your choice on the page")]
    [TestCase("vi", "Cảnh Báo Chơi Như Bot (Chỉ Đánh Dấu — chủ server quyết định)", "Danh Sách Đánh Dấu Chơi Như Bot (1)", "Bỏ qua", "Mở trang khóa", "Nhịp đánh như máy", "Cửa sổ: 3 (cho phép: 2)", "Lý do.", "Các kiểm tra này chỉ đánh dấu", "do bạn chọn ở trang")]
    public async Task BotLikePlaySettingsAndFlaggedPlayersReview_RendersEnVi_AndSupportsDismissAndOpenInBansAsync(
        string culture,
        string expectedSettingsHeader,
        string expectedReviewHeader,
        string expectedDismissText,
        string expectedBanLinkText,
        string expectedSignal,
        string expectedWindows,
        string expectedReason,
        string expectedBadge,
        string expectedWindowsNote)
    {
        var previous = CultureInfo.CurrentUICulture;
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-ac-flags-{Guid.NewGuid():N}.json");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var store = AntiCheatAuditStore.Open(file);
            var lastFlag = DateTime.UtcNow.AddDays(-1);
            store.RecordPlayFlag(
                new AntiCheatPlayFlagEntry
                {
                    Account = "bot_acc1",
                    Character = "DarkLord99",
                    IpAddress = "203.0.113.55",
                    ClientMachineId = "pc-review-1",
                    PcWindows = 3,
                    PcMaxWindows = 2,
                    Signal = AntiCheatSignal.RoboticCadence,
                    Details = "The reason.",
                    DetailsVi = "Lý do.",
                    HitCount = 4,
                    FirstFlaggedAtUtc = lastFlag.AddHours(-1),
                    LastFlaggedAtUtc = lastFlag,
                },
                50);

            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration configuration;
            using (var setup = provider.CreateNewContext())
            {
                configuration = setup.CreateNew<GameConfiguration>();
                var plugin = setup.CreateNew<PlugInConfiguration>();
                plugin.TypeId = typeof(AntiCheatPlugIn).GUID;
                plugin.IsActive = true;
                plugin.CustomConfiguration = JsonSerializer.Serialize(new AntiCheatConfiguration { FileName = file });
                configuration.PlugInConfigurations.Add(plugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            var writes = new PluginWriteOperations(provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.Services.AddSingleton<IPersistenceContextProvider>(provider);
            context.Services.AddSingleton(source.Object);
            context.Services.AddSingleton(writes);
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.Services.AddSingleton(Mock.Of<ILogger<AntiCheat>>());
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var cut = context.Render<AntiCheat>();
            cut.WaitForAssertion(() => Assert.That(cut.FindAll("#anti-cheat-bot-flag-settings"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));

            var settingsCard = cut.Find("#anti-cheat-bot-flag-settings").TextContent;
            Assert.That(settingsCard, Does.Contain(expectedSettingsHeader));
            Assert.That(cut.FindAll("#acBotLikePlay"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#acPacketFlood"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#acUnattendedLoop"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#acMultiWindow"), Has.Count.EqualTo(1));

            // The windows check only marks, but the host can choose blocking on the other page.
            Assert.That(settingsCard, Does.Contain(expectedBadge));
            Assert.That(cut.Find("#acMultiWindowNote").TextContent, Does.Contain(expectedWindowsNote));
            Assert.That(cut.Find("#acMultiWindowNote a").GetAttribute("href"), Is.EqualTo("login-limits"));

            var reviewCard = cut.Find("#anti-cheat-play-flags").TextContent;
            Assert.That(reviewCard, Does.Contain(expectedReviewHeader));
            Assert.That(reviewCard, Does.Contain("bot_acc1"));
            Assert.That(reviewCard, Does.Contain("DarkLord99"));
            Assert.That(reviewCard, Does.Contain("203.0.113.55"));
            Assert.That(reviewCard, Does.Contain("pc-review-1"));
            Assert.That(reviewCard, Does.Contain(expectedWindows));
            Assert.That(reviewCard, Does.Contain(expectedSignal));
            Assert.That(reviewCard, Does.Contain(expectedReason));
            Assert.That(cut.Markup, Does.Not.Contain("MU Helper").And.Not.Contain("ClientMachineId").And.Not.Contain("MaxWindowsPerPc"));

            // The host's time zone and its times, not UTC under a wrong name.
            var zone = HNMO.GameLogic.PlugIns.HnmoStateStore.ResolveTimeZone(null);
            var last = HNMO.GameLogic.PlugIns.HnmoStateStore.ToTimeZone(lastFlag, zone);
            Assert.That(reviewCard, Does.Contain($"({zone.Id})"));
            Assert.That(reviewCard, Does.Contain(last.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
            Assert.That(cut.FindAll("#anti-cheat-play-flags button, #anti-cheat-play-flags a").Select(e => e.GetAttribute("title")), Is.All.Not.Null.And.All.Not.Empty);
            Assert.That(reviewCard, Does.Contain("4"));

            var openBansLink = cut.Find("a.play-flag-open-bans");
            Assert.That(openBansLink.TextContent.Trim(), Is.EqualTo(expectedBanLinkText));
            Assert.That(openBansLink.GetAttribute("href"), Is.EqualTo("bans?target=bot_acc1&kind=AccountBan"));

            var dismissButton = cut.Find("button.play-flag-dismiss");
            Assert.That(dismissButton.TextContent.Trim(), Is.EqualTo(expectedDismissText));
            dismissButton.Click();

            Assert.That(store.ListPlayFlags(), Is.Empty);
            Assert.That(cut.FindAll("button.play-flag-dismiss"), Is.Empty);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }
}
