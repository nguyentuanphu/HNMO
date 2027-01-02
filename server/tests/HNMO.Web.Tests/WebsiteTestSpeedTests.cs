// <copyright file="WebsiteTestSpeedTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Web API and TestToolsService coverage for i230: test-mode-only speed (<c>x2..x100</c>) and fast click-to-move,
/// host-only enforcement, audit logging, and real-account exclusion.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class WebsiteTestSpeedTests
{
    private bool _previousTestTools;

    [SetUp]
    public void SetUp()
    {
        this._previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        TestModeSpeedController.Default.ClearForTests();
        TestModeSpeedController.Default.ConfigureTestMode(false);
        AdminPanelEnvironment.AreTestToolsAvailable = false;
    }

    [TearDown]
    public void TearDown()
    {
        AdminPanelEnvironment.AreTestToolsAvailable = this._previousTestTools;
        TestModeSpeedController.Default.ClearForTests();
        TestModeSpeedController.Default.ConfigureTestMode(false);
    }

    [Test]
    public async Task ControllerRefusesWithoutTestModeAndFromAnotherComputerAsync()
    {
        using var service = new TestToolsService(new InMemoryPersistenceContextProvider());
        Assert.Catch<InvalidOperationException>(() => service.SetTestSpeed(10, true, isHostCaller: true));

        var player = CreatePlayer("test0", isOnHostComputer: true);
        var request = new TestSpeedUpdateRequest(10, true, "test0");
        Assert.That(StatusOf(await CreateController(IPAddress.Loopback, player).UpdateAsync(request).ConfigureAwait(false)), Is.EqualTo(StatusCodes.Status403Forbidden));

        TurnTestModeOn();
        var remote = CreateController(IPAddress.Parse("198.51.100.44"), player);
        Assert.That(StatusOf(await remote.GetStatusAsync("test0").ConfigureAwait(false)), Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(StatusOf(await remote.UpdateAsync(request).ConfigureAwait(false)), Is.EqualTo(StatusCodes.Status403Forbidden));

        // Forwarded by the public website, which runs on this computer.
        var website = CreateController(IPAddress.Loopback, player);
        website.Request.Headers[WebsitePrefixMiddleware.HeaderName] = "/admin";
        Assert.That(StatusOf(await website.GetStatusAsync("test0").ConfigureAwait(false)), Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(StatusOf(await website.UpdateAsync(request).ConfigureAwait(false)), Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(TestModeSpeedController.Default.GetSnapshot().SpeedMultiplier, Is.EqualTo(1));
    }

    /// <summary>
    /// The web client reaches the address in Test mode, whose data is in memory and which has no website keys. A server
    /// with real data refuses the same request.
    /// </summary>
    /// <param name="isDemo">Whether the server runs in Test mode.</param>
    /// <param name="expected">The expected answer.</param>
    [TestCase(true, HttpStatusCode.OK)]
    [TestCase(false, HttpStatusCode.Unauthorized)]
    public async Task OnlyTestModeAnswersWithoutAKeyAsync(bool isDemo, HttpStatusCode expected)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(Path.GetTempPath(), "hnmo-test-speed-test-keys"),
        });
        builder.Services.AddSingleton(new AdminAuditSettings { IsDemo = isDemo });
        builder.Services.AddSingleton(Mock.Of<IModalService>());
        builder.Services.AddSingleton(Mock.Of<IToastService>());
        builder.Services.AddAdminPanelAuth(builder.Configuration);
        builder.Services.AddControllers().AddApplicationPart(typeof(WebsiteTestSpeedController).Assembly);
        await using var app = builder.Build();
        app.UseRouting();
        app.UseAdminPanelAuth();
        app.MapControllers().RequireAuthorization();
        await app.StartAsync().ConfigureAwait(false);
        if (isDemo)
        {
            TurnTestModeOn();
        }

        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.Single()) };
        http.DefaultRequestHeaders.Add("X-Api-Key", string.Empty); // what the web server sends while it has no key
        using var response = await http.GetAsync("api/website/test-speed?login=test0").ConfigureAwait(false);
        Assert.That(response.StatusCode, Is.EqualTo(expected));
    }

    /// <summary>The login name in the request is a claim: the account must be playing here, on the host computer.</summary>
    [Test]
    public async Task ALoginNameAloneChangesNothingAsync()
    {
        TurnTestModeOn();
        var remoteTester = CreatePlayer("test1", isOnHostComputer: false);
        var realPlayer = CreatePlayer("alice", isOnHostComputer: true);
        var controller = CreateController(IPAddress.Loopback, remoteTester, realPlayer);
        foreach (var login in new[] { "test0", "test1", "alice", null })
        {
            var result = await controller.UpdateAsync(new TestSpeedUpdateRequest(25, true, login)).ConfigureAwait(false);
            Assert.That(StatusOf(result), Is.EqualTo(StatusCodes.Status403Forbidden), login ?? "(none)");
            var status = await controller.GetStatusAsync(login).ConfigureAwait(false) as OkObjectResult;
            Assert.That(status?.Value?.ToString(), Does.Contain("eligible = False").And.Contain("speedMultiplier = 1"), login ?? "(none)");
        }

        Assert.That(TestModeSpeedController.Default.GetSnapshot().SpeedMultiplier, Is.EqualTo(1));
        Assert.That(TestModeSpeedController.Default.GetSnapshot().FastClickToMove, Is.False);
    }

    [Test]
    public async Task TheHostsTestPlayerChangesTheSpeedAsync()
    {
        TurnTestModeOn();
        var controller = CreateController(IPAddress.Loopback, CreatePlayer("test0", isOnHostComputer: true));

        Assert.That(await controller.UpdateAsync(new TestSpeedUpdateRequest(101, false, "test0")).ConfigureAwait(false), Is.InstanceOf<BadRequestObjectResult>());
        var changed = await controller.UpdateAsync(new TestSpeedUpdateRequest(40, true, "test0")).ConfigureAwait(false) as OkObjectResult;
        Assert.That(changed?.Value?.ToString(), Does.Contain("eligible = True").And.Contain("speedMultiplier = 40"));

        var entries = TestModeSpeedController.Default.GetAuditEntries().Count;
        var status = await controller.GetStatusAsync("test0").ConfigureAwait(false) as OkObjectResult;
        Assert.That(status?.Value?.ToString(), Does.Contain("eligible = True").And.Contain("chosenMultiplier = 40"));
        Assert.That(TestModeSpeedController.Default.GetAuditEntries(), Has.Count.EqualTo(entries), "reading is no use");
    }

    /// <summary>The host can turn the speed off even when the test bots are switched off by the feature policy.</summary>
    [Test]
    public void TheHostCanAlwaysTurnItOff()
    {
        TurnTestModeOn();
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(It.IsAny<string>())).Returns(false);
        using var service = new TestToolsService(new InMemoryPersistenceContextProvider(), featureGate: gate.Object);
        Assert.That(service.SetTestSpeed(40, true, isHostCaller: true).SpeedMultiplier, Is.EqualTo(40));
        Assert.That(service.ResetTestSpeed(isHostCaller: true).SpeedMultiplier, Is.EqualTo(1));
        Assert.Catch<InvalidOperationException>(() => service.SetTestSpeed(40, true, isHostCaller: false));
    }

    /// <summary>Only the host's own browser is sent into the game with a good code, and only in Test mode.</summary>
    /// <param name="testMode">Whether the server runs in Test mode.</param>
    /// <param name="remoteAddress">The address of the browser.</param>
    /// <param name="host">The host name in the request.</param>
    /// <param name="header">A header of a proxy or a browser.</param>
    /// <param name="value">Its value.</param>
    /// <param name="sent">Whether the browser is sent into the game.</param>
    [TestCase(true, "127.0.0.1", "127.0.0.1", null, null, true)]
    [TestCase(true, "127.0.0.1", "127.0.0.1", "Sec-Fetch-Site", "same-origin", true)]
    [TestCase(true, "127.0.0.1", "127.0.0.1", "Sec-Fetch-Site", "cross-site", false)]
    [TestCase(true, "127.0.0.1", "127.0.0.1", "X-Forwarded-For", "198.51.100.44", false)]
    [TestCase(true, "127.0.0.1", "play.example.test", null, null, false)]
    [TestCase(true, "198.51.100.44", "127.0.0.1", null, null, false)]
    [TestCase(false, "127.0.0.1", "127.0.0.1", null, null, false)]
    public async Task TheTestToolsPageOpensTheGameAsTheHostAsync(bool testMode, string remoteAddress, string host, string? header, string? value, bool sent)
    {
        var secret = new string('b', 64);
        var (previousSecret, previousPort) = (Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName), Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName));
        try
        {
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, secret);
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, "18080");
            AdminPanelEnvironment.AreTestToolsAvailable = testMode;
            await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
            var http = new DefaultHttpContext { RequestServices = services };
            http.Connection.RemoteIpAddress = IPAddress.Parse(remoteAddress);
            http.Request.Host = new HostString(host, 8095);
            if (header is not null)
            {
                http.Request.Headers[header] = value;
            }

            await HostSetupEndpoints.PlayAsHost(http).ExecuteAsync(http).ConfigureAwait(false);
            Assert.That(http.Response.StatusCode, Is.EqualTo(sent ? StatusCodes.Status302Found : StatusCodes.Status403Forbidden));
            var address = http.Response.Headers.Location.ToString();
            Assert.That(address, Does.Not.Contain(secret));
            var start = $"http://127.0.0.1:18080{HostPlayerLink.Path}?code=";
            Assert.That(address, sent ? Does.StartWith(start) : Is.Empty);
            Assert.That(!sent || HostPlayerLink.TryUseCode(address[start.Length..], secret, DateTimeOffset.UtcNow), Is.True);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, previousSecret);
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, previousPort);
        }
    }

    /// <summary>The button for the Dev/QA panel leads to the port of the web game, not to the one of the admin panel.</summary>
    [Test]
    public void TheDevQaButtonLeadsToTheWebGame()
    {
        var previousPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        try
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, "18080");
            Assert.That(HNMO.Web.AdminPanel.Pages.TestTools.DevQaGameUrl("127.0.0.1"), Is.EqualTo("http://127.0.0.1:18080/index.html?devqa=1"));
            Assert.That(HNMO.Web.AdminPanel.Pages.TestTools.DevQaGameUrl(null), Is.EqualTo("http://localhost:18080/index.html?devqa=1"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, previousPort);
        }
    }

    private static int? StatusOf(IActionResult result) => (result as ObjectResult)?.StatusCode;

    private static void TurnTestModeOn()
    {
        AdminPanelEnvironment.AreTestToolsAvailable = true;
        TestModeSpeedController.Default.ConfigureTestMode(true);
    }

    private static Player CreatePlayer(string loginName, bool isOnHostComputer)
    {
        var context = new Mock<IGameContext>();
        context.Setup(c => c.PersistenceContextProvider).Returns(new InMemoryPersistenceContextProvider());
        context.Setup(c => c.Configuration).Returns(new HNMO.DataModel.Configuration.GameConfiguration());
        context.Setup(c => c.PlugInManager).Returns(new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        context.Setup(c => c.LoggerFactory).Returns(NullLoggerFactory.Instance);
        return new HostTestPlayer(context.Object, isOnHostComputer) { Account = new Account { LoginName = loginName } };
    }

    private static WebsiteTestSpeedController CreateController(IPAddress remoteIp, params Player[] players)
    {
        var context = new Mock<IGameServerContext>();
        context.Setup(c => c.GetPlayersAsync()).Returns(() => ValueTask.FromResult<IList<Player>>(players.ToList()));
        var server = new Mock<IManageableServer>();
        server.As<IGameServerContextProvider>().Setup(s => s.Context).Returns(context.Object);
        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns([server.Object]);
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = remoteIp;
        http.Request.Host = new HostString("localhost", 8095);
        http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "host")], "TestAuth"));
        return new WebsiteTestSpeedController(NullLogger<WebsiteTestSpeedController>.Instance, servers.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }

    private sealed class HostTestPlayer(IGameContext gameContext, bool isOnHostComputer) : Player(gameContext), IHasHostComputerOrigin
    {
        public bool IsOnHostComputer { get; } = isOnHostComputer;

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new Mock<ICustomPlugInContainer<IViewPlugIn>>().Object;
    }
}
