// <copyright file="GlobalLanguageSwitchRenderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Localization;

using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// Verifies global EN/VI language resolution (full <see cref="RequestLocalizationMiddleware"/> pipeline,
/// <c>?lang=en|vi</c> culture-cookie persistence for Blazor Interactive Server circuit attach,
/// live culture switching without reload, and absence of page-level toggle buttons) across
/// updated admin pages and all four realms (i334).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class GlobalLanguageSwitchRenderTests
{
    private CultureInfo _previousCulture = null!;
    private CultureInfo _previousUiCulture = null!;

    /// <summary>Saves both cultures and resets them to English.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentCulture;
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        var en = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentCulture = en;
        CultureInfo.CurrentUICulture = en;
    }

    /// <summary>Restores both original cultures.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentCulture = this._previousCulture;
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>Verifies provider order on the configured <see cref="RequestLocalizationOptions"/> and idempotency when invoked twice.</summary>
    [Test]
    public void RequestLocalizationProviderOrderIsExplicit()
    {
        var options = new RequestLocalizationOptions();
        WebApplicationExtensions.ConfigureRequestLocalization(options);
        WebApplicationExtensions.ConfigureRequestLocalization(options);

        Assert.That(options.RequestCultureProviders, Has.Count.EqualTo(4));
        Assert.That(options.RequestCultureProviders[0], Is.InstanceOf<QueryStringRequestCultureProvider>());
        Assert.That(options.RequestCultureProviders[1], Is.InstanceOf<CustomRequestCultureProvider>());
        Assert.That(options.RequestCultureProviders[2], Is.InstanceOf<CookieRequestCultureProvider>());
        Assert.That(options.RequestCultureProviders[3], Is.InstanceOf<AcceptLanguageHeaderRequestCultureProvider>());
    }

    /// <summary>
    /// Verifies <see cref="LanguageSwitch.CultureSetUrl"/> strips <c>lang</c>, <c>culture</c>, and <c>ui-culture</c>
    /// from <c>redirectUri</c> while keeping other query parameters, and that switching from <c>?lang=vi</c> to <c>en</c>
    /// (and <c>?lang=en</c> to <c>vi</c>) resolves and persists the target culture after redirect.
    /// </summary>
    /// <param name="initialLang">Initial <c>?lang=</c> query value.</param>
    /// <param name="targetCulture">Target culture selected in the global switch.</param>
    /// <returns>The async task.</returns>
    [TestCase("vi", "en")]
    [TestCase("en", "vi")]
    public async Task GlobalLanguageSwitchFromLangQueryUrlIsNotTrappedByRedirectAsync(string initialLang, string targetCulture)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.Configure<RequestLocalizationOptions>(WebApplicationExtensions.ConfigureRequestLocalization);
        await using var sp = services.BuildServiceProvider();

        var app = new ApplicationBuilder(sp);
        app.UseAdminPanelRequestLocalization();
        string? seenCulture = null;
        string? seenUiCulture = null;
        app.Run(ctx =>
        {
            seenCulture = CultureInfo.CurrentCulture.TwoLetterISOLanguageName;
            seenUiCulture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return Task.CompletedTask;
        });
        var pipeline = app.Build();

        // 1. Initial GET /anti-cheat?lang=<initialLang>&tab=rules sets the initial cookie.
        var initialHttp = new DefaultHttpContext { RequestServices = sp };
        initialHttp.Request.Method = "GET";
        initialHttp.Request.Path = "/anti-cheat";
        initialHttp.Request.Scheme = "https";
        initialHttp.Request.QueryString = new QueryString($"?lang={initialLang}&tab=rules");
        await pipeline(initialHttp).ConfigureAwait(false);
        Assert.That(seenUiCulture, Is.EqualTo(initialLang));

        // 2. Global switch builds Culture/Set URL without lang/culture/ui-culture in redirectUri.
        var setUrl = LanguageSwitch.CultureSetUrl(
            targetCulture,
            $"https://localhost/anti-cheat?lang={initialLang}&culture={initialLang}&ui-culture={initialLang}&tab=rules");
        var parsedSetQuery = QueryHelpers.ParseQuery(setUrl.Split('?', 2)[1]);
        var redirectUri = parsedSetQuery["redirectUri"].ToString();
        Assert.That(redirectUri, Is.EqualTo("/anti-cheat?tab=rules"));

        // 3. CultureController.Set writes the target culture cookie and issues a local redirect.
        var urlHelper = new Mock<IUrlHelper>();
        urlHelper.Setup(u => u.IsLocalUrl(redirectUri)).Returns(true);
        var controllerHttp = new DefaultHttpContext { RequestServices = sp };
        var controller = new CultureController(sp.GetRequiredService<IOptions<RequestLocalizationOptions>>())
        {
            ControllerContext = new ControllerContext { HttpContext = controllerHttp },
            Url = urlHelper.Object,
        };
        var result = controller.Set(parsedSetQuery["culture"].ToString(), redirectUri) as LocalRedirectResult;
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Url, Is.EqualTo("/anti-cheat?tab=rules"));

        // 4. Redirected GET resolves and persists targetCulture instead of reverting to initialLang.
        var expectedCookieValue = CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(targetCulture, targetCulture));
        Assert.That(
            controllerHttp.Response.Headers.SetCookie.ToString(),
            Does.Contain($"{CookieRequestCultureProvider.DefaultCookieName}={Uri.EscapeDataString(expectedCookieValue)}"));

        var redirectParts = result.Url.Split('?', 2);
        var redirectedHttp = new DefaultHttpContext { RequestServices = sp };
        redirectedHttp.Request.Method = "GET";
        redirectedHttp.Request.Path = redirectParts[0];
        redirectedHttp.Request.Scheme = "https";
        redirectedHttp.Request.QueryString = redirectParts.Length > 1 ? new QueryString("?" + redirectParts[1]) : QueryString.Empty;
        redirectedHttp.Request.Headers.Cookie = $"{CookieRequestCultureProvider.DefaultCookieName}={Uri.EscapeDataString(expectedCookieValue)}";
        await pipeline(redirectedHttp).ConfigureAwait(false);

        Assert.That(seenCulture, Is.EqualTo(targetCulture));
        Assert.That(seenUiCulture, Is.EqualTo(targetCulture));
    }

    /// <summary>
    /// Full middleware pipeline checks: <c>GET ?lang=vi|en</c> sets both <see cref="CultureInfo.CurrentCulture"/> and
    /// <see cref="CultureInfo.CurrentUICulture"/>, overrides an existing cookie, and persists the matching culture cookie
    /// for Interactive Server circuit attach; <c>?lang=fr</c> falls back to the cookie with no <c>Set-Cookie</c>;
    /// <c>POST /_blazor</c> honors the cookie without overwriting it.
    /// </summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Request path.</param>
    /// <param name="query">Query string.</param>
    /// <param name="cookieCulture">Existing cookie culture, or null.</param>
    /// <param name="scheme">HTTP scheme (<c>http</c> or <c>https</c>).</param>
    /// <param name="expectedCulture">Expected resolved culture and UI culture.</param>
    /// <param name="expectedSetCookieCulture">Expected persisted cookie culture, or null if no cookie should be written.</param>
    /// <returns>The async task.</returns>
    [TestCase("GET", "/anti-cheat", "?lang=vi", "en", "http", 200, false, "vi", "vi", false)]
    [TestCase("GET", "/anti-cheat", "?lang=en", "vi", "https", 200, false, "en", "en", true)]
    [TestCase("GET", "/anti-cheat", "?lang=VI", null, "http", 200, false, "vi", "vi", false)]
    [TestCase("GET", "/anti-cheat", "?lang=vi", "en", "http", 200, true, "vi", "vi", true)]
    [TestCase("GET", "/anti-cheat", "?culture=fr&lang=vi", "en", "http", 200, false, "vi", "vi", false)]
    [TestCase("GET", "/anti-cheat", "?lang=fr", "en", "http", 200, false, "en", null, false)]
    [TestCase("GET", "/anti-cheat", "?lang=fr", "vi", "http", 200, false, "vi", null, false)]
    [TestCase("GET", "/api/health", "?lang=vi", "en", "http", 200, false, "vi", null, false)]
    [TestCase("GET", "/item-icons/0/0", "?lang=vi", "en", "http", 200, false, "vi", null, false)]
    [TestCase("GET", "/_blazor", "?lang=vi", "en", "http", 200, false, "vi", null, false)]
    [TestCase("GET", "/logs/app.log", "?lang=vi", "en", "http", 200, false, "vi", null, false)]
    [TestCase("GET", "/data/lang/vi.json", "?lang=vi", "en", "http", 200, false, "vi", null, false)]
    [TestCase("GET", "/Culture/Set", "?lang=vi", "en", "http", 200, false, "vi", null, false)]
    [TestCase("GET", "/auth/google/start", "?lang=vi", "en", "http", 200, false, "vi", null, false)]
    [TestCase("GET", "/anti-cheat", "?lang=vi", "en", "http", 302, false, "vi", null, false)]
    [TestCase("GET", "/anti-cheat", "?lang=vi", "en", "http", 401, false, "vi", null, false)]
    [TestCase("GET", "/anti-cheat", "?lang=vi", "en", "http", 404, false, "vi", null, false)]
    [TestCase("GET", "/anti-cheat", "?culture=en&ui-culture=en&lang=vi", "vi", "http", 200, false, "en", null, false)]
    [TestCase("POST", "/_blazor", "", "vi", "http", 200, false, "vi", null, false)]
    [TestCase("GET", "/anti-cheat", "", null, "http", 200, false, "en", null, false)]
    public async Task RequestLocalizationMiddlewareResolvesCulturesAndPersistsCircuitCookieAsync(
        string method,
        string path,
        string query,
        string? cookieCulture,
        string scheme,
        int statusCode,
        bool loopbackForwardedHttps,
        string expectedCulture,
        string? expectedSetCookieCulture,
        bool expectSecureCookie)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.Configure<RequestLocalizationOptions>(WebApplicationExtensions.ConfigureRequestLocalization);
        await using var sp = services.BuildServiceProvider();

        var app = new ApplicationBuilder(sp);
        app.UseAdminPanelRequestLocalization();

        string? seenCulture = null;
        string? seenUiCulture = null;
        app.Run(ctx =>
        {
            ctx.Response.StatusCode = statusCode;
            seenCulture = CultureInfo.CurrentCulture.TwoLetterISOLanguageName;
            seenUiCulture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return Task.CompletedTask;
        });

        var pipeline = app.Build();
        var http = new DefaultHttpContext { RequestServices = sp };
        http.Request.Method = method;
        http.Request.Path = path;
        http.Request.Scheme = scheme;
        http.Request.QueryString = new QueryString(query);
        if (loopbackForwardedHttps)
        {
            http.Connection.RemoteIpAddress = IPAddress.Loopback;
            http.Request.Headers["X-Forwarded-Proto"] = "https";
        }

        if (cookieCulture is not null)
        {
            var value = CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(cookieCulture, cookieCulture));
            http.Request.Headers.Cookie = $"{CookieRequestCultureProvider.DefaultCookieName}={Uri.EscapeDataString(value)}";
        }

        await pipeline(http).ConfigureAwait(false);

        Assert.That(seenCulture, Is.EqualTo(expectedCulture));
        Assert.That(seenUiCulture, Is.EqualTo(expectedCulture));

        var setCookies = http.Response.Headers.SetCookie.ToString();
        if (expectedSetCookieCulture is null)
        {
            Assert.That(setCookies, Is.Empty);
        }
        else
        {
            var expectedEncoded = Uri.EscapeDataString(
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(expectedSetCookieCulture, expectedSetCookieCulture)));
            Assert.That(setCookies, Does.Contain($"{CookieRequestCultureProvider.DefaultCookieName}={expectedEncoded}"));
            Assert.That(setCookies, Does.Contain("samesite=lax").IgnoreCase);
            Assert.That(setCookies, Does.Contain("httponly").IgnoreCase);
            if (expectSecureCookie)
            {
                Assert.That(setCookies, Does.Contain("secure").IgnoreCase);
            }
            else
            {
                Assert.That(setCookies, Does.Not.Contain("secure").IgnoreCase);
            }
        }
    }

    /// <summary><see cref="AntiCheat"/> renders EN initially, switches live to VI and back to EN, renders VI on SSR, and exposes no page-level switch.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task AntiCheatFollowsGlobalLanguageAndSwitchesLiveAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-i334-ac-{Guid.NewGuid():N}.json");
        try
        {
            var (provider, source, writes) = await CreatePluginServicesAsync(
                typeof(AntiCheatPlugIn),
                new AntiCheatConfiguration { FileName = file }).ConfigureAwait(false);

            await using var ctx = CreateBunitContext(provider, source, writes);
            ctx.Services.AddSingleton(Mock.Of<ILogger<AntiCheat>>());

            var cut = ctx.Render<AntiCheat>();
            cut.WaitForAssertion(() => Assert.That(cut.FindAll("#acStrikeLimit"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(10));
            AssertNoPageLanguageToggle(cut);
            Assert.That(cut.Find("h3").TextContent, Does.Contain("Anti-Cheat Authority"));

            SetUiCulture("vi");
            cut.Render();
            Assert.That(cut.Find("h3").TextContent, Does.Contain("Kiểm Soát Chống Gian Lận"));

            SetUiCulture("en");
            cut.Render();
            Assert.That(cut.Find("h3").TextContent, Does.Contain("Anti-Cheat Authority"));

            SetUiCulture("vi");
            var ssrVi = ctx.Render<AntiCheat>();
            ssrVi.WaitForAssertion(() => Assert.That(ssrVi.Find("h3").TextContent, Does.Contain("Kiểm Soát Chống Gian Lận")), TimeSpan.FromSeconds(10));
        }
        finally
        {
            DeleteIfExists(file);
        }
    }

    /// <summary><see cref="RateTuning"/> renders EN, switches live to VI and back to EN, renders VI on SSR, and has no page-level switch.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task RateTuningFollowsGlobalLanguageAndSwitchesLiveAsync()
    {
        var (provider, source, writes) = await CreatePluginServicesAsync(
            typeof(RateTuningPlugIn),
            new RateTuningConfiguration()).ConfigureAwait(false);

        await using var ctx = CreateBunitContext(provider, source, writes);
        ctx.Services.AddSingleton(Mock.Of<ILogger<RateTuning>>());

        var cut = ctx.Render<RateTuning>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("h3").TextContent, Does.Contain("Rate & Balance Tuning")), TimeSpan.FromSeconds(10));
        AssertNoPageLanguageToggle(cut);

        SetUiCulture("vi");
        cut.Render();
        Assert.That(cut.Find("h3").TextContent, Does.Contain("Cân Chỉnh Tỉ Lệ Ngọc"));

        SetUiCulture("en");
        cut.Render();
        Assert.That(cut.Find("h3").TextContent, Does.Contain("Rate & Balance Tuning"));

        SetUiCulture("vi");
        var ssrVi = ctx.Render<RateTuning>();
        ssrVi.WaitForAssertion(() => Assert.That(ssrVi.Find("h3").TextContent, Does.Contain("Cân Chỉnh Tỉ Lệ Ngọc")), TimeSpan.FromSeconds(10));
    }

    /// <summary><see cref="Worlds"/> renders all 4 realms in EN and switches live to VI and back without reload.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task WorldsFollowsGlobalLanguageAcrossAllFourRealmsAsync()
    {
        var registry = new WorldRegistryService();
        registry.EnsureDefaultWorld([0]);
        registry.UpsertWorld(new WorldDefinition { WorldId = "s9", NameEn = "Season Nine", NameVi = "Mùa 9", Season = WorldSeason.Season9, ServerIds = [1] });
        registry.UpsertWorld(new WorldDefinition { WorldId = "arena", NameEn = "Arena Realm", NameVi = "Đấu Trường", Season = WorldSeason.Arena, ServerIds = [2] });
        registry.UpsertWorld(new WorldDefinition { WorldId = "classic", NameEn = "Classic Realm", NameVi = "Cổ Điển", Season = WorldSeason.Classic, ServerIds = [3] });
        var provider = new InMemoryPersistenceContextProvider();
        registry.RegisterWorldContextProvider("main", provider);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(Array.Empty<IManageableServer>());
        var ops = new WorldsOperations(registry, serverProvider.Object, provider, AdminOperationTestServices.CreateExecutor());

        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(ops);
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var cut = ctx.Render<Worlds>();
        AssertNoPageLanguageToggle(cut);
        Assert.That(cut.Find("h3").TextContent, Does.Contain("Worlds & Multi-Realm Databases"));
        var badges = cut.FindAll(".world-season-badge").Select(b => b.TextContent.Trim()).ToList();
        Assert.That(badges, Is.EquivalentTo(new[] { "S6.3", "S9", "Arena", "Classic 0.97d" }));

        SetUiCulture("vi");
        cut.Render();
        Assert.That(cut.Find("h3").TextContent, Does.Contain("Quản lý Thế giới"));
        Assert.That(cut.Markup, Does.Contain("Mùa 9").And.Contain("Đấu Trường").And.Contain("Cổ Điển"));

        SetUiCulture("en");
        cut.Render();
        Assert.That(cut.Find("h3").TextContent, Does.Contain("Worlds & Multi-Realm Databases"));
    }

    /// <summary><see cref="S6Events"/> renders EN, switches live to VI and back, renders VI on SSR, and has no page-level switch.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task S6EventsFollowsGlobalLanguageAndSwitchesLiveAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-i334-s6-{Guid.NewGuid():N}.json");
        try
        {
            var (provider, source, writes) = await CreatePluginServicesAsync(
                typeof(S6EventsPlugIn),
                new S6EventsConfiguration { FileName = file }).ConfigureAwait(false);

            await using var ctx = CreateBunitContext(provider, source, writes);
            ctx.Services.AddSingleton(Mock.Of<ILogger<S6Events>>());

            var cut = ctx.Render<S6Events>();
            cut.WaitForAssertion(() => Assert.That(cut.Find("h3").TextContent, Does.Contain("Season 6 Events & Exchanges")), TimeSpan.FromSeconds(10));
            AssertNoPageLanguageToggle(cut);

            SetUiCulture("vi");
            cut.Render();
            Assert.That(cut.Find("h3").TextContent, Does.Contain("Sự Kiện & Đổi Thưởng Season 6"));

            SetUiCulture("en");
            cut.Render();
            Assert.That(cut.Find("h3").TextContent, Does.Contain("Season 6 Events & Exchanges"));

            SetUiCulture("vi");
            var ssrVi = ctx.Render<S6Events>();
            ssrVi.WaitForAssertion(() => Assert.That(ssrVi.Find("h3").TextContent, Does.Contain("Sự Kiện & Đổi Thưởng Season 6")), TimeSpan.FromSeconds(10));
        }
        finally
        {
            DeleteIfExists(file);
        }
    }

    /// <summary><see cref="S9Events"/> and <see cref="S9Systems"/> switch live between EN and VI without page-level toggles or duplicated help text.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task S9PagesFollowGlobalLanguageAndSwitchLiveAsync()
    {
        var s9EventsFile = Path.Combine(Path.GetTempPath(), $"hnmo-i334-s9e-{Guid.NewGuid():N}.json");
        try
        {
            var (eventsProvider, eventsSource, eventsWrites) = await CreatePluginServicesAsync(
                typeof(SeasonNineEventsPlugIn),
                new SeasonNineEventsConfiguration { FileName = s9EventsFile }).ConfigureAwait(false);
            await using (var ctx = CreateBunitContext(eventsProvider, eventsSource, eventsWrites))
            {
                ctx.Services.AddSingleton(Mock.Of<ILogger<S9Events>>());
                var cut = ctx.Render<S9Events>();
                cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Time zone of all times")), TimeSpan.FromSeconds(10));
                AssertNoPageLanguageToggle(cut);
                Assert.That(cut.FindAll(".page-help__more"), Is.Empty, "S9Events PageHelp must not duplicate Text in ChildContent");

                SetUiCulture("vi");
                cut.Render();
                Assert.That(cut.Markup, Does.Contain("Múi giờ của mọi khung giờ"));

                SetUiCulture("en");
                cut.Render();
                Assert.That(cut.Markup, Does.Contain("Time zone of all times"));
            }

            SetUiCulture("en");
            var (sysProvider, sysSource, sysWrites) = await CreatePluginServicesAsync(
                typeof(SeasonNineSystemsPlugIn),
                new SeasonNineSystemsConfiguration()).ConfigureAwait(false);
            await using (var ctx = CreateBunitContext(sysProvider, sysSource, sysWrites))
            {
                ctx.Services.AddSingleton(Mock.Of<ILogger<S9Systems>>());
                var cut = ctx.Render<S9Systems>();
                cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Master Tree (330)")), TimeSpan.FromSeconds(10));
                AssertNoPageLanguageToggle(cut);
                Assert.That(cut.FindAll(".page-help__more"), Is.Empty, "S9Systems PageHelp must not duplicate Text in ChildContent");

                SetUiCulture("vi");
                cut.Render();
                Assert.That(cut.Markup, Does.Contain("Bảng Master (330)"));

                SetUiCulture("en");
                cut.Render();
                Assert.That(cut.Markup, Does.Contain("Master Tree (330)"));
            }
        }
        finally
        {
            DeleteIfExists(s9EventsFile);
        }
    }

    /// <summary><see cref="CrashWatch"/> updates its alert banner <c>LatestSummary</c> live EN→VI→EN and on SSR VI.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task CrashWatchLatestSummaryFollowsGlobalLanguageLiveAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-i334-cw-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            CrashWatchStore.RecordIncident(tempDir, new CrashIncident
            {
                Id = "inc-i334",
                OccurredAtUtc = DateTimeOffset.UtcNow,
                OccurredAtSydney = "2026-12-21 10:00",
                ExitCode = 1,
                AutoRestarted = false,
                SummaryEn = "Unexpected exit (1)",
                SummaryVi = "Thoát bất thường (1)",
                Acknowledged = false,
            });

            var hostSettings = new Mock<IHostSettingsService>();
            hostSettings.SetupGet(s => s.SettingsFilePath).Returns(Path.Combine(tempDir, "host-settings.json"));

            await using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.AddAdministratorAuthorization();
            ctx.Services.AddSingleton(hostSettings.Object);
            ctx.Services.AddSingleton(Mock.Of<IToastService>());

            var cut = ctx.Render<CrashWatch>();
            AssertNoPageLanguageToggle(cut);
            Assert.That(cut.Find("[role='alert']").TextContent, Does.Contain("Unexpected exit (1)"));

            SetUiCulture("vi");
            cut.Render();
            Assert.That(cut.Find("[role='alert']").TextContent, Does.Contain("Thoát bất thường (1)"));

            SetUiCulture("en");
            cut.Render();
            Assert.That(cut.Find("[role='alert']").TextContent, Does.Contain("Unexpected exit (1)"));

            SetUiCulture("vi");
            var ssrVi = ctx.Render<CrashWatch>();
            Assert.That(ssrVi.Find("[role='alert']").TextContent, Does.Contain("Thoát bất thường (1)"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary><see cref="ItemTrace"/> follows global language live EN→VI→EN and on SSR VI.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ItemTraceFollowsGlobalLanguageLiveAsync()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var cut = ctx.Render<ItemTrace>();
        AssertNoPageLanguageToggle(cut);
        Assert.That(cut.Markup, Does.Contain("Item trace"));

        SetUiCulture("vi");
        cut.Render();
        Assert.That(cut.Markup, Does.Contain("Truy vết vật phẩm"));

        SetUiCulture("en");
        cut.Render();
        Assert.That(cut.Markup, Does.Contain("Item trace"));

        SetUiCulture("vi");
        var ssrVi = ctx.Render<ItemTrace>();
        Assert.That(ssrVi.Markup, Does.Contain("Truy vết vật phẩm"));
    }

    /// <summary><see cref="TeamPermissions"/> follows global language live EN→VI→EN and on SSR VI.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task TeamPermissionsFollowsGlobalLanguageLiveAsync()
    {
        await using var ctx = new BunitContext();
        var users = new InMemoryAdminUserRepository();
        var keys = new InMemoryApiKeyRepository();
        var rbac = new Mock<IAdminRbacService>();
        rbac.Setup(r => r.GetRolesAsync(default)).ReturnsAsync(
        [
            new AdminRbacRoleSummary(
                new AdminRbacRole { Id = Guid.NewGuid(), Name = AdminRoles.Administrator, IsBuiltIn = true },
                AdminPermissionRegistry.BuiltInRoleGrants[AdminRoles.Administrator],
                1),
        ]);
        rbac.Setup(r => r.GetUserRolesAsync(default)).ReturnsAsync([]);

        var auth = new Mock<AuthenticationStateProvider>();
        auth.Setup(a => a.GetAuthenticationStateAsync()).ReturnsAsync(
            new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "owner"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "Cookies"))));

        ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
        ctx.Services.AddSingleton<IAdminRbacService>(rbac.Object);
        ctx.Services.AddSingleton(auth.Object);
        ctx.Services.AddSingleton(new AdminUserManagementService(null!, users, null!, new AdminUserAvailabilityService(users, null!), Mock.Of<IModalService>(), Mock.Of<IToastService>(), null!));
        ctx.Services.AddSingleton(new ApiKeyManagementService(keys, Mock.Of<IModalService>(), Mock.Of<IToastService>(), AdminPanelSetupModeTests.CreateSetupMode(users, keys)));

        var cut = ctx.Render<TeamPermissions>();
        AssertNoPageLanguageToggle(cut);
        Assert.That(cut.Markup, Does.Contain("Members"));

        SetUiCulture("vi");
        cut.Render();
        Assert.That(cut.Markup, Does.Contain("Thành viên"));

        SetUiCulture("en");
        cut.Render();
        Assert.That(cut.Markup, Does.Contain("Members"));

        SetUiCulture("vi");
        var ssrVi = ctx.Render<TeamPermissions>();
        Assert.That(ssrVi.Markup, Does.Contain("Thành viên"));
    }

    /// <summary><see cref="EventAlerts"/> follows global language live EN→VI→EN and on SSR VI.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task EventAlertsFollowsGlobalLanguageLiveAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-i334-ea-{Guid.NewGuid():N}.json");
        try
        {
            var (provider, source, writes) = await CreatePluginServicesAsync(
                typeof(EventAlertsPlugIn),
                new EventAlertsConfiguration { FileName = file }).ConfigureAwait(false);

            await using var ctx = CreateBunitContext(provider, source, writes);
            ctx.Services.AddSingleton(Mock.Of<ILogger<EventAlerts>>());

            var cut = ctx.Render<EventAlerts>();
            cut.WaitForAssertion(() => Assert.That(cut.Find("h3").TextContent, Does.Contain("Event Alerts")), TimeSpan.FromSeconds(10));
            AssertNoPageLanguageToggle(cut);

            SetUiCulture("vi");
            cut.Render();
            Assert.That(cut.Find("h3").TextContent, Does.Contain("Thông Báo Sự Kiện"));

            SetUiCulture("en");
            cut.Render();
            Assert.That(cut.Find("h3").TextContent, Does.Contain("Event Alerts"));

            SetUiCulture("vi");
            var ssrVi = ctx.Render<EventAlerts>();
            ssrVi.WaitForAssertion(() => Assert.That(ssrVi.Find("h3").TextContent, Does.Contain("Thông Báo Sự Kiện")), TimeSpan.FromSeconds(10));
        }
        finally
        {
            DeleteIfExists(file);
        }
    }

    private static void SetUiCulture(string name)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    private static void AssertNoPageLanguageToggle(IRenderedComponent<Microsoft.AspNetCore.Components.IComponent> cut)
    {
        var buttons = cut.FindAll("button");
        Assert.That(
            buttons.Any(b => b.TextContent.Trim() is "English" or "Tiếng Việt" or "EN" or "VI" or "VN"),
            Is.False,
            "page must not render its own EN/VI language toggle button");
    }

    private static BunitContext CreateBunitContext(
        InMemoryPersistenceContextProvider provider,
        Mock<IDataSource<GameConfiguration>> source,
        PluginWriteOperations writes)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.AddAdministratorAuthorization();
        ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ctx.Services.AddSingleton(source.Object);
        ctx.Services.AddSingleton(writes);
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        return ctx;
    }

    private static async Task<(InMemoryPersistenceContextProvider Provider, Mock<IDataSource<GameConfiguration>> Source, PluginWriteOperations Writes)> CreatePluginServicesAsync(
        Type pluginType,
        object config)
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration configuration;
        using (var setup = provider.CreateNewContext())
        {
            configuration = setup.CreateNew<GameConfiguration>();
            var plugin = setup.CreateNew<PlugInConfiguration>();
            plugin.TypeId = pluginType.GUID;
            plugin.IsActive = true;
            plugin.CustomConfiguration = JsonSerializer.Serialize(config);
            configuration.PlugInConfigurations.Add(plugin);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var writes = new PluginWriteOperations(
            provider,
            source.Object,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });
        return (provider, source, writes);
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
