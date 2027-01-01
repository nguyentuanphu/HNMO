// <copyright file="WorldsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// bUnit and API tests for the Admin Panel Worlds page (<c>/worlds</c>) and <see cref="WebsiteController.GetWorldsAsync"/> (ROADMAP 15.7).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class WorldsPageTests
{
    private BunitContext _context = null!;
    private CultureInfo _previousCulture = null!;
    private WorldRegistryService _registry = null!;

    /// <summary>Sets up bUnit services and world registry.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._registry = new WorldRegistryService();
        this._registry.EnsureDefaultWorld([0]);
        var provider = new InMemoryPersistenceContextProvider();
        this._registry.RegisterWorldContextProvider("main", provider);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(Array.Empty<IManageableServer>());

        var ops = new WorldsOperations(
            this._registry,
            serverProvider.Object,
            provider,
            AdminOperationTestServices.CreateExecutor());

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton(ops);
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Restores culture and disposes bUnit context.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    /// <summary>Verifies English and Vietnamese labels, help toggle, and world table rendering.</summary>
    [Test]
    public void RendersWorldsPageInEnAndViWithHelpToggle()
    {
        var cut = this._context.Render<Worlds>();
        Assert.That(cut.Markup, Does.Contain("Configured Worlds"));
        Assert.That(cut.Markup, Does.Not.Contain("hnmo_world_1"), "No world has a database of its own.");

        Assert.That(cut.Find("details.page-help").TextContent, Does.Contain("share its players and characters"));

        Assert.That(cut.FindAll("button[title='Chuyển giao diện sang tiếng Việt']"), Is.Empty);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        cut.Render();
        Assert.That(cut.Markup, Does.Contain("Danh sách Thế giới"));
        Assert.That(cut.Find("details.page-help").TextContent, Does.Contain("dùng chung người chơi và nhân vật"));
    }

    /// <summary>A character can't be moved between worlds which share their characters; the page says so.</summary>
    /// <param name="language">The language of the page.</param>
    /// <param name="reason">A part of the reason.</param>
    /// <param name="note">A part of the note at the new world.</param>
    [TestCase("en", "already share the same characters", "the database stay the same")]
    [TestCase("vi", "dùng chung nhân vật", "cơ sở dữ liệu vẫn dùng chung")]
    public void TransferIsOffAndTheNewWorldSaysWhatItDoes(string language, string reason, string note)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var cut = this._context.Render<Worlds>();

        Assert.That(cut.Find("#worlds-transfer").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#worlds-transfer-reason").TextContent, Does.Contain(reason));
        Assert.That(cut.Find("#worlds-create").HasAttribute("disabled"), Is.False);
        Assert.That(cut.Find("#worlds-create-note").TextContent, Does.Contain(note));
    }

    /// <summary>A new world takes the rates of the chosen one; a game server of another world is refused.</summary>
    [Test]
    public void ANewWorldIsMadeOnlyWithFreeGameServers()
    {
        this._registry.UpsertWorld(new WorldDefinition { WorldId = "main", NameEn = "Main", ServerIds = [0, 1], IsDefault = true, ExperienceMultiplier = 3 });
        var cut = this._context.Render<Worlds>();
        cut.Find("#createId").Change("second");
        cut.Find("#createServers").Change("1,2");
        cut.Find("#worlds-create").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Game server 1 belongs to the world")));
        Assert.That(this._registry.GetWorlds(), Has.Count.EqualTo(1));

        cut.Find("#createServers").Change("2");
        cut.Find("#worlds-create").Click();
        cut.WaitForAssertion(() => Assert.That(this._registry.GetWorlds(), Has.Count.EqualTo(2)));
        var second = this._registry.GetWorlds().Single(w => w.WorldId == "second");
        Assert.That((second.ServerIds.Single(), second.ExperienceMultiplier), Is.EqualTo((2, 3d)));
    }

    /// <summary>The first world is there as soon as the page is opened, not only after a visit to the website.</summary>
    [Test]
    public void TheFirstWorldIsMadeByThePage()
    {
        using var context = CreateContextWithoutWorlds(AdminOperationTestServices.CreateExecutor(), out var registry);
        var cut = context.Render<Worlds>();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("tbody code").Select(c => c.TextContent), Is.EqualTo(new[] { "main" })));
        Assert.That(registry.GetWorlds().Single().ServerIds, Is.EqualTo(new[] { 0, 1 }));
    }

    /// <summary>Who may only look at the page doesn't make the first world, and isn't told that the page is closed.</summary>
    [Test]
    public void AViewerSeesThatThereIsNoWorldYet()
    {
        var viewer = new AdminActor("viewer-id", "viewer", "panel", [AdminRoles.Viewer]);
        using var context = CreateContextWithoutWorlds(AdminOperationTestServices.CreateExecutor(actor: () => viewer), out var registry);
        var cut = context.Render<Worlds>();

        cut.WaitForAssertion(() => Assert.That(cut.Find("tbody").TextContent.Trim(), Is.EqualTo("No world yet.")));
        Assert.That(registry.GetWorlds(), Is.Empty);
    }

    /// <summary>A stopped world, or one without a game server, isn't shown as open.</summary>
    [Test]
    public void OnlyARunningWorldWithServersIsShownAsOpen()
    {
        this._registry.UpsertWorld(new WorldDefinition { WorldId = "empty", NameEn = "Empty", ServerIds = [], IsRunning = true });
        this._registry.UpsertWorld(new WorldDefinition { WorldId = "stopped", NameEn = "Stopped one", ServerIds = [5], IsRunning = false });
        var cut = this._context.Render<Worlds>();

        string StateOf(string id) => cut.FindAll("tbody tr").Single(row => row.QuerySelector("code")!.TextContent == id).Children[5].TextContent.Trim();
        Assert.That((StateOf("main"), StateOf("empty"), StateOf("stopped")), Is.EqualTo(("Open now", "No game server", "Stopped")));
    }

    /// <summary>The master rate, which the game doesn't read, isn't on the page; saving keeps what the file holds.</summary>
    [Test]
    public void SavingKeepsTheValuesWhichAreNotOnThePage()
    {
        this._registry.UpsertWorld(new WorldDefinition { WorldId = "main", NameEn = "Main", ServerIds = [0], IsDefault = true, MasterExperienceMultiplier = 7, DatabaseName = "kept", TransferEnabled = true });
        var cut = this._context.Render<Worlds>();
        cut.Find("button[title='Load this world into rate editor']").Click();
        Assert.That(cut.Markup, Does.Not.Contain("Master EXP").And.Not.Contain("Database Name"));
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save Changes").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Saved world settings.")));
        var main = this._registry.GetWorlds().Single();
        Assert.That((main.MasterExperienceMultiplier, main.DatabaseName, main.TransferEnabled), Is.EqualTo((7d, "kept", true)));
    }

    /// <summary>
    /// As long as characters can't be moved, the page says so in the language of the host, the button is off, and the operation refuses.
    /// </summary>
    [Test]
    public void CharacterTransferSaysThatItIsNotAvailableYet()
    {
        var cut = this._context.Render<Worlds>();
        Assert.That(cut.Find("#worlds-transfer-reason").TextContent, Does.Contain("Not available"));
        Assert.That(cut.FindAll("button").Single(b => b.TextContent.Contains("Move a character", StringComparison.Ordinal)).HasAttribute("disabled"), Is.True);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        cut.Render();
        Assert.That(cut.Find("#worlds-transfer-reason").TextContent, Does.Contain("Chưa dùng được"));

        var operations = this._context.Services.GetRequiredService<WorldsOperations>();
        var refusalVi = Assert.ThrowsAsync<AdminOperationException>(async () => await operations.TransferCharacterOnceAsync("main", "s2", "alice", "Hero").ConfigureAwait(false));
        Assert.That(refusalVi!.Message, Does.Contain("chưa sẵn sàng"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var refusalEn = Assert.ThrowsAsync<AdminOperationException>(async () => await operations.TransferCharacterOnceAsync("main", "s2", "alice", "Hero").ConfigureAwait(false));
        Assert.That(refusalEn!.Message, Does.Contain("isn't available yet"));
    }

    /// <summary>
    /// A new world can't take over the characters of its template yet: the page says so, the choice is off, and the operation refuses.
    /// </summary>
    [Test]
    public void CopyingCharactersToANewWorldSaysThatItIsNotAvailableYet()
    {
        var cut = this._context.Render<Worlds>();
        Assert.That(cut.Find("#worlds-create-note").TextContent, Does.Contain("stay the same"));
        Assert.That(cut.FindAll("option").Any(o => o.GetAttribute("value") == nameof(WorldTemplateMode.CopiedCharacters)), Is.False);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        cut.Render();
        Assert.That(cut.Find("#worlds-create-note").TextContent, Does.Contain("vẫn dùng chung"));

        var operations = this._context.Services.GetRequiredService<WorldsOperations>();
        var refusalVi = Assert.ThrowsAsync<AdminOperationException>(async () => await operations.CreateFromTemplateAsync(
            new WorldTemplateCreateRequest { SourceWorldId = "main", NewWorldId = "s2", Mode = WorldTemplateMode.CopiedCharacters }).ConfigureAwait(false));
        Assert.That(refusalVi!.Message, Does.Contain("chưa sẵn sàng"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var refusalEn = Assert.ThrowsAsync<AdminOperationException>(async () => await operations.CreateFromTemplateAsync(
            new WorldTemplateCreateRequest { SourceWorldId = "main", NewWorldId = "s2", Mode = WorldTemplateMode.CopiedCharacters }).ConfigureAwait(false));
        Assert.That(refusalEn!.Message, Does.Contain("isn't available yet"));
    }

    /// <summary>Verifies <see cref="WebsiteController.GetWorldsAsync"/> exposes grouped world snapshots.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WebsiteControllerExposesGroupedWorldsAsync()
    {
        var serverMock = new Mock<IGameServer>();
        serverMock.SetupGet(s => s.Id).Returns(0);
        serverMock.SetupGet(s => s.CurrentConnections).Returns(7);
        serverMock.SetupGet(s => s.MaximumConnections).Returns(100);
        serverMock.SetupGet(s => s.ServerState).Returns(ServerState.Started);

        var controller = new WebsiteController(
            new Dictionary<int, IGameServer> { [0] = serverMock.Object },
            this._registry);

        var result = await controller.GetWorldsAsync().ConfigureAwait(false) as OkObjectResult;
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.StatusCode, Is.EqualTo(200));
    }

    /// <summary>Worlds only offers this program's season and auto-corrects mismatched world season labels with a host notice.</summary>
    [Test]
    public void ShowsEachWorldsSeasonAndOffersTheChoice()
    {
        this._registry.UpsertWorld(new WorldDefinition { WorldId = "nine", NameEn = "World Nine", Season = WorldSeason.Season9, ServerIds = [5] });
        this._registry.UpsertWorld(new WorldDefinition { WorldId = "arena", NameEn = "Champions Arena", Season = WorldSeason.Arena, ServerIds = [6] });
        this._registry.UpsertWorld(new WorldDefinition { WorldId = "classic", NameEn = "Classic 0.97d", Season = WorldSeason.Classic, ServerIds = [7] });

        var cut = this._context.Render<Worlds>();

        var badges = cut.FindAll(".world-season-badge").Select(b => b.TextContent.Trim()).ToList();
        Assert.That(badges, Is.All.EqualTo("S6.3"));
        Assert.That(cut.Markup, Does.Contain("Corrected 3 world season label(s)"));
        cut.Find("button[title='Load this world into rate editor']").Click();
        var options = cut.FindAll("#editSeason option").Select(o => o.TextContent.Trim()).ToList();
        Assert.That(options, Is.EqualTo(new[] { "Season 6.3" }));
    }

    /// <summary>
    /// The host writes the text the game's server choice shows for a world, in English and Vietnamese, with a hint on
    /// each field; saving keeps it with the world.
    /// </summary>
    [Test]
    public void TheServerChoiceTextIsEditedAndSaved()
    {
        var cut = this._context.Render<Worlds>();
        cut.Find("button[title='Load this world into rate editor']").Click();

        Assert.That(cut.Find("label[title^='The text the game']").TextContent.Trim(), Is.EqualTo("Server choice text (EN)"));
        cut.Find("#editServerChoiceTextEn").Change("Fresh start, friendly rates");
        cut.Find("#editServerChoiceTextVi").Change("Khởi đầu mới, tỉ lệ thân thiện");
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save Changes").Click();

        cut.WaitForAssertion(() =>
        {
            var main = this._registry.GetWorlds().Single(w => w.WorldId == "main");
            Assert.That((main.ServerChoiceTextEn, main.ServerChoiceTextVi), Is.EqualTo(("Fresh start, friendly rates", "Khởi đầu mới, tỉ lệ thân thiện")));
        });
    }

    /// <summary>
    /// Saving a world sets the rates of its own servers. The game's base rates and the servers of other worlds
    /// keep theirs (saving one world used to overwrite the base experience rate for every world).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavingAWorldChangesOnlyItsOwnServersRatesAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using (var seed = provider.CreateNewContext())
        {
            var config = seed.CreateNew<HNMO.DataModel.Configuration.GameConfiguration>();
            config.ExperienceRate = 10f;
            config.MasterExperienceRate = 4f;
            foreach (var id in new byte[] { 0, 5 })
            {
                var definition = seed.CreateNew<HNMO.DataModel.Configuration.GameServerDefinition>();
                definition.ServerID = id;
                definition.ExperienceRate = 1f;
            }

            await seed.SaveChangesAsync().ConfigureAwait(false);
        }

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(Array.Empty<IManageableServer>());
        var ops = new WorldsOperations(this._registry, serverProvider.Object, provider, AdminOperationTestServices.CreateExecutor());

        await ops.SaveWorldAsync(new WorldDefinition { WorldId = "nine", NameEn = "World Nine", Season = WorldSeason.Season9, ServerIds = [5], ExperienceMultiplier = 3.0 }).ConfigureAwait(false);

        using var check = provider.CreateNewContext();
        var savedConfig = (await check.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).Single();
        var servers = (await check.GetAsync<HNMO.DataModel.Configuration.GameServerDefinition>().ConfigureAwait(false)).ToDictionary(d => d.ServerID);
        Assert.That(savedConfig.ExperienceRate, Is.EqualTo(10f));
        Assert.That(savedConfig.MasterExperienceRate, Is.EqualTo(4f));
        Assert.That(servers[5].ExperienceRate, Is.EqualTo(3f));
        Assert.That(servers[0].ExperienceRate, Is.EqualTo(1f));
    }

    /// <summary>
    /// A character is not moved while its account is logged in: the login server refuses the reservation, and the
    /// world registry is never asked to move it.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ATransferIsRefusedWhileTheAccountIsLoggedInAsync()
    {
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(Array.Empty<IManageableServer>());
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.TryReserveAccountAsync("alice", It.IsAny<int>())).ReturnsAsync(false);
        var ops = new WorldsOperations(new WorldRegistryService { IsCharacterTransferAvailable = true }, serverProvider.Object, new InMemoryPersistenceContextProvider(), AdminOperationTestServices.CreateExecutor(), loginServer.Object);

        var refusal = Assert.ThrowsAsync<AdminOperationException>(async () => await ops.TransferCharacterOnceAsync("main", "s2", "alice", "Hero").ConfigureAwait(false));

        Assert.That(refusal!.Message, Does.Contain("logged in"));
        Assert.That(this._registry.GetTransfers(), Is.Empty);
        loginServer.Verify(l => l.ReleaseAccountReservationAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
    }

    /// <summary>
    /// Regression: Season 6 and Season 9 game servers can share numeric server IDs (e.g. 0, 1, 2).
    /// <see cref="WorldsOperations.GetWorldsAsync"/> must aggregate their online counts without throwing
    /// a duplicate-key exception, while worlds whose server IDs have no live server keep their cached count.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task GetWorldsAsync_AggregatesDuplicateServerIdsAcrossSeasons_WithoutThrowingAsync()
    {
        this._registry.UpsertWorld(new WorldDefinition { WorldId = "main", NameEn = "Main", ServerIds = [0, 1], CachedOnlinePlayers = 0 });
        this._registry.UpsertWorld(new WorldDefinition { WorldId = "unmatched", NameEn = "Unmatched", ServerIds = [99], CachedOnlinePlayers = 7 });

        var s6Server0 = new Mock<IGameServer>();
        s6Server0.SetupGet(s => s.Id).Returns(0);
        s6Server0.SetupGet(s => s.CurrentConnections).Returns(3);
        var s9Server0 = new Mock<IGameServer>();
        s9Server0.SetupGet(s => s.Id).Returns(0);
        s9Server0.SetupGet(s => s.CurrentConnections).Returns(2);
        var s6Server1 = new Mock<IGameServer>();
        s6Server1.SetupGet(s => s.Id).Returns(1);
        s6Server1.SetupGet(s => s.CurrentConnections).Returns(4);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns([s6Server0.Object, s9Server0.Object, s6Server1.Object]);
        var ops = new WorldsOperations(this._registry, serverProvider.Object, new InMemoryPersistenceContextProvider(), AdminOperationTestServices.CreateExecutor());

        var worlds = await ops.GetWorldsAsync().ConfigureAwait(false);
        var byId = worlds.ToDictionary(w => w.WorldId);

        Assert.That(byId["main"].CachedOnlinePlayers, Is.EqualTo(9));
        Assert.That(byId["unmatched"].CachedOnlinePlayers, Is.EqualTo(7), "negative control: unmatched world keeps prior cached count");
    }

    /// <summary>Verifies <see cref="Worlds"/> only offers the current program's season in #editSeason.</summary>
    [Test]
    public void WorldsModal_ContainsClassicSeasonOption()
    {
        var cut = this._context.Render<Worlds>();
        cut.Find("button[title='Load this world into rate editor']").Click();
        var editOptions = cut.FindAll("#editSeason option").Select(o => o.GetAttribute("value")).ToArray();
        Assert.That(editOptions, Is.EqualTo(new[] { nameof(WorldSeason.Season6) }));
    }

    /// <summary>
    /// Reproduces i266: requesting <c>GET /worlds</c> over the real <see cref="WebApplicationExtensions.AddAdminPanel"/>
    /// + <see cref="WebApplicationExtensions.ConfigureAdminPanel"/> pipeline must resolve <see cref="WorldsOperations"/>
    /// and prerender cleanly without HTTP 500, both with a host <see cref="IServerProvider"/> and in standalone mode.
    /// </summary>
    /// <param name="registerServerProvider">Whether the host explicitly registers <see cref="IServerProvider"/>.</param>
    /// <returns>The test task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AdminPanelHttpGetWorlds_ReturnsOkWithoutServerErrorAsync(bool registerServerProvider)
    {
        var prevDir = Directory.GetCurrentDirectory();
        var prevEmbedded = AdminPanelEnvironment.IsHostingEmbedded;
        var prevTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        var tempDir = Directory.CreateTempSubdirectory("hnmo-worlds-http-");
        try
        {
            Directory.CreateDirectory(Path.Combine(tempDir.FullName, "logs"));
            await File.WriteAllTextAsync(Path.Combine(tempDir.FullName, "appsettings.json"), "{}").ConfigureAwait(false);
            Directory.SetCurrentDirectory(tempDir.FullName);

            var users = new InMemoryAdminUserRepository();
            var persistence = new InMemoryPersistenceContextProvider();
            GameConfiguration gameConfig;
            using (var setup = persistence.CreateNewContext())
            {
                gameConfig = setup.CreateNew<GameConfiguration>();
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var migratable = new Mock<IMigratableDatabaseContextProvider>();
            migratable.Setup(m => m.RepositoryProvider).Returns(persistence.RepositoryProvider);
            migratable.Setup(m => m.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            migratable.Setup(m => m.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            migratable.Setup(m => m.ApplyAllPendingUpdatesAsync()).Returns(Task.CompletedTask);
            migratable.Setup(m => m.CreateNewContext()).Returns(() => persistence.CreateNewContext());
            migratable.Setup(m => m.CreateNewConfigurationContext()).Returns(() => persistence.CreateNewConfigurationContext());

            var configSource = new Mock<IDataSource<GameConfiguration>>();
            configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
            configSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistence.CreateNewContext());

            var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(WebApplicationExtensions).Assembly.GetName().Name,
                ContentRootPath = tempDir.FullName,
                EnvironmentName = Environments.Production,
            });
            builder.Logging.ClearProviders();
            builder.Logging.AddProvider(new ListLoggerProvider(logs));
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(tempDir.FullName, "dp-keys"),
                ["AdminPanel:Auth:RequireTwoFactor"] = "false",
            });

            builder.Services.AddSingleton<IAdminUserRepository>(users);
            builder.Services.AddSingleton<IApiKeyRepository>(new InMemoryApiKeyRepository());
            builder.Services.AddSingleton(HostAgreementTestSettings.Accepted());
            builder.Services.AddSingleton(Mock.Of<IAdminAuditRepository>());
            builder.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());
            builder.Services.AddSingleton<IConfigurationChangePublisher>(IConfigurationChangePublisher.None);
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(migratable.Object);
            builder.Services.AddSingleton(Mock.Of<IGameServerInstanceManager>());
            builder.Services.AddSingleton(Mock.Of<IConnectServerInstanceManager>());
            builder.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
            if (registerServerProvider)
            {
                var serverProvider = new Mock<IServerProvider>();
                serverProvider.SetupGet(p => p.Servers).Returns([]);
                builder.Services.AddSingleton(serverProvider.Object);
            }

            builder.AddAdminPanel();
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(configSource.Object);

            await using var app = builder.Build();
            app.ConfigureAdminPanel();
            await app.StartAsync().ConfigureAwait(false);

            AdminLoginResult signInResult;
            using (var scope = app.Services.CreateScope())
            {
                Assert.That(scope.ServiceProvider.GetService<WorldsOperations>(), Is.Not.Null);

                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
                var admin = new AdminUser { LoginName = "admin", Roles = AdminRoles.Administrator };
                var create = await userManager.CreateAsync(admin, "WorldsTest#123456").ConfigureAwait(false);
                Assert.That(create.Succeeded, Is.True);

                var loginSvc = scope.ServiceProvider.GetRequiredService<AdminLoginService>();
                signInResult = await loginSvc.CheckPasswordAsync("admin", "WorldsTest#123456", isPersistent: false).ConfigureAwait(false);
                Assert.That(signInResult.Status, Is.EqualTo(AdminLoginStatus.Succeeded));
            }

            using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = true })
            {
                BaseAddress = new Uri(app.Urls.Single()),
            };
            using (var signInRes = await client.PostAsJsonAsync(AdminAuthenticationDefaults.SignInEndpointPath, new { ticket = signInResult.Ticket }).ConfigureAwait(false))
            {
                Assert.That(signInRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            }

            using var response = await client.GetAsync("/worlds").ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"GET /worlds failed with {(int)response.StatusCode}: {body}\nLOGS:\n{string.Join("\n", logs)}");
            Assert.That(body, Does.Contain("Worlds"));
        }
        finally
        {
            Directory.SetCurrentDirectory(prevDir);
            AdminPanelEnvironment.IsHostingEmbedded = prevEmbedded;
            AdminPanelEnvironment.AreTestToolsAvailable = prevTestTools;
            try
            {
                tempDir.Delete(true);
            }
            catch (IOException)
            {
                // Ignore temp cleanup contention.
            }
        }
    }

    /// <summary>
    /// Verifies <see cref="Startup.ConfigureServices"/> / <see cref="AdminOperationsExtensions.AddAdminReadOperations"/>
    /// resolves <see cref="WorldsOperations"/> even when the host does not pre-register <see cref="IServerProvider"/>.
    /// </summary>
    [Test]
    public void StartupConfigureServices_ResolvesWorldsOperationsWithoutExplicitServerProvider()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        services.AddSingleton<IConfigurationChangePublisher>(IConfigurationChangePublisher.None);
        services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());

        new HNMO.Web.AdminPanel.Startup(config).ConfigureServices(services);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.That(scope.ServiceProvider.GetService<WorldsOperations>(), Is.Not.Null);
    }

    /// <summary>
    /// Hosts who already have worlds saved with 1x rates must immediately see live server rates
    /// (saved via /servers) on /api/website/worlds without touching /worlds.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task LegacyOneXWorldShowsLiveServerRatesSavedFromServersPageWithoutTouchingWorldsAsync()
    {
        const byte serverId = 191;
        var rateStore = GameServerRateStore.OpenDefault();
        var prevRates = rateStore.GetRates(serverId);
        try
        {
            var provider = new InMemoryPersistenceContextProvider();
            using (var seed = provider.CreateNewContext())
            {
                var gc = seed.CreateNew<GameConfiguration>();
                gc.ExperienceRate = 1.0f;
                gc.MasterExperienceRate = 1.0f;
                var sc = seed.CreateNew<GameServerConfiguration>();
                sc.MaximumPlayers = 100;
                var def = seed.CreateNew<GameServerDefinition>();
                def.ServerID = serverId;
                def.Description = "Sub 1";
                def.ExperienceRate = 1.0f;
                def.ServerConfiguration = sc;
                def.GameConfiguration = gc;
                await seed.SaveChangesAsync().ConfigureAwait(false);
            }

            var registry = new WorldRegistryService();
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = "main",
                NameEn = "World 1",
                NameVi = "Thế giới 1",
                Season = WorldSeason.Season6,
                ServerIds = [serverId],
                ExperienceMultiplier = 1.0,
                MasterExperienceMultiplier = 1.0,
                DropMultiplier = 1.0,
                ZenMultiplier = 1.0,
                IsDefault = true,
            });

            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(p => p.Servers).Returns([]);
            var serverOps = new ServerSettingsOperations(provider, serverProvider.Object, AdminOperationTestServices.CreateExecutor());
            var saved = await serverOps.SaveAsync(
                new ServerSettingsModel
                {
                    ServerId = serverId,
                    Description = "Sub 1",
                    ExperienceRate = 900.0f,
                    DropRate = 3.0f,
                    ZenRate = 1000.0f,
                    PvpEnabled = true,
                    MaximumPlayers = 100,
                },
                CancellationToken.None).ConfigureAwait(false);
            Assert.That(saved.ExperienceRate, Is.EqualTo(900.0f));

            var liveServer = CreateLiveServerWithRates(serverId, 900.0f, 900.0f);
            var controller = new WebsiteController(
                new Dictionary<int, IGameServer> { [serverId] = liveServer },
                registry);

            var ok = await controller.GetWorldsAsync().ConfigureAwait(false) as OkObjectResult;
            Assert.That(ok, Is.Not.Null);
            var json = System.Text.Json.JsonSerializer.SerializeToElement(ok!.Value, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
            var world = json.GetProperty("worlds")[0];
            Assert.That(world.GetProperty("experienceMultiplier").GetDouble(), Is.EqualTo(900.0));
            Assert.That(world.GetProperty("dropMultiplier").GetDouble(), Is.EqualTo(3.0));
            Assert.That(world.GetProperty("zenMultiplier").GetDouble(), Is.EqualTo(1000.0));
        }
        finally
        {
            rateStore.SetRates(serverId, prevRates.DropRate, prevRates.ZenRate);
        }
    }

    /// <summary>
    /// /worlds opens with live server rates, and saving only a name or opening date never overwrites any rate.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SavingOnlyNameOnWorldsPreservesLiveRatesAsync()
    {
        const byte s0 = 192;
        const byte s1 = 193;
        var rateStore = GameServerRateStore.OpenDefault();
        var prev0 = rateStore.GetRates(s0);
        var prev1 = rateStore.GetRates(s1);
        try
        {
            var provider = new InMemoryPersistenceContextProvider();
            using (var seed = provider.CreateNewContext())
            {
                var gc = seed.CreateNew<GameConfiguration>();
                foreach (var (id, exp) in new[] { (s0, 100.0f), (s1, 900.0f) })
                {
                    var def = seed.CreateNew<GameServerDefinition>();
                    def.ServerID = id;
                    def.ExperienceRate = exp;
                    def.GameConfiguration = gc;
                }

                await seed.SaveChangesAsync().ConfigureAwait(false);
            }

            rateStore.SetRates(s0, 2.0f, 500.0f);
            rateStore.SetRates(s1, 3.0f, 1000.0f);

            var registry = new WorldRegistryService();
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = "main",
                NameEn = "Old Name",
                NameVi = "Tên cũ",
                Season = WorldSeason.Season6,
                ServerIds = [s0, s1],
                ExperienceMultiplier = 1.0,
                DropMultiplier = 1.0,
                ZenMultiplier = 1.0,
                IsDefault = true,
            });

            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(p => p.Servers).Returns([]);
            var ops = new WorldsOperations(registry, serverProvider.Object, provider, AdminOperationTestServices.CreateExecutor());

            var loaded = await ops.GetWorldsAsync().ConfigureAwait(false);
            var world = loaded.Single(w => w.WorldId == "main");
            Assert.That(world.ExperienceMultiplier, Is.EqualTo(100.0));
            Assert.That(world.LiveExperienceMax, Is.EqualTo(900.0));
            Assert.That(world.DropMultiplier, Is.EqualTo(2.0));
            Assert.That(world.LiveDropMax, Is.EqualTo(3.0));
            Assert.That(world.ZenMultiplier, Is.EqualTo(500.0));
            Assert.That(world.LiveZenMax, Is.EqualTo(1000.0));

            // Save only a name change via bUnit UI.
            using var ctx = new BunitContext();
            ctx.AddAdministratorAuthorization();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.Services.AddSingleton(ops);
            ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var cut = ctx.Render<Worlds>();
            cut.WaitForState(() => cut.Markup.Contains("100x to 900x", StringComparison.Ordinal), TimeSpan.FromSeconds(5));
            cut.Find("button[title='Load this world into rate editor']").Click();
            cut.Find("input.form-control").Change("Renamed World");
            cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save Changes").Click();

            cut.WaitForAssertion(() =>
            {
                var updated = registry.GetWorlds().Single(w => w.WorldId == "main");
                Assert.That(updated.NameEn, Is.EqualTo("Renamed World"));
            });

            using var check = provider.CreateNewContext();
            var defs = (await check.GetAsync<GameServerDefinition>().ConfigureAwait(false)).ToDictionary(d => d.ServerID);
            Assert.That(defs[s0].ExperienceRate, Is.EqualTo(100.0f));
            Assert.That(defs[s1].ExperienceRate, Is.EqualTo(900.0f));
            Assert.That(rateStore.GetRates(s0), Is.EqualTo((2.0f, 500.0f)));
            Assert.That(rateStore.GetRates(s1), Is.EqualTo((3.0f, 1000.0f)));

            // Explicitly editing EXP to 100 (even though it equals min) unifies all servers in the world.
            cut.Find("button[title='Load this world into rate editor']").Click();
            cut.Find("input.edit-exp-input").Change("100");
            cut.FindAll("button").Single(b => b.TextContent.Trim() == "Save Changes").Click();

            cut.WaitForAssertion(() =>
            {
                Assert.That(cut.Markup, Does.Contain("EXP 100x"));
                Assert.That(cut.Markup, Does.Not.Contain("100x to 900x"));
            });

            using var checkUnified = provider.CreateNewContext();
            var unifiedDefs = (await checkUnified.GetAsync<GameServerDefinition>().ConfigureAwait(false)).ToDictionary(d => d.ServerID);
            Assert.That(unifiedDefs[s0].ExperienceRate, Is.EqualTo(100.0f));
            Assert.That(unifiedDefs[s1].ExperienceRate, Is.EqualTo(100.0f));
            Assert.That(rateStore.GetRates(s0), Is.EqualTo((2.0f, 500.0f)));
            Assert.That(rateStore.GetRates(s1), Is.EqualTo((3.0f, 1000.0f)));
        }
        finally
        {
            rateStore.SetRates(s0, prev0.DropRate, prev0.ZenRate);
            rateStore.SetRates(s1, prev1.DropRate, prev1.ZenRate);
        }
    }

    /// <summary>
    /// Servers with differing rates expose min/max ranges on <see cref="WebsiteController.GetWorldsAsync"/>,
    /// and all four realms (s6, s9, arena, classic) report their own live server rates.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task WorldsSnapshotReportsRangesAndAllFourRealmsLiveRatesAsync()
    {
        byte[] ids = [194, 195, 196, 197, 198];
        var rateStore = GameServerRateStore.OpenDefault();
        var prev = ids.ToDictionary(id => id, id => rateStore.GetRates(id));
        try
        {
            rateStore.SetRates(194, 2.0f, 500.0f);
            rateStore.SetRates(195, 3.0f, 1000.0f);
            rateStore.SetRates(196, 4.0f, 200.0f);
            rateStore.SetRates(197, 5.0f, 300.0f);
            rateStore.SetRates(198, 1.5f, 50.0f);

            var registry = new WorldRegistryService();
            registry.UpsertWorld(new WorldDefinition { WorldId = "s6-w", NameEn = "S6", Season = WorldSeason.Season6, ServerIds = [194, 195], ExperienceMultiplier = 1.0, IsDefault = true });
            registry.UpsertWorld(new WorldDefinition { WorldId = "s9-w", NameEn = "S9", Season = WorldSeason.Season9, ServerIds = [196], ExperienceMultiplier = 1.0 });
            registry.UpsertWorld(new WorldDefinition { WorldId = "arena-w", NameEn = "Arena", Season = WorldSeason.Arena, ServerIds = [197], ExperienceMultiplier = 1.0 });
            registry.UpsertWorld(new WorldDefinition { WorldId = "classic-w", NameEn = "Classic", Season = WorldSeason.Classic, ServerIds = [198], ExperienceMultiplier = 1.0 });

            var servers = new Dictionary<int, IGameServer>
            {
                [194] = CreateLiveServerWithRates(194, 100.0f, 100.0f),
                [195] = CreateLiveServerWithRates(195, 900.0f, 900.0f),
                [196] = CreateLiveServerWithRates(196, 50.0f, 25.0f),
                [197] = CreateLiveServerWithRates(197, 200.0f, 200.0f),
                [198] = CreateLiveServerWithRates(198, 5.0f, 5.0f),
            };

            var settings = new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            };
            var settingsService = new Mock<IHostSettingsService>();
            settingsService.Setup(s => s.Load()).Returns(settings);

            var controller = new WebsiteController(servers, registry, hostSettingsService: settingsService.Object);
            var ok = await controller.GetWorldsAsync().ConfigureAwait(false) as OkObjectResult;
            Assert.That(ok, Is.Not.Null);
            var worlds = System.Text.Json.JsonSerializer.SerializeToElement(ok!.Value, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase })
                .GetProperty("worlds")
                .EnumerateArray()
                .ToDictionary(w => w.GetProperty("season").GetString()!);

            Assert.That(worlds.Keys, Is.EquivalentTo(new[] { "s6", "s9", "arena", "classic" }));
            Assert.That(worlds["s6"].GetProperty("experienceMultiplier").GetDouble(), Is.EqualTo(100.0));
            Assert.That(worlds["s6"].GetProperty("experienceMultiplierMax").GetDouble(), Is.EqualTo(900.0));
            Assert.That(worlds["s6"].GetProperty("dropMultiplier").GetDouble(), Is.EqualTo(2.0));
            Assert.That(worlds["s6"].GetProperty("dropMultiplierMax").GetDouble(), Is.EqualTo(3.0));
            Assert.That(worlds["s6"].GetProperty("zenMultiplier").GetDouble(), Is.EqualTo(500.0));
            Assert.That(worlds["s6"].GetProperty("zenMultiplierMax").GetDouble(), Is.EqualTo(1000.0));
            Assert.That(worlds["s9"].GetProperty("experienceMultiplier").GetDouble(), Is.EqualTo(50.0));
            Assert.That(worlds["arena"].GetProperty("experienceMultiplier").GetDouble(), Is.EqualTo(200.0));
            Assert.That(worlds["classic"].GetProperty("experienceMultiplier").GetDouble(), Is.EqualTo(5.0));
        }
        finally
        {
            foreach (var id in ids)
            {
                rateStore.SetRates(id, prev[id].DropRate, prev[id].ZenRate);
            }
        }
    }

    private static IGameServer CreateLiveServerWithRates(byte serverId, float expRate, float masterExpRate)
    {
        var context = new Mock<IGameServerContext>();
        context.SetupGet(c => c.Id).Returns(serverId);
        context.SetupGet(c => c.ExperienceRate).Returns(expRate);
        context.SetupGet(c => c.MasterExperienceRate).Returns(masterExpRate);

        var server = new Mock<IGameServer>();
        server.SetupGet(s => s.Id).Returns(serverId);
        server.SetupGet(s => s.MaximumConnections).Returns(100);
        server.SetupGet(s => s.ServerState).Returns(ServerState.Started);
        server.As<IGameServerContextProvider>().SetupGet(p => p.Context).Returns(context.Object);
        return server.Object;
    }

    /// <summary>
    /// Saving rates, PvP, description, max players, and VIP-only on /servers or /worlds
    /// updates a real running <see cref="HNMO.GameServer.GameServer"/> immediately without a restart.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SavingOnServersAndWorldsUpdatesRealRunningGameServerWithoutRestartAsync()
    {
        const byte serverId = 199;
        var rateStore = GameServerRateStore.OpenDefault();
        var prev = rateStore.GetRates(serverId);
        try
        {
            var mediator = new ConfigurationChangeMediator();
            var publisher = new Mock<IConfigurationChangePublisher>();
            publisher
                .Setup(p => p.ConfigurationChangedAsync(It.IsAny<Type>(), It.IsAny<Guid>(), It.IsAny<object>()))
                .Returns<Type, Guid, object>((t, id, cfg) => mediator.HandleConfigurationChangedAsync(t, id, cfg).AsTask());

            var persistence = new InMemoryPersistenceContextProvider(publisher.Object);
            HNMO.DataModel.Configuration.GameServerDefinition serverDef;
            using (var seed = persistence.CreateNewContext())
            {
                var gc = seed.CreateNew<GameConfiguration>();
                gc.ExperienceRate = 1.0f;
                gc.MasterExperienceRate = 1.0f;
                var map = seed.CreateNew<GameMapDefinition>();
                map.Number = 0;
                map.Name = "Lorencia";
                map.TerrainData = new byte[ushort.MaxValue + 3];
                gc.Maps.Add(map);

                var vipAttr = seed.CreateNew<HNMO.AttributeSystem.AttributeDefinition>();
                vipAttr.Id = HNMO.GameLogic.Attributes.Stats.IsVip.Id;
                vipAttr.Designation = "IsVip";
                gc.Attributes.Add(vipAttr);

                var sc = seed.CreateNew<GameServerConfiguration>();
                sc.MaximumPlayers = 100;
                sc.Maps.Add(map);

                serverDef = seed.CreateNew<GameServerDefinition>();
                serverDef.ServerID = serverId;
                serverDef.Description = "Sub 1";
                serverDef.ExperienceRate = 1.0f;
                serverDef.PvpEnabled = true;
                serverDef.ServerConfiguration = sc;
                serverDef.GameConfiguration = gc;
                await seed.SaveChangesAsync().ConfigureAwait(false);
            }

            await using var gameServer = new HNMO.GameServer.GameServer(
                serverDef,
                Mock.Of<IGuildServer>(),
                Mock.Of<IEventPublisher>(),
                Mock.Of<ILoginServer>(),
                persistence,
                Mock.Of<IFriendServer>(),
                NullLoggerFactory.Instance,
                new PlugInManager([], NullLoggerFactory.Instance, null, null),
                mediator);

            Assert.That(gameServer.Context.ExperienceRate, Is.EqualTo(1.0f));
            Assert.That(gameServer.Context.MasterExperienceRate, Is.EqualTo(1.0f));
            Assert.That(gameServer.Description, Is.EqualTo("Sub 1"));
            Assert.That(gameServer.Context.PvpEnabled, Is.True);
            Assert.That(GameServerRateStore.IsVipOnly(gameServer.Context), Is.False);
            Assert.That(gameServer.MaximumConnections, Is.EqualTo(100));

            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(p => p.Servers).Returns([gameServer]);

            var serverOps = new ServerSettingsOperations(persistence, serverProvider.Object, AdminOperationTestServices.CreateExecutor());
            await serverOps.SaveAsync(
                new ServerSettingsModel
                {
                    ServerId = serverId,
                    Description = "Sub 1 Live",
                    VipOnly = true,
                    ExperienceRate = 900.0f,
                    DropRate = 3.0f,
                    ZenRate = 1000.0f,
                    PvpEnabled = false,
                    MaximumPlayers = 250,
                },
                CancellationToken.None).ConfigureAwait(false);

            Assert.That(gameServer.Context.ExperienceRate, Is.EqualTo(900.0f));
            Assert.That(gameServer.Context.MasterExperienceRate, Is.EqualTo(900.0f));
            Assert.That(gameServer.Description, Is.EqualTo("Sub 1 Live"));
            Assert.That(gameServer.Context.PvpEnabled, Is.False);
            Assert.That(GameServerRateStore.IsVipOnly(gameServer.Context), Is.True);
            Assert.That(gameServer.MaximumConnections, Is.EqualTo(250));
            Assert.That(rateStore.GetRates(serverId), Is.EqualTo((3.0f, 1000.0f)));

            var registry = new WorldRegistryService();
            registry.UpsertWorld(new WorldDefinition
            {
                WorldId = "main",
                NameEn = "World 1",
                Season = WorldSeason.Season6,
                ServerIds = [serverId],
                ExperienceMultiplier = 900.0,
                DropMultiplier = 3.0,
                ZenMultiplier = 1000.0,
                IsDefault = true,
            });
            var worldsOps = new WorldsOperations(registry, serverProvider.Object, persistence, AdminOperationTestServices.CreateExecutor());
            await worldsOps.SaveWorldAsync(
                new WorldDefinition
                {
                    WorldId = "main",
                    NameEn = "World 1",
                    Season = WorldSeason.Season6,
                    ServerIds = [serverId],
                    ExperienceMultiplier = 500.0,
                    DropMultiplier = 3.0,
                    ZenMultiplier = 1000.0,
                    IsDefault = true,
                },
                CancellationToken.None).ConfigureAwait(false);

            Assert.That(gameServer.Context.ExperienceRate, Is.EqualTo(500.0f));
            Assert.That(gameServer.Context.MasterExperienceRate, Is.EqualTo(500.0f));
            Assert.That(rateStore.GetRates(serverId), Is.EqualTo((3.0f, 1000.0f)));
        }
        finally
        {
            rateStore.SetRates(serverId, prev.DropRate, prev.ZenRate);
        }
    }

    private static BunitContext CreateContextWithoutWorlds(AdminOperationExecutor executor, out WorldRegistryService registry)
    {
        registry = new WorldRegistryService();
        var servers = new[] { 1, 0 }.Select(id =>
        {
            var server = new Mock<IGameServer>();
            server.SetupGet(s => s.Id).Returns(id);
            return (IManageableServer)server.Object;
        }).ToArray();
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns(servers);
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton(new WorldsOperations(registry, serverProvider.Object, new InMemoryPersistenceContextProvider(), executor));
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        return context;
    }

    private sealed class ListLoggerProvider(System.Collections.Concurrent.ConcurrentQueue<string> logs) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new ListLogger(categoryName, logs);

        public void Dispose()
        {
        }

        private sealed class ListLogger(string category, System.Collections.Concurrent.ConcurrentQueue<string> logs) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
                => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                logs.Enqueue($"[{logLevel}] {category}: {formatter(state, exception)} {exception}");
            }
        }
    }
}
