// <copyright file="V5V6AdminHostTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Security.Claims;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared;
using HNMO.Web.Shared.Components.ItemPicker;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>Regression tests for V5 admin and V6 host items in Topic PR 3.</summary>
[TestFixture]
[NonParallelizable]
public sealed class V5V6AdminHostTests
{
    private CultureInfo _previousUiCulture = null!;
    private CultureInfo? _previousItemResourceCulture;

    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._previousItemResourceCulture = ItemNames.Culture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        ItemNames.Culture = this._previousItemResourceCulture;
    }

    /// <summary>V5 #1: Error page renders clean EN/VI HNMO copy without raw strong tags or ASPNETCORE_ENVIRONMENT.</summary>
    [Test]
    public void ErrorPageRendersCleanBilingualCopy()
    {
        using var ctx = new BunitContext();

        var cutEn = ctx.Render<Error>();
        Assert.That(cutEn.Markup, Does.Not.Contain("ASPNETCORE_ENVIRONMENT"));
        Assert.That(cutEn.Markup, Does.Not.Contain("&lt;strong&gt;"));
        Assert.That(cutEn.Markup, Contains.Substring("See Server logs"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var cutVi = ctx.Render<Error>();
        Assert.That(cutVi.Markup, Contains.Substring("Xem Nhật ký máy chủ"));
    }

    /// <summary>V6 #2: LoggedIn page shows empty row when no players are online, and confirms + toasts Disconnect with optional reason/5m block.</summary>
    [Test]
    public void LoggedInPageShowsEmptyRowAndConfirmsDisconnect()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddAuthorization();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var gameServer = new Mock<IGameServer>();
        gameServer.Setup(s => s.Id).Returns(1);
        gameServer.Setup(s => s.DisconnectAccountAsync("alice", "AFK kick", 5)).ReturnsAsync(true);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(p => p.Servers).Returns([gameServer.Object]);

        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());

        var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var executor = AdminOperationTestServices.CreateExecutor();
        var accountService = new LoggedInAccountService(loginServer.Object, serverProvider.Object, memoryCache, executor);
        var offlineService = new OfflineAccountService(serverProvider.Object);
        var botService = new BotAccountService(serverProvider.Object, memoryCache);
        var toast = new Mock<IToastService>();

        var authProvider = new Mock<AuthenticationStateProvider>();
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "host"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "Test"));
        authProvider.Setup(a => a.GetAuthenticationStateAsync()).ReturnsAsync(new AuthenticationState(principal));

        ctx.Services.AddSingleton(accountService);
        ctx.Services.AddSingleton<IDataService<LoggedInAccount>>(accountService);
        ctx.Services.AddSingleton(offlineService);
        ctx.Services.AddSingleton(botService);
        ctx.Services.AddSingleton(new AdminPolicyGuard(authProvider.Object, Mock.Of<IAuthorizationService>()));
        ctx.Services.AddSingleton(toast.Object);

        var cutEmpty = ctx.Render<LoggedIn>();
        cutEmpty.WaitForAssertion(() => Assert.That(cutEmpty.Markup, Contains.Substring("No players online.")));

        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte> { ["alice"] = 1 });
        var cut = ctx.Render<LoggedIn>();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Contains.Substring("alice")));

        cut.Find("button.btn-warning").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#disconnect-confirm-card"), Is.Not.Null));

        cut.Find("#disconnect-reason").Change("AFK kick");
        cut.Find("#disconnect-block-5m").Change(true);
        cut.Find("#disconnect-confirm-btn").Click();

        cut.WaitForAssertion(() => gameServer.Verify(s => s.DisconnectAccountAsync("alice", "AFK kick", 5), Times.Once));
        toast.Verify(t => t.ShowSuccess(It.Is<string>(m => m.Contains("Disconnected and blocked alice for 5 minutes.", StringComparison.Ordinal))), Times.Once);
    }

    /// <summary>V6 #3: Non-host non-delegated Administrator sees notice + delegation link and disabled Gift Box form.</summary>
    [Test]
    public void GiftBoxDisablesFormForNonHostNonDelegateAdmin()
    {
        var previousOverride = AdminGiftAuthorityService.HostSettingsPathOverride;
        var settingsPath = Path.Combine(Path.GetTempPath(), $"hnmo-host-{Guid.NewGuid():N}.json");
        try
        {
            HostSettingsStore.Save(settingsPath, new HostSettings { HostLoginName = "realhost", HostAdminUserId = "realhost-id" });
            AdminGiftAuthorityService.HostSettingsPathOverride = settingsPath;

            var provider = new InMemoryPersistenceContextProvider();
            using (var setup = provider.CreateNewContext())
            {
                setup.CreateNew<GameConfiguration>();
                setup.SaveChangesAsync().GetAwaiter().GetResult();
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());
            var executor = AdminOperationTestServices.CreateExecutor(actor: () => new AdminActor("otheradmin-id", "otheradmin", "panel", [AdminRoles.Administrator]));
            var ops = new GiftBoxAdminOperations(provider, source.Object, Mock.Of<ILoginServer>(), executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false }, TimeProvider.System);

            using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            ctx.Services.AddSingleton(ops);
            ctx.Services.AddSingleton(source.Object);
            ctx.Services.AddSingleton(Mock.Of<ILogger<GiftBox>>());

            var cut = ctx.Render<GiftBox>();
            cut.WaitForAssertion(() => Assert.That(cut.Find("#gift-box-authority-notice"), Is.Not.Null));
            Assert.That(cut.Find("#gift-box-authority-notice").InnerHtml, Contains.Substring("href=\"team\""));
            Assert.That(cut.Find("#gift-box-review-btn").HasAttribute("disabled"), Is.True);
        }
        finally
        {
            AdminGiftAuthorityService.HostSettingsPathOverride = previousOverride;
            if (File.Exists(settingsPath))
            {
                File.Delete(settingsPath);
            }
        }
    }

    /// <summary>V6 #4 &amp; V6 #5: ItemPicker disambiguates duplicate names, VI item names are consistent, and Timetable nav description has no 'H event' typo.</summary>
    [Test]
    public void ItemPickerDisambiguatesDuplicatesAndViNamesAndTimetableNavAreFixed()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var normal = setup.CreateNew<ItemDefinition>();
        normal.Group = 8;
        normal.Number = 26;
        normal.IsActive = true;
        normal.Name = new LocalizedString("Adamantine Armor");
        var lucky = setup.CreateNew<ItemDefinition>();
        lucky.Group = 8;
        lucky.Number = 66;
        lucky.IsActive = true;
        lucky.Name = new LocalizedString("Adamantine Armor");

        var cut = ctx.Render<ItemPicker>(p => p
            .Add(x => x.ShopMode, false)
            .Add(x => x.Definitions, [normal, lucky]));

        Assert.That(cut.Markup, Contains.Substring("(Lucky)"));

        ItemNames.Culture = CultureInfo.GetCultureInfo("vi");
        Assert.That(ItemNames.FirstLuckyPantsTicket, Is.EqualTo("Vé Quần May Mắn Lần 1"));
        Assert.That(ItemNames.ScaleBoots, Is.EqualTo("Giày Vảy"));
        Assert.That(ItemNames.DestroyBoots, Is.EqualTo("Giày Hủy Diệt"));

        var timetable = AdminNavCatalog.Entries.First(i => i.Route == "timetable");
        Assert.That(timetable.DescriptionEn, Does.Not.Contain("Configure H event"));
        Assert.That(timetable.DescriptionEn, Contains.Substring("(H)"));
    }
}
