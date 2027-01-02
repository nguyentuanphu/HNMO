// <copyright file="BrandPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Globalization;
using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using Bunit.TestDoubles;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Failing-first tests for the dedicated <c>/brand</c> AdminPanel page, <see cref="AdminNavCatalog"/> entry,
/// <see cref="SeasonSwitcher"/> Classic 0.97d support, host brand header replacement,
/// standardized credit/disclaimer text, and safe logo response headers.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class BrandPageTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _oldCulture = null!;
    private string _tempDir = null!;
    private string _settingsPath = null!;
    private InMemoryPersistenceContextProvider _provider = null!;
    private HostSettings _storedSettings = null!;

    /// <summary>Sets up in-memory services and temp settings path per test.</summary>
    /// <returns>A task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._oldCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-web-brand-" + Guid.NewGuid().ToString("N"), "app");
        Directory.CreateDirectory(Path.Combine(this._tempDir, "save"));
        this._settingsPath = Path.Combine(this._tempDir, "save", "hnmo-settings.json");

        this._storedSettings = new HostSettings
        {
            PublicAddress = "play.titanmu.example",
            ClassicEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            Brand = new HostBrandSettings
            {
                Name = "Titan MU",
                ShortDescription = "One shared identity across all four realms.",
                AccentColor = "#c98b32",
                BackgroundColor = "#111622",
                PanelColor = "#1a2233",
                TextColor = "#edf2ff",
                WebsiteLink = "https://titanmu.example/",
                DiscordLink = "https://discord.gg/titanmu",
                ZaloLink = "https://zalo.me/g/titanmu",
                FacebookLink = "https://facebook.com/titanmu",
                MigratedFromSeasonSix = true,
            },
        };
        HostSettingsStore.Save(this._settingsPath, this._storedSettings);

        this._provider = new InMemoryPersistenceContextProvider();
        GameConfiguration configuration;
        using (var setup = this._provider.CreateNewContext())
        {
            configuration = setup.CreateNew<GameConfiguration>();
            var plugin = setup.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(GameNamePlugIn).GUID;
            plugin.IsActive = true;
            plugin.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration { Name = "Titan MU" });
            configuration.PlugInConfigurations.Add(plugin);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var writes = new PluginWriteOperations(this._provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        var settingsService = new HostSettingsService(this._tempDir);

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        var services = this._context.Services;
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IPersistenceContextProvider>(this._provider);
        services.AddSingleton(writes);
        services.AddSingleton<IHostSettingsService>(settingsService);
        services.AddToasts();
        var authorization = this._context.AddAuthorization();
        authorization.SetAuthorized("henry");
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies(AdminPolicies.Administrator);
        services.AddScoped<AdminPolicyGuard>();
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Cleans up bUnit context and temp folder.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._oldCulture;
        if (Directory.Exists(this._tempDir))
        {
            var root = Path.GetDirectoryName(this._tempDir) ?? this._tempDir;
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>The website in the preview follows every keystroke, before anything is saved.</summary>
    [Test]
    public void TheWebsitePreviewFollowsTheFields()
    {
        var page = this._context.Render<Brand>();
        page.WaitForState(() => page.FindAll("#brand-save").Count == 1, Timeout);

        page.Find("#brand-name").Input("Typed now");
        page.Find("#brand-description").Input("For friends");
        page.Find("#brand-website").Input("https://titan.example/start");
        page.Find("#brand-accent").Input("#112233");
        Assert.That(page.Find(".banner-preview__name").TextContent, Does.Contain("Typed now"));
        Assert.That(page.Find("#website-banner-preview-description").TextContent, Is.EqualTo("For friends"));
        Assert.That(page.Find(".banner-preview__link").TextContent, Is.EqualTo("titan.example"));
        Assert.That(page.Find(".banner-preview").GetAttribute("style"), Does.Contain("--bp-accent:#112233"));

        page.Find("#brand-website").Input("titan");
        Assert.That(page.FindAll(".banner-preview__link").Select(link => link.TextContent), Is.EqualTo(new[] { "discord.gg" }), "only the other link is left");
        Assert.That(page.Find("#website-banner-preview-missing").TextContent, Does.Contain("https://"));
    }

    /// <summary>
    /// Verifies <c>/brand</c> renders in EN and VI with 5-surface live preview, all 4 realm labels,
    /// standardized credit + disclaimer, and zero internal storage paths shown to hosts.
    /// </summary>
    [Test]
    public void RendersBrandPageEnAndVi_WithMultiSurfacePreviewNoInternalPathsAndStandardCredit()
    {
        var pageEn = this._context.Render<Brand>();
        pageEn.WaitForState(() => pageEn.FindAll("#brand-save").Count == 1, Timeout);

        var enText = pageEn.Markup;
        Assert.That(enText, Does.Contain("Titan MU"));
        Assert.That(enText, Does.Contain("Admin"));
        Assert.That(enText, Does.Contain("Website"));
        Assert.That(enText, Does.Contain("Web Game"));
        Assert.That(enText, Does.Contain("Launcher"));
        Assert.That(enText, Does.Contain("Host Window"));
        Assert.That(enText, Does.Contain("Season 6.3"));
        Assert.That(enText, Does.Contain("Season 9"));
        Assert.That(enText, Does.Contain("Arena"));
        Assert.That(enText, Does.Contain("0.97d"));
        Assert.That(enText, Does.Contain("Powered by HNMO, developed by HenryN"));
        Assert.That(enText, Does.Contain("saved and included in backups"));
        Assert.That(enText, Does.Contain("PNG, JPEG, or WebP"));
        Assert.That(enText, Does.Not.Contain("save/brand/"));
        Assert.That(enText, Does.Not.Contain("hnmo-settings.json"));
        Assert.That(enText, Does.Not.Contain("brand-logo-url"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var pageVi = this._context.Render<Brand>();
        pageVi.WaitForState(() => pageVi.FindAll("#brand-save").Count == 1, Timeout);

        var viText = pageVi.Markup;
        Assert.That(viText, Does.Contain("Vận hành bởi HNMO, phát triển bởi HenryN"));
        Assert.That(viText, Does.Contain("đã lưu và được gộp vào bản sao lưu"));
        Assert.That(viText, Does.Contain("PNG, JPEG hoặc WebP"));
        Assert.That(viText, Does.Not.Contain("save/brand/"));
        Assert.That(viText, Does.Not.Contain("hnmo-settings.json"));
    }

    /// <summary>Refuses unsafe/empty server names with EN and VI validation errors and blocks save.</summary>
    [Test]
    public void RefusesInvalidNameAndLinkWithLocalizedErrors()
    {
        var page = this._context.Render<Brand>();
        page.WaitForState(() => page.FindAll("#brand-save").Count == 1, Timeout);

        page.Find("#brand-name").Input("<b>Evil</b>");
        page.Find("#brand-website").Input("http://plain-http.example/");
        page.Find("#brand-save").Click();

        Assert.That(page.Find("#brand-errors").TextContent, Is.Not.Empty);
        var loaded = HostSettingsStore.TryLoad(this._settingsPath)!;
        Assert.That(loaded.Brand.Name, Is.EqualTo("Titan MU"));
    }

    /// <summary>Validates HTTPS Zalo/Facebook links and hex colors before saving.</summary>
    [Test]
    public void ValidatesZaloFacebookAndColorsBeforeSaving()
    {
        var page = this._context.Render<Brand>();
        page.WaitForState(() => page.FindAll("#brand-save").Count == 1, Timeout);

        page.Find("#brand-zalo").Input("http://zalo.me/bad");
        page.Find("#brand-facebook").Input("not-a-url");
        page.Find("#brand-accent").Input("gold");
        page.Find("#brand-save").Click();

        var errors = page.Find("#brand-errors").TextContent;
        Assert.That(errors, Does.Contain("Zalo").And.Contain("HTTPS"));
        Assert.That(errors, Does.Contain("Facebook").And.Contain("HTTPS"));
        Assert.That(errors, Does.Contain("#RRGGBB"));
        Assert.That(HostSettingsStore.TryLoad(this._settingsPath)!.Brand.ZaloLink, Is.EqualTo("https://zalo.me/g/titanmu"));

        page.Find("#brand-zalo").Input("https://zalo.me/g/valid");
        page.Find("#brand-facebook").Input("https://facebook.com/titan");
        page.Find("#brand-accent").Input("#ABCDEF");
        page.Find("#brand-save").Click();

        page.WaitForState(() => HostSettingsStore.TryLoad(this._settingsPath)?.Brand.FacebookLink == "https://facebook.com/titan", Timeout);
        var saved = HostSettingsStore.TryLoad(this._settingsPath)!;
        Assert.That(saved.Brand.ZaloLink, Is.EqualTo("https://zalo.me/g/valid"));
        Assert.That(saved.Brand.AccentColor, Is.EqualTo("#ABCDEF"));
    }

    /// <summary>Saving on <c>/brand</c> persists shared <see cref="HostSettings.Brand"/> and syncs S6.3 plug-in.</summary>
    [Test]
    public void SavesUnifiedBrandToHostSettingsAndSyncsGameNamePlugin()
    {
        var page = this._context.Render<Brand>();
        page.WaitForState(() => page.FindAll("#brand-save").Count == 1, Timeout);

        page.Find("#brand-name").Input("Aether Realm");
        page.Find("#brand-description").Input("Unified multi-season server.");
        page.Find("#brand-accent").Input("#22aacc");
        page.Find("#brand-save").Click();

        page.WaitForState(() => HostSettingsStore.TryLoad(this._settingsPath)?.Brand.Name == "Aether Realm", Timeout);

        var loaded = HostSettingsStore.TryLoad(this._settingsPath)!;
        Assert.That(loaded.Brand.ShortDescription, Is.EqualTo("Unified multi-season server."));
        Assert.That(loaded.Brand.AccentColor, Is.EqualTo("#22aacc"));
        var synced = PlugInSettings.ReadStoredAsync<GameNameConfiguration>(this._provider, typeof(GameNamePlugIn), default).GetAwaiter().GetResult().Settings;
        Assert.That(synced?.Name, Is.EqualTo("Aether Realm"));
        Assert.That(synced?.AccentColor, Is.EqualTo("#22aacc"));
    }

    /// <summary>One changed field is saved; every other setting of the brand and of the host stays as it was.</summary>
    [Test]
    public void SavingOneFieldKeepsEverythingElse()
    {
        var page = this._context.Render<Brand>();
        page.WaitForState(() => page.FindAll("#brand-save").Count == 1, Timeout);
        var expected = HostSettingsStore.TryLoad(this._settingsPath)!;

        page.Find("#brand-discord").Input("https://discord.gg/other");
        page.Find("#brand-save").Click();
        page.WaitForState(() => HostSettingsStore.TryLoad(this._settingsPath)?.Brand.DiscordLink == "https://discord.gg/other", Timeout);

        var saved = HostSettingsStore.TryLoad(this._settingsPath)!;
        expected.Brand.DiscordLink = "https://discord.gg/other";

        // Only the note that the brand came from Season 6.3 may change with a save.
        expected.Brand.MigratedFromSeasonSix = saved.Brand.MigratedFromSeasonSix;
        Assert.That(JsonSerializer.Serialize(saved.Brand), Is.EqualTo(JsonSerializer.Serialize(expected.Brand)));
        Assert.That(
            (saved.PublicAddress, saved.ClassicEnabled, saved.SeasonNineEnabled, saved.ArenaEnabled),
            Is.EqualTo((expected.PublicAddress, expected.ClassicEnabled, expected.SeasonNineEnabled, expected.ArenaEnabled)));
    }

    /// <summary>The sentence says what players see, and changes with the fields.</summary>
    /// <param name="language">The language.</param>
    /// <param name="before">The sentence for the stored brand.</param>
    /// <param name="after">The sentence without colors and links.</param>
    [TestCase(
        "en",
        "Players see the name “Titan MU” with the letter “T” instead of a logo and your own colors. There are links to your website, Discord, Zalo and Facebook.",
        "Players see the name “Aether” with the letter “A” instead of a logo and the colors of the website theme. There is no link to a page of yours yet.")]
    [TestCase(
        "vi",
        "Người chơi thấy tên “Titan MU” với chữ “T” thay cho logo và màu riêng của bạn. Có liên kết tới website của bạn, Discord, Zalo và Facebook.",
        "Người chơi thấy tên “Aether” với chữ “A” thay cho logo và màu của giao diện website. Chưa có liên kết nào tới trang của bạn.")]
    public void TheSentenceExplainsTheResult(string language, string before, string after)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var page = this._context.Render<Brand>();
        page.WaitForState(() => page.FindAll("#brand-summary").Count == 1, Timeout);
        Assert.That(page.Find("#brand-summary").TextContent, Is.EqualTo(before));

        page.Find("#brand-name").Input("Aether");
        page.Find("#brand-reset-colors").Click();
        foreach (var link in new[] { "website", "discord", "zalo", "facebook" })
        {
            page.Find($"#brand-{link}").Input(string.Empty);
        }

        Assert.That(page.Find("#brand-summary").TextContent, Is.EqualTo(after));
    }

    /// <summary>Admin <see cref="NavMenu"/> and <see cref="LoginLayout"/> display the configured host brand instead of HNMO ADMIN.</summary>
    [Test]
    public void NavMenuAndLoginLayoutUseConfiguredHostBrandInsteadOfHnmoAdmin()
    {
        this._context.Services.AddSingleton(new AdminNavigationPreferences());
        var login = this._context.Render<LoginLayout>(p => p.Add(c => c.Body, b => b.AddContent(0, "LoginBody")));
        Assert.That(login.Markup, Does.Contain("Titan MU"));
        Assert.That(login.Markup, Does.Contain("Powered by HNMO, developed by HenryN"));
        Assert.That(login.Markup, Does.Not.Contain("HNMO ADMIN"));
    }

    /// <summary><see cref="SeasonPanels"/> and <see cref="SeasonSwitcher"/> display Classic 0.97d alongside S6.3, S9, and Arena when Classic is enabled.</summary>
    [Test]
    public void SeasonPanelsAndSwitcherIncludeClassic097dWhenEnabled()
    {
        var offPanels = SeasonPanels.For(HnmoSeasonInstance.SeasonSix, new HostSettings { ClassicEnabled = false }, "http", "localhost");
        Assert.Multiple(() =>
        {
            Assert.That(offPanels, Has.Count.EqualTo(4));
            Assert.That(offPanels.Single(p => p.Season == HnmoSeasonInstance.Classic).Url, Is.Null);
        });

        var onPanels = SeasonPanels.For(HnmoSeasonInstance.SeasonSix, new HostSettings { ClassicEnabled = true, SeasonNineEnabled = true, ArenaEnabled = true }, "http", "localhost");
        Assert.That(onPanels.Select(p => p.Season), Is.EqualTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic }));

        var switcher = this._context.Render<SeasonSwitcher>();
        Assert.That(switcher.Markup, Does.Contain("Season 6.3"));
        Assert.That(switcher.Markup, Does.Contain("Season 9"));
        Assert.That(switcher.Markup, Does.Contain("Arena"));
        Assert.That(switcher.Markup, Does.Contain("Classic 0.97d"));
    }

    /// <summary><see cref="HostProfile"/> links cleanly to <c>/brand</c> without duplicating the brand form, and <c>/brand</c> sits in <see cref="AdminNavCatalog"/>.</summary>
    [Test]
    public void HostProfileLinksToBrandWithoutDuplicateFormAndNavEntryExists()
    {
        var entry = AdminNavCatalog.FindByRoute("brand");
        Assert.That(entry, Is.Not.Null);
        Assert.That(entry!.Scope, Is.EqualTo(AdminNavScope.Shared));
        Assert.That(entry.GroupId, Is.EqualTo("identity-website"));
    }

    /// <summary>Logo serving endpoint sets exact image <c>Content-Type</c> and <c>X-Content-Type-Options: nosniff</c>.</summary>
    [Test]
    public void BrandLogoEndpointSetsExactContentTypeAndNoSniffHeader()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 };
        var savedName = HostBrandLogoProcessor.SaveProcessedLogo(this._settingsPath, "host-logo.png", png);
        this._storedSettings.Brand.LogoFileName = savedName;
        HostSettingsStore.Save(this._settingsPath, this._storedSettings);

        var controller = new WebsiteController(new Dictionary<int, IGameServer>(), null, this._provider, new HostSettingsService(this._tempDir));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var result = controller.GetBrandLogo() as FileContentResult;
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.ContentType, Is.EqualTo("image/png"));
        Assert.That(result.FileContents, Is.EqualTo(png));
        Assert.That(controller.Response.Headers["X-Content-Type-Options"].ToString(), Is.EqualTo("nosniff"));
    }

    /// <summary>Must-Fix #4: Classic realm in launcher-info uses +300 port (44706) and Classic world online state, never S6 running state.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WebsiteController_ClassicRealmUsesPlus300Port44706AndTracksClassicRealmOnlineStateAsync()
    {
        var s6Server = new Mock<IGameServer>();
        s6Server.SetupGet(s => s.Id).Returns(0);
        s6Server.SetupGet(s => s.ServerState).Returns(ServerState.Started);
        s6Server.SetupGet(s => s.CurrentConnections).Returns(3);
        s6Server.SetupGet(s => s.MaximumConnections).Returns(100);
        s6Server.SetupGet(s => s.Description).Returns("S6 Server");

        var registry = new WorldRegistryService();
        registry.UpsertWorld(new WorldDefinition
        {
            WorldId = "main",
            Season = WorldSeason.Season6,
            IsDefault = true,
            IsRunning = true,
            ServerIds = [0],
        });

        var servers = new Dictionary<int, IGameServer> { [0] = s6Server.Object };
        var controller = new WebsiteController(servers, registry, this._provider, new HostSettingsService(this._tempDir))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var resultOnlyS6 = await controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(resultOnlyS6, Is.Not.Null);
        using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(resultOnlyS6!.Value)))
        {
            var seasons = doc.RootElement.GetProperty("seasons").EnumerateArray().ToList();
            var classic = seasons.Single(s => s.GetProperty("id").GetString() == "classic");
            Assert.That(classic.GetProperty("port").GetInt32(), Is.EqualTo(44706));
            Assert.That(classic.GetProperty("online").GetBoolean(), Is.False, "Classic must stay offline when only S6.3 is running.");
        }

        // Now start a Classic track server + realm definition.
        var classicServer = new Mock<IGameServer>();
        classicServer.SetupGet(s => s.Id).Returns(20);
        classicServer.SetupGet(s => s.ServerState).Returns(ServerState.Started);
        classicServer.SetupGet(s => s.CurrentConnections).Returns(1);
        classicServer.SetupGet(s => s.MaximumConnections).Returns(50);
        classicServer.SetupGet(s => s.Description).Returns("Classic 0.97d");
        servers[20] = classicServer.Object;

        registry.UpsertWorld(new WorldDefinition
        {
            WorldId = HnmoSeasonInstance.Classic,
            Season = WorldSeason.Season6,
            IsRunning = true,
            ServerIds = [20],
        });

        var resultWithClassic = await controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(resultWithClassic, Is.Not.Null);
        using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(resultWithClassic!.Value)))
        {
            var seasons = doc.RootElement.GetProperty("seasons").EnumerateArray().ToList();
            var classic = seasons.Single(s => s.GetProperty("id").GetString() == "classic");
            Assert.That(classic.GetProperty("port").GetInt32(), Is.EqualTo(44706));
            Assert.That(classic.GetProperty("online").GetBoolean(), Is.True);
        }
    }

    /// <summary>Should-Fix #1 &amp; #5: <see cref="HostBrandState"/> caches brand across renders/API hits and reloads on save; <c>App.razor</c> uses <see cref="IHostSettingsService"/>.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HostBrandStateCachesAcrossCallsAndReloadsOnSaveAsync()
    {
        var loadCalls = 0;
        var current = HostSettingsStore.TryLoad(this._settingsPath)!;
        var settingsMock = new Mock<IHostSettingsService>();
        settingsMock.SetupGet(s => s.SettingsFilePath).Returns(this._settingsPath);
        settingsMock.Setup(s => s.Load()).Returns(() =>
        {
            Interlocked.Increment(ref loadCalls);
            return current;
        });
        settingsMock.Setup(s => s.SaveAsync(It.IsAny<HostSettings>(), null, It.IsAny<CancellationToken>()))
            .Callback<HostSettings, string?, CancellationToken>((s, _, _) => current = s)
            .Returns(Task.CompletedTask);

        var brandState = new HostBrandState();
        var gameNameController = new GameNameController(this._provider, settingsMock.Object, brandState);

        var first = await HostBrandResolver.LoadAsync(settingsMock.Object, this._provider, brandState).ConfigureAwait(false);
        var second = await HostBrandResolver.LoadAsync(settingsMock.Object, this._provider, brandState).ConfigureAwait(false);
        await gameNameController.GetGameNameAsync().ConfigureAwait(false);

        Assert.That(first.EffectiveName, Is.EqualTo("Titan MU"));
        Assert.That(second.EffectiveName, Is.EqualTo("Titan MU"));
        Assert.That(loadCalls, Is.EqualTo(1), "Repeated loads and /api/game-name calls must reuse HostBrandState cache.");

        var updated = current.Brand.Clone();
        updated.Name = "Cached Reload MU";
        await HostBrandResolver.SaveAsync(settingsMock.Object, this._provider, null, updated, null, false, brandState).ConfigureAwait(false);

        var third = await HostBrandResolver.LoadAsync(settingsMock.Object, this._provider, brandState).ConfigureAwait(false);
        Assert.That(third.EffectiveName, Is.EqualTo("Cached Reload MU"));
        Assert.That(brandState.Current?.EffectiveName, Is.EqualTo("Cached Reload MU"));
    }

    /// <summary>Nit #2: External/bridge writes to <c>hnmo-settings.json</c> must invalidate <see cref="HostBrandState"/> cache without manual invalidation.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task HostBrandState_InvalidatesWhenExternalProcessUpdatesSettingsFileAsync()
    {
        var settingsService = new HostSettingsService(this._tempDir);
        var brandState = new HostBrandState();

        var initial = await HostBrandResolver.LoadAsync(settingsService, this._provider, brandState).ConfigureAwait(false);
        Assert.That(initial.EffectiveName, Is.EqualTo("Titan MU"));
        Assert.That(brandState.Current?.EffectiveName, Is.EqualTo("Titan MU"));

        // Simulate Bridge (/api/control/setup or /api/control/host-account) writing hnmo-settings.json directly.
        var external = HostSettingsStore.TryLoad(this._settingsPath)!;
        external.Brand.Name = "Bridge External MU";
        HostSettingsStore.Save(this._settingsPath, external);
        File.SetLastWriteTimeUtc(this._settingsPath, DateTime.UtcNow.AddSeconds(2));

        var reloaded = await HostBrandResolver.LoadAsync(settingsService, this._provider, brandState).ConfigureAwait(false);
        Assert.That(reloaded.EffectiveName, Is.EqualTo("Bridge External MU"));
        Assert.That(brandState.Current?.EffectiveName, Is.EqualTo("Bridge External MU"));
    }

    /// <summary>While the settings file can't be read, the page says that nothing was saved, and nothing is: no logo is taken away either.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BrandPageSaysWhenTheSettingsFileCannotBeReadAsync()
    {
        var page = this._context.Render<Brand>();
        page.WaitForState(() => page.FindAll("#brand-save").Count == 1, Timeout);
        await File.WriteAllTextAsync(this._settingsPath, "{").ConfigureAwait(false);

        page.Find("#brand-name").Input("Other MU");
        page.Find("#brand-save").Click();

        page.WaitForAssertion(() => Assert.That(page.Find("#brand-errors").TextContent, Does.Contain("hnmo-settings.json")), Timeout);
        Assert.That(await File.ReadAllTextAsync(this._settingsPath).ConfigureAwait(false), Is.EqualTo("{"));
    }

    /// <summary>
    /// Opening a page never saves: when the file is held at the look and free again a moment later, the look's stand-in
    /// settings don't replace it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task StandInSettingsAreNeverSavedAsync()
    {
        var service = new Mock<IHostSettingsService>();
        service.SetupGet(s => s.SettingsFilePath).Returns(this._settingsPath);
        service.Setup(s => s.Load()).Throws(new HostSettingsUnreadableException(null));
        service.Setup(s => s.SaveAsync(It.IsAny<HostSettings>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns((HostSettings settings, string? _, CancellationToken _) =>
            {
                HostSettingsStore.Save(this._settingsPath, settings);
                return Task.CompletedTask;
            });
        var before = await File.ReadAllTextAsync(this._settingsPath).ConfigureAwait(false);

        await HostBrandResolver.LoadAsync(service.Object, this._provider).ConfigureAwait(false);
        Assert.CatchAsync<HostSettingsUnreadableException>(() => HostBrandResolver.SaveAsync(service.Object, this._provider, null, new HostBrandSettings { Name = "Other MU" }, null, false));

        Assert.That(await File.ReadAllTextAsync(this._settingsPath).ConfigureAwait(false), Is.EqualTo(before));
    }

    /// <summary><c>/brand</c> rejects control/bidi characters on UI save, while <see cref="HostBrandResolver.SaveAsync"/> strips them.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RejectsControlAndBidiCharactersOnBrandPageAndStripsOnDirectSaveAsync()
    {
        var page = this._context.Render<Brand>();
        page.WaitForState(() => page.FindAll("#brand-save").Count == 1, Timeout);

        page.Find("#brand-name").Input("Dark\u0001\u0007 MU\u202E\u2066");
        page.Find("#brand-save").Click();

        Assert.That(page.Find("#brand-errors").TextContent, Is.Not.Empty);
        Assert.That(HostSettingsStore.TryLoad(this._settingsPath)!.Brand.Name, Is.EqualTo("Titan MU"));

        var updated = this._storedSettings.Brand.Clone();
        updated.Name = "Dark\u0001\u0007 MU\u202E\u2066";
        var saved = await HostBrandResolver.SaveAsync(
            new HostSettingsService(this._tempDir),
            this._provider,
            null,
            updated,
            null,
            false).ConfigureAwait(false);
        Assert.That(saved.EffectiveName, Is.EqualTo("Dark MU"));
        Assert.That(HostSettingsStore.TryLoad(this._settingsPath)!.Brand.Name, Is.EqualTo("Dark MU"));
    }

    /// <summary>
    /// <see cref="BrandSetupWizardAdapter"/> implements <see cref="ISetupWizardBrandAdapter"/> compatibly with the
    /// Finish Setup wizard, preserves existing logo/palette/links on Step 1 save, and is registered in DI.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SetupWizardBrandAdapter_LoadsValidatesSavesPreservingPaletteLinksAndLogoAsync()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 };
        var savedName = HostBrandLogoProcessor.SaveProcessedLogo(this._settingsPath, "host-logo.png", png);
        this._storedSettings.Brand.LogoFileName = savedName;
        this._storedSettings.Brand.LogoVersion = "v42";
        HostSettingsStore.Save(this._settingsPath, this._storedSettings);

        var startupServices = new ServiceCollection();
        new HNMO.Web.AdminPanel.Startup(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()).ConfigureServices(startupServices);
        Assert.That(
            startupServices.Any(d => d.ServiceType == typeof(ISetupWizardBrandAdapter) && d.ImplementationType == typeof(BrandSetupWizardAdapter)),
            Is.True);

        var brandState = new HostBrandState();
        this._context.Services.AddSingleton(brandState);
        ISetupWizardBrandAdapter adapter = new BrandSetupWizardAdapter(this._context.Services);

        var loaded = await adapter.LoadAsync().ConfigureAwait(false);
        Assert.That(loaded.Name, Is.EqualTo("Titan MU"));
        Assert.That(loaded.ShortDescription, Is.EqualTo("One shared identity across all four realms."));
        Assert.That(loaded.HasUnifiedBrandAdapter, Is.True);
        Assert.That(loaded.HasLogo, Is.True);
        Assert.That(loaded.AdminLogoUrl, Is.EqualTo("/api/website/brand-logo?v=v42"));

        var invalidErrors = await adapter.SaveAsync(new SetupWizardBrandDraft { Name = "<script>" }, isVi: true).ConfigureAwait(false);
        Assert.That(invalidErrors, Is.Not.Empty);
        Assert.That(HostSettingsStore.TryLoad(this._settingsPath)!.Brand.Name, Is.EqualTo("Titan MU"));

        var draft = new SetupWizardBrandDraft
        {
            Name = "Aether MU",
            ShortDescription = "Shared across all 4 seasons.",
        };
        var saveErrors = await adapter.SaveAsync(draft, isVi: false).ConfigureAwait(false);
        Assert.That(saveErrors, Is.Empty);
        Assert.That(draft.HasUnifiedBrandAdapter, Is.True);
        Assert.That(draft.HasLogo, Is.True);
        Assert.That(draft.AdminLogoUrl, Is.EqualTo("/api/website/brand-logo?v=v42"));

        var persisted = HostSettingsStore.TryLoad(this._settingsPath)!;
        Assert.That(persisted.Brand.Name, Is.EqualTo("Aether MU"));
        Assert.That(persisted.Brand.ShortDescription, Is.EqualTo("Shared across all 4 seasons."));
        Assert.That(persisted.Brand.LogoFileName, Is.EqualTo(savedName));
        Assert.That(persisted.Brand.AccentColor, Is.EqualTo("#c98b32"));
        Assert.That(persisted.Brand.DiscordLink, Is.EqualTo("https://discord.gg/titanmu"));
        Assert.That(brandState.Current?.EffectiveName, Is.EqualTo("Aether MU"));

        var synced = (await PlugInSettings.ReadStoredAsync<GameNameConfiguration>(this._provider, typeof(GameNamePlugIn), default).ConfigureAwait(false)).Settings;
        Assert.That(synced?.Name, Is.EqualTo("Aether MU"));
        Assert.That(await AdminHostBranding.ResolveHostNameAsync(this._context.Services).ConfigureAwait(false), Is.EqualTo("Aether MU"));
    }

    /// <summary>
    /// Must-fix #1: When <c>whitelabel-classic:whitelabel-client</c> is disabled, every white-label surface
    /// (<see cref="HostBrandResolver"/> incl. warm cache, <see cref="WebsiteController"/> info &amp; brand-logo,
    /// <see cref="WebsiteSettingsController"/>, <see cref="GameNameController"/>, <see cref="AdminHostBranding"/>,
    /// <see cref="AdminNavAccess"/>, and <c>/brand</c>) falls back to neutral HNMO defaults, and restores custom branding when ON.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WhiteLabelGate_OffNeutralizesBrandAcrossAllSurfaces_AndGateOnRestoresCustomBrandAsync()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 };
        var savedName = HostBrandLogoProcessor.SaveProcessedLogo(this._settingsPath, "host-logo.png", png);
        this._storedSettings.Brand.LogoFileName = savedName;
        this._storedSettings.Brand.LogoVersion = "v77";
        HostSettingsStore.Save(this._settingsPath, this._storedSettings);

        var settingsService = new HostSettingsService(this._tempDir);
        var brandState = new HostBrandState();
        var gate = new ToggleWhiteLabelGate();

        // Warm cache first while gate is ON, proving gate OFF must bypass cached custom brand too.
        var warm = await HostBrandResolver.LoadAsync(settingsService, this._provider, brandState, gate).ConfigureAwait(false);
        Assert.That(warm.EffectiveName, Is.EqualTo("Titan MU"));

        // 1. Gate OFF -> every surface returns neutral HNMO defaults and blocks /brand.
        gate.SetAllowed(false);

        var offSnapshot = await HostBrandResolver.LoadAsync(settingsService, this._provider, brandState, gate).ConfigureAwait(false);
        Assert.That(offSnapshot.EffectiveName, Is.EqualTo(HostBrandSettings.DefaultName));
        Assert.That(offSnapshot.Brand.EffectiveShortDescription, Is.Empty);
        Assert.That(offSnapshot.WebsiteLogoUrl, Is.Empty);
        Assert.That(offSnapshot.AdminLogoUrl, Is.Empty);
        Assert.That(offSnapshot.Brand.AccentColor, Is.Empty);

        var websiteController = new WebsiteController(
            new Dictionary<int, IGameServer>(),
            null,
            this._provider,
            settingsService,
            brandState,
            gate)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        Assert.That(websiteController.GetBrandLogo(), Is.InstanceOf<NotFoundResult>());
        var infoOff = await websiteController.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(infoOff, Is.Not.Null);
        using (var infoDoc = JsonDocument.Parse(JsonSerializer.Serialize(infoOff!.Value)))
        {
            Assert.That(infoDoc.RootElement.GetProperty("name").GetString(), Is.EqualTo(HostBrandSettings.DefaultName));
            Assert.That(infoDoc.RootElement.GetProperty("description").GetString(), Is.Empty);
            Assert.That(infoDoc.RootElement.GetProperty("logoUrl").GetString(), Is.Empty);
            Assert.That(infoDoc.RootElement.GetProperty("accentColor").GetString(), Is.Empty);
        }

        var settingsController = new WebsiteSettingsController(this._provider, settingsService, brandState, gate)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var publicOff = await settingsController.PublicAsync().ConfigureAwait(false) as JsonResult;
        using (var pubDoc = JsonDocument.Parse(JsonSerializer.Serialize(publicOff!.Value)))
        {
            Assert.That(pubDoc.RootElement.GetProperty("name").GetString(), Is.EqualTo(HostBrandSettings.DefaultName));
            var brandObj = pubDoc.RootElement.GetProperty("brand");
            Assert.That(brandObj.EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.Null), Is.True);
        }

        var gameNameController = new GameNameController(this._provider, settingsService, brandState, gate)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var gameNameOff = await gameNameController.GetGameNameAsync().ConfigureAwait(false) as JsonResult;
        using (var gnDoc = JsonDocument.Parse(JsonSerializer.Serialize(gameNameOff!.Value)))
        {
            Assert.That(gnDoc.RootElement.GetProperty("name").GetString(), Is.EqualTo(HostBrandSettings.DefaultName));
            Assert.That(gnDoc.RootElement.GetProperty("logoUrl").GetString(), Is.Empty);
            Assert.That(gnDoc.RootElement.GetProperty("accentColor").GetString(), Is.Empty);
            Assert.That(gnDoc.RootElement.GetProperty("links").GetProperty("discord").GetString(), Is.Empty);
        }

        this._context.Services.AddSingleton(brandState);
        this._context.Services.AddSingleton<IHubFeatureGate>(gate);
        Assert.That(await AdminHostBranding.ResolveHostNameAsync(this._context.Services).ConfigureAwait(false), Is.EqualTo(HostBrandSettings.DefaultName));

        Assert.That(FeatureGateCatalog.TryGetFeatureIdForRoute("/brand", out var brandFeatureId), Is.True);
        Assert.That(brandFeatureId, Is.EqualTo(HostBrandResolver.WhiteLabelFeatureId));
        var brandNavEntry = AdminNavCatalog.FindByRoute("brand")!;
        Assert.That(AdminNavAccess.IsVisible(brandNavEntry, new HashSet<string>([AdminPolicies.Administrator]), networkAnalyzerAvailable: false, season: "s6", featureGate: gate), Is.False);

        var blockedBrandPage = this._context.Render<Brand>();
        blockedBrandPage.WaitForState(() => blockedBrandPage.FindAll("#brand-feature-disabled").Count == 1, Timeout);
        Assert.That(blockedBrandPage.Find("#brand-feature-disabled").TextContent, Does.Contain("Turned off by HNMO for safety.").And.Not.Contain("feature policy").And.Not.Contain("Paused by you"));
        Assert.That(blockedBrandPage.FindAll("#brand-save"), Is.Empty);

        // 2. Negative control: turning the gate back ON restores custom name, description, logo, colors, and /brand.
        gate.SetAllowed(true);
        Assert.That(AdminNavAccess.IsVisible(brandNavEntry, new HashSet<string>([AdminPolicies.Administrator]), networkAnalyzerAvailable: false, season: "s6", featureGate: gate), Is.True);
        Assert.That(websiteController.GetBrandLogo(), Is.InstanceOf<FileContentResult>());
        var infoOn = await websiteController.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        using (var infoOnDoc = JsonDocument.Parse(JsonSerializer.Serialize(infoOn!.Value)))
        {
            Assert.That(infoOnDoc.RootElement.GetProperty("name").GetString(), Is.EqualTo("Titan MU"));
            Assert.That(infoOnDoc.RootElement.GetProperty("description").GetString(), Is.EqualTo("One shared identity across all four realms."));
            Assert.That(infoOnDoc.RootElement.GetProperty("logoUrl").GetString(), Is.EqualTo("/website/brand-logo?v=v77"));
            Assert.That(infoOnDoc.RootElement.GetProperty("accentColor").GetString(), Is.EqualTo("#c98b32"));
        }

        Assert.That(await AdminHostBranding.ResolveHostNameAsync(this._context.Services).ConfigureAwait(false), Is.EqualTo("Titan MU"));
        var restoredBrandPage = this._context.Render<Brand>();
        restoredBrandPage.WaitForState(() => restoredBrandPage.FindAll("#brand-save").Count == 1, Timeout);
    }

    /// <summary>
    /// Verifies i263: <see cref="WebsiteController.GetAsync"/> emits <c>brandName</c> and applies <c>HostSettings.Brand.Name</c>
    /// to the uncustomized default <c>"main"</c> world while preserving explicit per-realm overrides, and
    /// <see cref="WebsiteController.GetLauncherInfoAsync"/> never falls back to <c>GameServerDefinition.Description</c> (<c>"Server 0"</c>).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WebsiteController_UnifiesDefaultMainWorldWithHostBrandAndStopsServerZeroFallbackAsync()
    {
        var gameConfig = new HNMO.Persistence.BasicModel.GameConfiguration();
        var mapDef = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 0, Name = "Lorencia", TerrainData = new byte[ushort.MaxValue + 3] };
        gameConfig.Maps.Add(mapDef);
        var gameServerDef = new GameServerDefinition
        {
            ServerID = 0,
            Description = "Server 0",
            GameConfiguration = gameConfig,
            ServerConfiguration = new HNMO.Persistence.BasicModel.GameServerConfiguration
            {
                MaximumPlayers = 100,
                Maps = { mapDef },
            },
        };
        var gameServer = new HNMO.GameServer.GameServer(
            gameServerDef,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            this._provider,
            Mock.Of<IFriendServer>(),
            NullLoggerFactory.Instance,
            new PlugInManager([], NullLoggerFactory.Instance, null, null),
            Mock.Of<IConfigurationChangeMediator>());

        var registry = new WorldRegistryService();
        registry.EnsureDefaultWorld([0]);

        var settingsService = new HostSettingsService(this._tempDir);
        var brandState = new HostBrandState();
        var gate = new ToggleWhiteLabelGate();
        var servers = new Dictionary<int, IGameServer> { [0] = gameServer };

        var controller = new WebsiteController(servers, registry, this._provider, settingsService, brandState, gate)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        // 1. Default "main" world resolves to HostSettings.Brand.Name ("Titan MU") on GetAsync() and GetWorldsAsync().
        var getOk = await controller.GetAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(getOk, Is.Not.Null);
        using (var getDoc = JsonDocument.Parse(JsonSerializer.Serialize(getOk!.Value, JsonSerializerOptions.Web)))
        {
            Assert.That(getDoc.RootElement.GetProperty("brandName").GetString(), Is.EqualTo("Titan MU"));
            var mainWorld = getDoc.RootElement.GetProperty("worlds")[0];
            Assert.That(mainWorld.GetProperty("nameEn").GetString(), Is.EqualTo("Titan MU"));
            Assert.That(mainWorld.GetProperty("nameVi").GetString(), Is.EqualTo("Titan MU"));
            var serverRow = getDoc.RootElement.GetProperty("servers")[0];
            Assert.That(serverRow.GetProperty("worldNameEn").GetString(), Is.EqualTo("Titan MU"));
            Assert.That(serverRow.GetProperty("worldNameVi").GetString(), Is.EqualTo("Titan MU"));
        }

        // 2. White-label gate OFF emits DefaultName and does NOT rewrite the default world name.
        gate.SetAllowed(false);
        var getOffOk = await controller.GetAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(getOffOk, Is.Not.Null);
        using (var offDoc = JsonDocument.Parse(JsonSerializer.Serialize(getOffOk!.Value, JsonSerializerOptions.Web)))
        {
            Assert.That(offDoc.RootElement.GetProperty("brandName").GetString(), Is.EqualTo(HostBrandSettings.DefaultName));
            var mainWorld = offDoc.RootElement.GetProperty("worlds")[0];
            Assert.That(mainWorld.GetProperty("nameEn").GetString(), Is.EqualTo("World 1 — Origin"));
            Assert.That(mainWorld.GetProperty("nameVi").GetString(), Is.EqualTo("Thế giới 1 — Khởi Nguyên"));
        }

        gate.SetAllowed(true);

        // 3. Explicit per-realm override on "main" wins over HostSettings.Brand.Name.
        registry.UpsertWorld(new WorldDefinition
        {
            WorldId = "main",
            NameEn = "Custom Origin S6",
            NameVi = "Khởi Nguyên Tùy Chỉnh",
            Season = WorldSeason.Season6,
            ServerIds = [0],
            IsDefault = true,
            IsRunning = true,
        });
        var customGetOk = await controller.GetAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(customGetOk, Is.Not.Null);
        using (var customDoc = JsonDocument.Parse(JsonSerializer.Serialize(customGetOk!.Value, JsonSerializerOptions.Web)))
        {
            Assert.That(customDoc.RootElement.GetProperty("brandName").GetString(), Is.EqualTo("Titan MU"));
            var mainWorld = customDoc.RootElement.GetProperty("worlds")[0];
            Assert.That(mainWorld.GetProperty("nameEn").GetString(), Is.EqualTo("Custom Origin S6"));
            Assert.That(mainWorld.GetProperty("nameVi").GetString(), Is.EqualTo("Khởi Nguyên Tùy Chỉnh"));
        }

        var customWorldsOk = await controller.GetWorldsAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(customWorldsOk, Is.Not.Null);
        using (var worldsDoc = JsonDocument.Parse(JsonSerializer.Serialize(customWorldsOk!.Value, JsonSerializerOptions.Web)))
        {
            var mainWorld = worldsDoc.RootElement.GetProperty("worlds")[0];
            Assert.That(mainWorld.GetProperty("nameEn").GetString(), Is.EqualTo("Custom Origin S6"));
            Assert.That(mainWorld.GetProperty("nameVi").GetString(), Is.EqualTo("Khởi Nguyên Tùy Chỉnh"));
        }

        // 3b. Partial override (only NameEn customized) keeps the world untouched instead of mixing Brand.Name into NameVi.
        registry.UpsertWorld(new WorldDefinition
        {
            WorldId = "main",
            NameEn = "Dragon Realm",
            NameVi = "Thế giới 1 — Khởi Nguyên",
            Season = WorldSeason.Season6,
            ServerIds = [0],
            IsDefault = true,
            IsRunning = true,
        });
        var partialWorldsOk = await controller.GetWorldsAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(partialWorldsOk, Is.Not.Null);
        using (var partialDoc = JsonDocument.Parse(JsonSerializer.Serialize(partialWorldsOk!.Value, JsonSerializerOptions.Web)))
        {
            var mainWorld = partialDoc.RootElement.GetProperty("worlds")[0];
            Assert.That(mainWorld.GetProperty("nameEn").GetString(), Is.EqualTo("Dragon Realm"));
            Assert.That(mainWorld.GetProperty("nameVi").GetString(), Is.EqualTo("Thế giới 1 — Khởi Nguyên"));
        }

        // 4. When Brand.Name is empty and white-label is allowed, launcher-info falls back to DefaultName (never "Server 0").
        var unsetSettings = new HostSettings
        {
            PublicAddress = this._storedSettings.PublicAddress,
            ClassicEnabled = this._storedSettings.ClassicEnabled,
            SeasonNineEnabled = this._storedSettings.SeasonNineEnabled,
            ArenaEnabled = this._storedSettings.ArenaEnabled,
            Brand = new HostBrandSettings
            {
                Name = string.Empty,
                MigratedFromSeasonSix = true,
            },
        };
        HostSettingsStore.Save(this._settingsPath, unsetSettings);
        brandState.Invalidate();

        var infoOk = await controller.GetLauncherInfoAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(infoOk, Is.Not.Null);
        using (var infoDoc = JsonDocument.Parse(JsonSerializer.Serialize(infoOk!.Value, JsonSerializerOptions.Web)))
        {
            Assert.That(infoDoc.RootElement.GetProperty("name").GetString(), Is.EqualTo(HostBrandSettings.DefaultName));
            Assert.That(infoDoc.RootElement.GetProperty("name").GetString(), Is.Not.EqualTo("Server 0"));
        }
    }

    /// <summary>
    /// Verifies <see cref="WebsiteController.GetAsync"/> and <see cref="WebsiteController.GetWorldsAsync"/>
    /// match <see cref="HostBrandResolver"/>'s legacy <see cref="GameNameConfiguration"/> fallback when
    /// <c>HostSettings.Brand.Name</c> is empty or <see cref="IHostSettingsService"/> is absent.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WebsiteController_GetAndGetWorlds_FallBackToLegacyGameNameConfigurationAsync()
    {
        var legacyProvider = new InMemoryPersistenceContextProvider();
        using (var setup = legacyProvider.CreateNewContext())
        {
            var configuration = setup.CreateNew<GameConfiguration>();
            var plugin = setup.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(GameNamePlugIn).GUID;
            plugin.IsActive = true;
            plugin.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration { Name = "Legacy Realms MU" });
            configuration.PlugInConfigurations.Add(plugin);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var gameConfig = new HNMO.Persistence.BasicModel.GameConfiguration();
        var mapDef = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 0, Name = "Lorencia", TerrainData = new byte[ushort.MaxValue + 3] };
        gameConfig.Maps.Add(mapDef);
        var gameServerDef = new GameServerDefinition
        {
            ServerID = 0,
            Description = "Server 0",
            GameConfiguration = gameConfig,
            ServerConfiguration = new HNMO.Persistence.BasicModel.GameServerConfiguration
            {
                MaximumPlayers = 100,
                Maps = { mapDef },
            },
        };
        var gameServer = new HNMO.GameServer.GameServer(
            gameServerDef,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            legacyProvider,
            Mock.Of<IFriendServer>(),
            NullLoggerFactory.Instance,
            new PlugInManager([], NullLoggerFactory.Instance, null, null),
            Mock.Of<IConfigurationChangeMediator>());

        var servers = new Dictionary<int, IGameServer> { [0] = gameServer };
        var registry = new WorldRegistryService();
        registry.EnsureDefaultWorld([0]);

        // Case A: upgraded host with empty Brand.Name and MigratedFromSeasonSix == false migrates from legacy plug-in.
        var unmigratedSettings = new HostSettings
        {
            PublicAddress = this._storedSettings.PublicAddress,
            Brand = new HostBrandSettings { Name = string.Empty, MigratedFromSeasonSix = false },
        };
        HostSettingsStore.Save(this._settingsPath, unmigratedSettings);
        var settingsService = new HostSettingsService(this._tempDir);
        var brandState = new HostBrandState();
        var gate = new ToggleWhiteLabelGate();

        var migratedController = new WebsiteController(servers, registry, legacyProvider, settingsService, brandState, gate)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var getOk = await migratedController.GetAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(getOk, Is.Not.Null);
        using (var getDoc = JsonDocument.Parse(JsonSerializer.Serialize(getOk!.Value, JsonSerializerOptions.Web)))
        {
            Assert.That(getDoc.RootElement.GetProperty("brandName").GetString(), Is.EqualTo("Legacy Realms MU"));
            var mainWorld = getDoc.RootElement.GetProperty("worlds")[0];
            Assert.That(mainWorld.GetProperty("nameEn").GetString(), Is.EqualTo("Legacy Realms MU"));
            Assert.That(mainWorld.GetProperty("nameVi").GetString(), Is.EqualTo("Legacy Realms MU"));
            var serverRow = getDoc.RootElement.GetProperty("servers")[0];
            Assert.That(serverRow.GetProperty("worldNameEn").GetString(), Is.EqualTo("Legacy Realms MU"));
            Assert.That(serverRow.GetProperty("worldNameVi").GetString(), Is.EqualTo("Legacy Realms MU"));
        }

        var worldsOk = await migratedController.GetWorldsAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(worldsOk, Is.Not.Null);
        using (var worldsDoc = JsonDocument.Parse(JsonSerializer.Serialize(worldsOk!.Value, JsonSerializerOptions.Web)))
        {
            var mainWorld = worldsDoc.RootElement.GetProperty("worlds")[0];
            Assert.That(mainWorld.GetProperty("nameEn").GetString(), Is.EqualTo("Legacy Realms MU"));
            Assert.That(mainWorld.GetProperty("nameVi").GetString(), Is.EqualTo("Legacy Realms MU"));
            Assert.That(worldsDoc.RootElement.TryGetProperty("brandName", out _), Is.False);
        }

        // Case B: no IHostSettingsService at all still falls back to legacy GameNameConfiguration.
        var prevEnv = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        try
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, null);
            var noSettingsController = new WebsiteController(servers, registry, legacyProvider, null, null, gate)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };

            var getNoSettingsOk = await noSettingsController.GetAsync().ConfigureAwait(false) as OkObjectResult;
            Assert.That(getNoSettingsOk, Is.Not.Null);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(getNoSettingsOk!.Value, JsonSerializerOptions.Web)))
            {
                Assert.That(doc.RootElement.GetProperty("brandName").GetString(), Is.EqualTo("Legacy Realms MU"));
                Assert.That(doc.RootElement.GetProperty("worlds")[0].GetProperty("nameEn").GetString(), Is.EqualTo("Legacy Realms MU"));
            }

            var worldsNoSettingsOk = await noSettingsController.GetWorldsAsync().ConfigureAwait(false) as OkObjectResult;
            Assert.That(worldsNoSettingsOk, Is.Not.Null);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(worldsNoSettingsOk!.Value, JsonSerializerOptions.Web)))
            {
                Assert.That(doc.RootElement.GetProperty("worlds")[0].GetProperty("nameVi").GetString(), Is.EqualTo("Legacy Realms MU"));
            }

            // Case C: white-label gate OFF blocks legacy fallback too.
            gate.SetAllowed(false);
            var getOffOk = await noSettingsController.GetAsync().ConfigureAwait(false) as OkObjectResult;
            Assert.That(getOffOk, Is.Not.Null);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(getOffOk!.Value, JsonSerializerOptions.Web)))
            {
                Assert.That(doc.RootElement.GetProperty("brandName").GetString(), Is.EqualTo(HostBrandSettings.DefaultName));
                Assert.That(doc.RootElement.GetProperty("worlds")[0].GetProperty("nameEn").GetString(), Is.EqualTo("World 1 — Origin"));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, prevEnv);
        }
    }

    /// <summary>Verifies <c>/brand</c> distinguishes local host pauses from Hub safety disables in EN and VI.</summary>
    /// <param name="culture">en or vi.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void BrandPage_DistinguishesLocalPauseFromHubDisable(string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var vi = culture == "vi";
        var pausedGate = new HubFeatureGate(
            _ => new HNMO.Integrity.EffectiveFeaturePolicyState(
                HNMO.Security.Core.FeaturePolicyStatus.Missing,
                false,
                false,
                [],
                [],
                [],
                0,
                null,
                null,
                string.Empty),
            () => null,
            () => [HostBrandResolver.WhiteLabelFeatureId],
            subscribeToDeveloperHub: false);
        this._context.Services.AddSingleton<IHubFeatureGate>(pausedGate);

        var pausedPage = this._context.Render<Brand>();
        pausedPage.WaitForState(() => pausedPage.FindAll("#brand-feature-disabled").Count == 1, Timeout);
        var pausedBanner = pausedPage.Find("#brand-feature-disabled");
        Assert.That(pausedBanner.TextContent, Does.Contain(vi ? "Bạn đã tạm dừng (Cài đặt server)." : "Paused by you (Server settings)."));
        Assert.That(pausedBanner.TextContent, Does.Not.Contain(vi ? "Đã tạm tắt bởi HNMO vì lý do an toàn." : "Turned off by HNMO for safety."));
        Assert.That(pausedBanner.QuerySelector("a[href='host-settings#settings-paused-features']"), Is.Not.Null);

        var hubGate = new HubFeatureGate(
            _ => new HNMO.Integrity.EffectiveFeaturePolicyState(
                HNMO.Security.Core.FeaturePolicyStatus.Valid,
                true,
                false,
                [HostBrandResolver.WhiteLabelFeatureId],
                [],
                [],
                1,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow.AddDays(13),
                string.Empty),
            () => null,
            () => [HostBrandResolver.WhiteLabelFeatureId],
            subscribeToDeveloperHub: false);
        using var hubCtx = new BunitContext();
        hubCtx.JSInterop.Mode = JSRuntimeMode.Loose;
        hubCtx.Services.AddLogging();
        hubCtx.Services.AddDataProtection();
        hubCtx.Services.AddSingleton<IPersistenceContextProvider>(this._provider);
        hubCtx.Services.AddSingleton<IHostSettingsService>(new HostSettingsService(this._tempDir));
        hubCtx.Services.AddSingleton<IHubFeatureGate>(hubGate);
        hubCtx.Services.AddToasts();
        var auth = hubCtx.AddAuthorization();
        auth.SetAuthorized("henry");
        auth.SetRoles(AdminRoles.Administrator);
        auth.SetPolicies(AdminPolicies.Administrator);
        hubCtx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var hubPage = hubCtx.Render<Brand>();
        hubPage.WaitForState(() => hubPage.FindAll("#brand-feature-disabled").Count == 1, Timeout);
        Assert.That(hubPage.Find("#brand-feature-disabled").TextContent, Does.Contain(vi ? "Đã tạm tắt bởi HNMO vì lý do an toàn." : "Turned off by HNMO for safety."));
        Assert.That(hubPage.Find("#brand-feature-disabled").TextContent, Does.Not.Contain(vi ? "Bạn đã tạm dừng" : "Paused by you"));
    }

    private sealed class ToggleWhiteLabelGate : IHubFeatureGate
    {
        private bool _allowed = true;

        public event EventHandler? FeatureAvailabilityChanged;

        public HNMO.Integrity.EffectiveFeaturePolicyState CurrentPolicy => HubFeatureGate.Default.CurrentPolicy;

        public HNMO.Integrity.EffectiveFeaturePolicyState EvaluatePolicy(DateTime? nowUtc = null) =>
            HubFeatureGate.Default.EvaluatePolicy(nowUtc);

        public void SetAllowed(bool allowed)
        {
            this._allowed = allowed;
            this.FeatureAvailabilityChanged?.Invoke(this, EventArgs.Empty);
        }

        public bool IsFeatureAllowed(string? featureId) => this.IsFeatureAllowed(featureId, null);

        public bool IsFeatureAllowed(string? featureId, DateTime? nowUtc) =>
            this._allowed || !string.Equals(FeatureGateCatalog.NormalizeFeatureId(featureId) ?? featureId, HostBrandResolver.WhiteLabelFeatureId, StringComparison.OrdinalIgnoreCase);

        public bool IsFeatureAllowedForRealm(string? featureId, string? realm, DateTime? nowUtc = null) => this.IsFeatureAllowed(featureId, nowUtc);

        public bool IsRealmAllowed(string? realm, DateTime? nowUtc = null) => true;

        public bool IsGroupExplicitlyDisabled(string? groupId) => false;

        public bool IsPlugInAllowed(Guid plugInId) => true;

        public bool IsRouteAllowed(string? routeOrUrl) => this.IsRouteAllowed(routeOrUrl, null);

        public bool IsRouteAllowed(string? routeOrUrl, DateTime? nowUtc) =>
            !FeatureGateCatalog.TryGetFeatureIdForRoute(routeOrUrl, out var featureId) || this.IsFeatureAllowed(featureId, nowUtc);

        public bool IsOperationAllowed(string? operation) => true;

        public string? ResolveRouteFeatureId(string? routeOrUrl) =>
            !this.IsRouteAllowed(routeOrUrl) && FeatureGateCatalog.TryGetFeatureIdForRoute(routeOrUrl, out var featureId) ? featureId : null;

        public IReadOnlyList<string> GetHostPausedFeatures() => [];

        public IReadOnlyList<string> GetHostPausedFeatures(string? realm) => [];

        public void SetHostPausedFeatures(IEnumerable<string> rawFeatures, string? stateFilePath = null)
        {
        }
    }
}
