// <copyright file="AdminHostBrandingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Components;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using Bunit.TestDoubles;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;

/// <summary>
/// Verifies Note 5 unified host branding and exact standardized HenryN credit across both
/// <see cref="MainLayout"/> and <see cref="LoginLayout"/> in English and Vietnamese.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminHostBrandingTests
{
    private string _tempDir = null!;
    private string _settingsPath = null!;

    /// <summary>Creates an isolated host settings folder per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-host-branding-" + Guid.NewGuid().ToString("N"), "app");
        Directory.CreateDirectory(Path.Combine(this._tempDir, "save"));
        this._settingsPath = Path.Combine(this._tempDir, "save", "hnmo-settings.json");

        var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D };
        var savedLogo = HostBrandLogoProcessor.SaveProcessedLogo(this._settingsPath, "host-logo.png", pngBytes);

        var settings = new HostSettings
        {
            ClassicEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            Brand = new HostBrandSettings
            {
                Name = "Titan MU",
                LogoFileName = savedLogo,
                LogoVersion = "v108",
            },
        };
        HostSettingsStore.Save(this._settingsPath, settings);
    }

    /// <summary>Removes temporary test directories.</summary>
    [TearDown]
    public void TearDown()
    {
        var root = Path.GetDirectoryName(this._tempDir);
        if (root is not null && Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Both <see cref="MainLayout"/> and <see cref="LoginLayout"/> display the configured host brand and full HenryN credit in EN and VI.</summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="expectedCredit">The expected credit copy.</param>
    /// <param name="expectedDisclaimer">The expected developer disclaimer fragment.</param>
    [TestCase("en", "Powered by HNMO, developed by HenryN", "HNMO Developments only develops the software; this server is run by its host.")]
    [TestCase("vi", "Vận hành bởi HNMO, phát triển bởi HenryN", "HNMO Developments chỉ phát triển phần mềm; máy chủ này do chủ máy chủ vận hành.")]
    public async Task MainLayoutAndLoginLayoutDisplayHostBrandAndFullCreditAsync(
        string cultureName,
        string expectedCredit,
        string expectedDisclaimer)
    {
        var previousUi = CultureInfo.CurrentUICulture;
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;

            Assert.That(Resources.PoweredByHnmoDevelopedBy, Is.EqualTo(expectedCredit));

            using var ctx = await this.CreateLayoutContextAsync();

            var mainLayout = ctx.Render<MainLayout>(p => p.Add(c => c.Body, (RenderFragment)(b => b.AddContent(0, "Body"))));
            mainLayout.WaitForState(() => mainLayout.FindAll("#admin-footer").Count == 1, TimeSpan.FromSeconds(10));

            Assert.That(mainLayout.Markup, Does.Contain("Titan MU"));
            Assert.That(mainLayout.Markup, Does.Contain("/api/website/brand-logo?v=v108"));
            Assert.That(mainLayout.Markup, Does.Not.Contain("HNMO ADMIN"));
            var footerText = mainLayout.Find("#admin-footer").TextContent;
            Assert.That(footerText, Does.Contain(expectedCredit));
            Assert.That(footerText, Does.Contain(expectedDisclaimer));

            var loginLayout = ctx.Render<LoginLayout>(p => p.Add(c => c.Body, (RenderFragment)(b => b.AddContent(0, "LoginBody"))));
            Assert.That(loginLayout.Markup, Does.Contain("Titan MU"));
            Assert.That(loginLayout.Markup, Does.Contain("/api/website/brand-logo?v=v108"));
            Assert.That(loginLayout.Markup, Does.Not.Contain("HNMO ADMIN"));
            Assert.That(loginLayout.Markup, Does.Contain(expectedCredit));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUi;
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// Must-Fix #3: Hostile HTML/backslash/bidi/zero-width characters are stripped before rendering
    /// <see cref="MainLayout"/>, <see cref="LoginLayout"/>, and <see cref="GameNameController"/>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HostileServerName_IsStrippedAcrossMainLayoutLoginLayoutAndPublicApiAsync()
    {
        var hostileName = "<script>alert(1)</script>\u202E\u200B\\Valkyrie\u2066\uFEFF MU";
        var settings = new HostSettings
        {
            Brand = new HostBrandSettings
            {
                Name = hostileName,
                ShortDescription = "<img src=x>\u200B\u202EMulti-realm",
            },
        };
        HostSettingsStore.Save(this._settingsPath, settings);

        using var ctx = await this.CreateLayoutContextAsync();

        var mainLayout = ctx.Render<MainLayout>(p => p.Add(c => c.Body, (RenderFragment)(b => b.AddContent(0, "Body"))));
        mainLayout.WaitForState(() => mainLayout.FindAll("#admin-footer").Count == 1, TimeSpan.FromSeconds(10));
        var brandNavText = mainLayout.Find(".hn-brand__text").TextContent;
        Assert.That(brandNavText, Does.Not.Contain("<").And.Not.Contain(">").And.Not.Contain("\\"));
        Assert.That(brandNavText.Any(HostBrandSettings.IsDisallowedHiddenUnicode), Is.False);
        Assert.That(brandNavText, Does.Contain("Valkyrie"));

        var loginLayout = ctx.Render<LoginLayout>(p => p.Add(c => c.Body, (RenderFragment)(b => b.AddContent(0, "LoginBody"))));
        var loginTitle = loginLayout.Find("h1").TextContent;
        Assert.That(loginTitle, Does.Not.Contain("<").And.Not.Contain(">").And.Not.Contain("\\"));
        Assert.That(loginTitle.Any(HostBrandSettings.IsDisallowedHiddenUnicode), Is.False);

        var controller = new GameNameController(new InMemoryPersistenceContextProvider(), new HostSettingsService(this._tempDir));
        var apiResult = await controller.GetGameNameAsync() as Microsoft.AspNetCore.Mvc.JsonResult;
        Assert.That(apiResult, Is.Not.Null);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(apiResult!.Value));
        var apiName = doc.RootElement.GetProperty("name").GetString()!;
        var apiDesc = doc.RootElement.GetProperty("shortDescription").GetString()!;
        Assert.That(apiName, Does.Not.Contain("<").And.Not.Contain(">").And.Not.Contain("\\"));
        Assert.That(apiName.Any(HostBrandSettings.IsDisallowedHiddenUnicode), Is.False);
        Assert.That(apiDesc, Does.Not.Contain("<").And.Not.Contain(">"));
        Assert.That(apiDesc.Any(HostBrandSettings.IsDisallowedHiddenUnicode), Is.False);
    }

    private async Task<BunitContext> CreateLayoutContextAsync(IHubFeatureGate? featureGate = null)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = persistence.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync();
        }

        var migratableMock = new Mock<IMigratableDatabaseContextProvider>();
        migratableMock.Setup(m => m.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        migratableMock.Setup(m => m.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        migratableMock.Setup(m => m.CreateNewConfigurationContext()).Returns(() => persistence.CreateNewConfigurationContext());
        migratableMock.Setup(m => m.CreateNewContext()).Returns(() => persistence.CreateNewContext());
        migratableMock.Setup(m => m.CreateNewContext(It.IsAny<GameConfiguration>())).Returns(() => persistence.CreateNewContext(config));

        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var services = ctx.Services;
        services.AddLogging();
        services.AddLocalization();
        services.AddDataProtection();
        services.AddToasts();
        services.AddSingleton(Mock.Of<IModalService>());
        services.AddSingleton<LoadingOverlayService>();
        services.AddSingleton<IChangeNotificationService>(new ChangeNotificationService());
        services.AddSingleton(new HttpClient());
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        services.AddSingleton(serverProvider.Object);
        services.AddSingleton<IPersistenceContextProvider>(persistence);
        services.AddSingleton(migratableMock.Object);
        services.AddSingleton<IHostSettingsService>(new HostSettingsService(this._tempDir));
        services.AddSingleton<HostBrandState>();
        if (featureGate is not null)
        {
            services.AddSingleton(featureGate);
        }
        services.AddSingleton(new AdminNavigationPreferences());
        services.AddScoped<HNMO.Web.Shared.Services.NavigationHistory>();
        services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
        services.AddSingleton<SetupService>();
        services.AddSingleton<DataUpdateService>();
        services.AddSingleton<ILookupController, PersistentObjectsLookupController>();
        services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        services.AddScoped<AdminPolicyGuard>();

        var auth = ctx.AddAuthorization();
        auth.SetAuthorized("henry");
        auth.SetRoles(AdminRoles.Administrator);
        auth.SetPolicies("HNMO.Administrator", "HNMO.Operator", "HNMO.Viewer", "HNMO.CashShop", "Admin.AuthenticatedOperator", "Admin.AuthenticatedCashShop");

        ctx.ComponentFactories.AddStub<HostUpdateBanner>();
        ctx.ComponentFactories.AddStub<ConfigurationSearch>();
        ctx.ComponentFactories.AddStub<CreationPanel>();
        ctx.ComponentFactories.AddStub<LoginDisplay>();

        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return ctx;
    }

    /// <summary>
    /// Must-fix #1: <see cref="MainLayout"/>, <see cref="NavMenu"/>, and <see cref="LoginLayout"/> hide custom host
    /// name/logo and <c>/brand</c> nav link when <c>whitelabel-classic:whitelabel-client</c> is disabled, and restore them when enabled.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WhiteLabelGate_OffNeutralizesMainLayoutNavMenuAndLoginLayout_AndOnRestoresThemAsync()
    {
        var allowed = true;
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(It.IsAny<string?>()))
            .Returns<string?>(id => allowed || !string.Equals(id, HostBrandResolver.WhiteLabelFeatureId, StringComparison.OrdinalIgnoreCase));
        gate.Setup(g => g.IsFeatureAllowed(It.IsAny<string?>(), It.IsAny<DateTime?>()))
            .Returns<string?, DateTime?>((id, _) => allowed || !string.Equals(id, HostBrandResolver.WhiteLabelFeatureId, StringComparison.OrdinalIgnoreCase));
        gate.Setup(g => g.IsRouteAllowed(It.IsAny<string?>()))
            .Returns<string?>(route => !FeatureGateCatalog.TryGetFeatureIdForRoute(route, out var f) || allowed || !string.Equals(f, HostBrandResolver.WhiteLabelFeatureId, StringComparison.OrdinalIgnoreCase));
        gate.Setup(g => g.IsRouteAllowed(It.IsAny<string?>(), It.IsAny<DateTime?>()))
            .Returns<string?, DateTime?>((route, _) => !FeatureGateCatalog.TryGetFeatureIdForRoute(route, out var f) || allowed || !string.Equals(f, HostBrandResolver.WhiteLabelFeatureId, StringComparison.OrdinalIgnoreCase));
        gate.Setup(g => g.ResolveRouteFeatureId(It.IsAny<string?>()))
            .Returns<string?>(route => !allowed && FeatureGateCatalog.TryGetFeatureIdForRoute(route, out var f) && string.Equals(f, HostBrandResolver.WhiteLabelFeatureId, StringComparison.OrdinalIgnoreCase) ? f : null);
        gate.Setup(g => g.IsPlugInAllowed(It.IsAny<Guid>())).Returns(true);
        gate.Setup(g => g.IsRealmAllowed(It.IsAny<string?>(), It.IsAny<DateTime?>())).Returns(true);
        gate.Setup(g => g.IsGroupExplicitlyDisabled(It.IsAny<string?>())).Returns(false);
        using var ctx = await this.CreateLayoutContextAsync(gate.Object);

        // First disable white-label: layouts + NavMenu must show neutral HNMO and hide /brand nav link.
        allowed = false;
        var mainOff = ctx.Render<MainLayout>(p => p.Add(c => c.Body, (RenderFragment)(b => b.AddContent(0, "Body"))));
        mainOff.WaitForState(() => mainOff.FindAll("#admin-footer").Count == 1, TimeSpan.FromSeconds(10));
        Assert.That(mainOff.Find(".hn-brand__text").TextContent, Does.Contain(HostBrandSettings.DefaultName).And.Not.Contain("Titan MU"));
        Assert.That(mainOff.Markup, Does.Not.Contain("/api/website/brand-logo"));
        Assert.That(mainOff.Markup, Does.Not.Contain("href=\"brand\""));

        var loginOff = ctx.Render<LoginLayout>(p => p.Add(c => c.Body, (RenderFragment)(b => b.AddContent(0, "LoginBody"))));
        Assert.That(loginOff.Find("h1").TextContent, Is.EqualTo(HostBrandSettings.DefaultName));
        Assert.That(loginOff.Markup, Does.Not.Contain("/api/website/brand-logo"));

        // Live event turns white-label back ON: layouts & NavMenu restore Titan MU & uploaded logo.
        allowed = true;
        gate.Raise(g => g.FeatureAvailabilityChanged += null, EventArgs.Empty);
        mainOff.WaitForState(() => mainOff.Markup.Contains("Titan MU", StringComparison.Ordinal), TimeSpan.FromSeconds(10));
        Assert.That(mainOff.Markup, Does.Contain("/api/website/brand-logo?v=v108"));

        var loginOn = ctx.Render<LoginLayout>(p => p.Add(c => c.Body, (RenderFragment)(b => b.AddContent(0, "LoginBody"))));
        Assert.That(loginOn.Find("h1").TextContent, Is.EqualTo("Titan MU"));
        Assert.That(loginOn.Markup, Does.Contain("/api/website/brand-logo?v=v108"));
    }
}
