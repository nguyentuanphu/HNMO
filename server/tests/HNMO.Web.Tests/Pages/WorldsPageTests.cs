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
