// <copyright file="GlobalLanguageSwitchRenderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Localization;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Verifies global EN/VI language resolution (initial EN, <c>?lang=vi</c> SSR query provider,
/// live culture switching without reload, and absence of page-level toggle buttons) across
/// updated admin pages and all four realms (i334).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class GlobalLanguageSwitchRenderTests
{
    private CultureInfo _previousCulture = null!;

    /// <summary>Saves the current UI culture and resets to English.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the original UI culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    /// <summary>SSR requests with <c>?lang=vi</c> or <c>?lang=en</c> resolve the matching UI culture; unsupported values fall through.</summary>
    /// <param name="query">Query string to evaluate.</param>
    /// <param name="expectedCulture">Expected UI culture name, or <see langword="null"/> when falling through.</param>
    /// <returns>The async task.</returns>
    [TestCase("?lang=vi", "vi")]
    [TestCase("?lang=en", "en")]
    [TestCase("?lang=VI", "vi")]
    [TestCase("?lang=fr", null)]
    [TestCase("", null)]
    public async Task RequestLocalizationHonorsLangQueryStringAsync(string query, string? expectedCulture)
    {
        var options = new RequestLocalizationOptions();
        WebApplicationExtensions.ConfigureRequestLocalization(options);

        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString(query);

        var provider = options.RequestCultureProviders[1];
        var result = await provider.DetermineProviderCultureResult(http).ConfigureAwait(false);
        if (expectedCulture is null)
        {
            Assert.That(result, Is.Null);
        }
        else
        {
            Assert.That(result?.UICultures.Select(u => u.Value), Is.EqualTo(new[] { expectedCulture }));
        }
    }

    /// <summary>
    /// <see cref="AntiCheat"/> renders EN initially, switches live to VI and back to EN without reload,
    /// renders VI directly on SSR culture, and exposes no page-level language switch buttons.
    /// </summary>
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

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            cut.Render();
            Assert.That(cut.Find("h3").TextContent, Does.Contain("Kiểm Soát Chống Gian Lận"));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            cut.Render();
            Assert.That(cut.Find("h3").TextContent, Does.Contain("Anti-Cheat Authority"));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var ssrVi = ctx.Render<AntiCheat>();
            ssrVi.WaitForAssertion(() => Assert.That(ssrVi.Find("h3").TextContent, Does.Contain("Kiểm Soát Chống Gian Lận")), TimeSpan.FromSeconds(10));
        }
        finally
        {
            DeleteIfExists(file);
        }
    }

    /// <summary><see cref="RateTuning"/> renders EN, switches live to VI, renders VI on SSR, and has no page-level language switch.</summary>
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

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        cut.Render();
        Assert.That(cut.Find("h3").TextContent, Does.Contain("Cân Chỉnh Tỉ Lệ Ngọc"));

        var ssrVi = ctx.Render<RateTuning>();
        ssrVi.WaitForAssertion(() => Assert.That(ssrVi.Find("h3").TextContent, Does.Contain("Cân Chỉnh Tỉ Lệ Ngọc")), TimeSpan.FromSeconds(10));
    }

    /// <summary><see cref="Worlds"/> renders all 4 realms in EN and switches live to VI without reload.</summary>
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

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        cut.Render();
        Assert.That(cut.Find("h3").TextContent, Does.Contain("Quản lý Thế giới"));
        Assert.That(cut.Markup, Does.Contain("Mùa 9").And.Contain("Đấu Trường").And.Contain("Cổ Điển"));
    }

    /// <summary><see cref="S6Events"/> renders EN, switches live to VI, renders VI on SSR, and has no page-level language switch.</summary>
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

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            cut.Render();
            Assert.That(cut.Find("h3").TextContent, Does.Contain("Sự Kiện & Đổi Thưởng Season 6"));

            var ssrVi = ctx.Render<S6Events>();
            ssrVi.WaitForAssertion(() => Assert.That(ssrVi.Find("h3").TextContent, Does.Contain("Sự Kiện & Đổi Thưởng Season 6")), TimeSpan.FromSeconds(10));
        }
        finally
        {
            DeleteIfExists(file);
        }
    }

    /// <summary><see cref="S9Events"/> and <see cref="S9Systems"/> switch live between EN and VI without page-level toggles.</summary>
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
                cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Global Controls")), TimeSpan.FromSeconds(10));
                AssertNoPageLanguageToggle(cut);

                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
                cut.Render();
                Assert.That(cut.Markup, Does.Contain("Điều Khiển Chung"));
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var (sysProvider, sysSource, sysWrites) = await CreatePluginServicesAsync(
                typeof(SeasonNineSystemsPlugIn),
                new SeasonNineSystemsConfiguration()).ConfigureAwait(false);
            await using (var ctx = CreateBunitContext(sysProvider, sysSource, sysWrites))
            {
                ctx.Services.AddSingleton(Mock.Of<ILogger<S9Systems>>());
                var cut = ctx.Render<S9Systems>();
                cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Master Tree (330)")), TimeSpan.FromSeconds(10));
                AssertNoPageLanguageToggle(cut);

                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
                cut.Render();
                Assert.That(cut.Markup, Does.Contain("Bảng Master (330)"));
            }
        }
        finally
        {
            DeleteIfExists(s9EventsFile);
        }
    }

    private static void AssertNoPageLanguageToggle(IRenderedComponent<Microsoft.AspNetCore.Components.IComponent> cut)
    {
        var buttons = cut.FindAll("button");
        Assert.That(
            buttons.Any(b => b.TextContent.Trim() is "English" or "Tiếng Việt" or "EN" or "VI"),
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
