// <copyright file="DaprEdgeShieldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Dapr.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.CentralServer.Host;
using HNMO.Dapr.Common;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.ServerClients;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Swashbuckle.AspNetCore.Swagger;

/// <summary>
/// Regression tests for Dapr service Swagger gating, internal <c>dapr-api-token</c> enforcement on
/// <see cref="ManageableServerController"/> and CentralServer controllers, and shipped <c>DetailedErrors</c> flags.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DaprEdgeShieldTests
{
    /// <summary>
    /// Verifies that <see cref="DaprService"/> does not register Swagger in Production,
    /// <see cref="ManageableServerController"/> fails closed without a valid <c>dapr-api-token</c>,
    /// and shipped <c>appsettings.json</c> files set <c>DetailedErrors</c> to <c>false</c>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DaprService_ProductionDisablesSwaggerAndGuardsManageableServerControllerAndAppsettingsDisableDetailedErrorsAsync()
    {
        var serverRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src"));
        foreach (var rel in new[] { Path.Combine("Startup", "appsettings.json"), Path.Combine("Dapr", "AdminPanel.Host", "appsettings.json") })
        {
            var full = Path.Combine(serverRoot, rel);
            Assert.That(File.Exists(full), Is.True, full);
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(full).ConfigureAwait(false));
            Assert.That(doc.RootElement.GetProperty("DetailedErrors").GetBoolean(), Is.False, $"{rel} must disable DetailedErrors.");
        }

        const string token = "test-dapr-control-token";
        var mockServer = new Mock<IManageableServer>();
        mockServer.SetupGet(s => s.Id).Returns(1);
        mockServer.Setup(s => s.ShutdownAsync()).Returns(new ValueTask());
        mockServer.Setup(s => s.StartAsync()).Returns(new ValueTask());

        // Configured token: rejects missing/wrong tokens and only allows exact dapr-api-token.
        var builder = DaprService.CreateBuilder("TestDapr", ["--environment=Production", "--APP_API_TOKEN=" + token]);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.Configure<Microsoft.Extensions.Hosting.HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
        builder.Services.AddSingleton(mockServer.Object);
        builder.Services.PublishManageableServer<IManageableServer>();

        await using (var app = builder.BuildAndConfigure())
        {
            await app.StartAsync().ConfigureAwait(false);
            Assert.That(app.Services.GetService<ISwaggerProvider>(), Is.Null, "Swagger must not be registered in Production.");

            using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };
            using var swagger = await http.GetAsync("/swagger/v1/swagger.json").ConfigureAwait(false);
            Assert.That(swagger.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            using var noToken = await http.PostAsync("/manageable-servers/1/ShutdownAsync", null).ConfigureAwait(false);
            Assert.That(noToken.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var wrongTokenReq = new HttpRequestMessage(HttpMethod.Post, "/manageable-servers/1/StartAsync");
            wrongTokenReq.Headers.Add("dapr-api-token", "wrong");
            using var wrongToken = await http.SendAsync(wrongTokenReq).ConfigureAwait(false);
            Assert.That(wrongToken.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var badCmd = JsonContent.Create(new ManageableServerCommandArguments(1, nameof(IManageableServer.ShutdownAsync)));
            using var noTokenCmd = await http.PostAsync("/manageable-servers/commands", badCmd).ConfigureAwait(false);
            Assert.That(noTokenCmd.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            mockServer.Verify(s => s.ShutdownAsync(), Times.Never);
            mockServer.Verify(s => s.StartAsync(), Times.Never);

            using var validReq = new HttpRequestMessage(HttpMethod.Post, "/manageable-servers/1/ShutdownAsync");
            validReq.Headers.Add("dapr-api-token", token);
            using var validRes = await http.SendAsync(validReq).ConfigureAwait(false);
            Assert.That(validRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            mockServer.Verify(s => s.ShutdownAsync(), Times.Once);
        }

        // Unconfigured APP_API_TOKEN also fails closed on ManageableServerController.
        var unconfiguredBuilder = DaprService.CreateBuilder("TestDaprNoToken", ["--environment=Production"]);
        unconfiguredBuilder.Logging.ClearProviders();
        unconfiguredBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        unconfiguredBuilder.Services.Configure<Microsoft.Extensions.Hosting.HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
        unconfiguredBuilder.Services.AddSingleton(mockServer.Object);
        unconfiguredBuilder.Services.PublishManageableServer<IManageableServer>();

        await using var unconfiguredApp = unconfiguredBuilder.BuildAndConfigure();
        await unconfiguredApp.StartAsync().ConfigureAwait(false);
        using var unconfiguredHttp = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(unconfiguredApp.Urls.Single()) };
        using var unconfiguredResp = await unconfiguredHttp.PostAsync("/manageable-servers/1/StartAsync", null).ConfigureAwait(false);
        Assert.That(unconfiguredResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    /// <summary>
    /// Verifies that CentralServer internal Dapr controllers fail closed without a valid
    /// <c>dapr-api-token</c> while public <c>/ServerInfo</c> remains reachable without a token.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CentralServerDaprControllers_FailClosedWithoutTokenWhileServerInfoStaysPublicAsync()
    {
        const string token = "test-central-dapr-token";
        var mockGuildServer = new Mock<IGuildServer>();
        mockGuildServer.Setup(s => s.GuildExistsAsync("TestGuild")).Returns(new ValueTask<bool>(false));
        mockGuildServer.Setup(s => s.PlayerEnteredGameAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<byte>())).Returns(ValueTask.CompletedTask);

        var mockFriendServer = new Mock<IFriendServer>();
        mockFriendServer.Setup(s => s.SetPlayerVisibilityStateAsync(It.IsAny<byte>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>())).Returns(ValueTask.CompletedTask);
        mockFriendServer.Setup(s => s.PlayerEnteredGameAsync(It.IsAny<byte>(), It.IsAny<Guid>(), It.IsAny<string>())).Returns(ValueTask.CompletedTask);

        var persistenceProvider = new InMemoryPersistenceContextProvider();
        using (var configContext = persistenceProvider.CreateNewConfigurationContext())
        {
            var clientDef = configContext.CreateNew<GameClientDefinition>();
            clientDef.Season = 6;
            clientDef.Episode = 3;
            clientDef.Version = [1, 0, 4, 0, 4];

            var connectServerDef = configContext.CreateNew<ConnectServerDefinition>();
            connectServerDef.InitializeDefaults();
            connectServerDef.Client = clientDef;
            connectServerDef.ClientListenerPort = 44405;
            await configContext.SaveChangesAsync().ConfigureAwait(false);
        }

        static WebApplication BuildCentralTestHost(
            string[] args,
            Mock<IGuildServer> guildServer,
            Mock<IFriendServer> friendServer,
            IPersistenceContextProvider persistence)
        {
            var builder = DaprService.CreateBuilder("TestCentralDapr", args);
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.Configure<Microsoft.Extensions.Hosting.HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
            builder.Services.AddSingleton(guildServer.Object);
            builder.Services.AddSingleton(friendServer.Object);
            builder.Services.AddSingleton<PersistentLoginServer>();
            builder.Services.AddSingleton<GameServerRegistry>();
            builder.Services.AddSingleton(persistence);
            builder.Services.AddSingleton<ConnectServerCollection>();
            builder.Services.AddControllers().AddApplicationPart(typeof(LoginServerController).Assembly);
            return builder.BuildAndConfigure();
        }

        static async Task<HttpResponseMessage> PostJsonAsync(HttpClient http, string path, object? payload, string? daprToken)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path);
            if (payload is not null)
            {
                req.Content = JsonContent.Create(payload);
            }

            if (daprToken is not null)
            {
                req.Headers.Add("dapr-api-token", daprToken);
            }

            return await http.SendAsync(req).ConfigureAwait(false);
        }

        var charId = Guid.NewGuid();
        var visibilityArgs = new PlayerFriendOnlineStateArguments(charId, "TestHero", 0, true);
        var enteredArgs = new PlayerOnlineStateArguments(charId, "TestHero", 0);

        await using (var app = BuildCentralTestHost(
                         ["--environment=Production", "--APP_API_TOKEN=" + token],
                         mockGuildServer,
                         mockFriendServer,
                         persistenceProvider))
        {
            await app.StartAsync().ConfigureAwait(false);
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };

            foreach (var badToken in new string?[] { null, "wrong-token" })
            {
                using var loginResp = await PostJsonAsync(http, "/login/GetSnapshotAsync", null, badToken).ConfigureAwait(false);
                Assert.That(loginResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

                using var guildResp = await PostJsonAsync(http, "/guild/GuildExistsAsync", "TestGuild", badToken).ConfigureAwait(false);
                Assert.That(guildResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

                using var friendResp = await PostJsonAsync(http, "/friend/SetPlayerVisibilityStateAsync", visibilityArgs, badToken).ConfigureAwait(false);
                Assert.That(friendResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

                using var eventResp = await PostJsonAsync(http, "/events/PlayerEnteredGameAsync", enteredArgs, badToken).ConfigureAwait(false);
                Assert.That(eventResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            }

            mockGuildServer.Verify(s => s.GuildExistsAsync(It.IsAny<string>()), Times.Never);
            mockGuildServer.Verify(s => s.PlayerEnteredGameAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<byte>()), Times.Never);
            mockFriendServer.Verify(s => s.SetPlayerVisibilityStateAsync(It.IsAny<byte>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
            mockFriendServer.Verify(s => s.PlayerEnteredGameAsync(It.IsAny<byte>(), It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);

            using var okGuild = await PostJsonAsync(http, "/guild/GuildExistsAsync", "TestGuild", token).ConfigureAwait(false);
            Assert.That(okGuild.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await okGuild.Content.ReadAsStringAsync().ConfigureAwait(false)).Trim(), Is.EqualTo("false"));

            using var okFriend = await PostJsonAsync(http, "/friend/SetPlayerVisibilityStateAsync", visibilityArgs, token).ConfigureAwait(false);
            Assert.That(okFriend.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using var okEvent = await PostJsonAsync(http, "/events/PlayerEnteredGameAsync", enteredArgs, token).ConfigureAwait(false);
            Assert.That(okEvent.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            mockGuildServer.Verify(s => s.GuildExistsAsync("TestGuild"), Times.Once);
            mockGuildServer.Verify(s => s.PlayerEnteredGameAsync(charId, "TestHero", 0), Times.Once);
            mockFriendServer.Verify(s => s.SetPlayerVisibilityStateAsync(0, charId, "TestHero", true), Times.Once);
            mockFriendServer.Verify(s => s.PlayerEnteredGameAsync(0, charId, "TestHero"), Times.Once);

            using var serverInfoResp = await http.GetAsync("/ServerInfo").ConfigureAwait(false);
            Assert.That(serverInfoResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        // Unconfigured APP_API_TOKEN also fails closed on internal CentralServer controllers while /ServerInfo stays public.
        await using (var unconfiguredApp = BuildCentralTestHost(
                         ["--environment=Production"],
                         mockGuildServer,
                         mockFriendServer,
                         persistenceProvider))
        {
            await unconfiguredApp.StartAsync().ConfigureAwait(false);
            using var unconfiguredHttp = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(unconfiguredApp.Urls.Single()) };

            using var noCfgLogin = await PostJsonAsync(unconfiguredHttp, "/login/GetSnapshotAsync", null, null).ConfigureAwait(false);
            Assert.That(noCfgLogin.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var noCfgGuild = await PostJsonAsync(unconfiguredHttp, "/guild/GuildExistsAsync", "TestGuild", null).ConfigureAwait(false);
            Assert.That(noCfgGuild.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var noCfgFriend = await PostJsonAsync(unconfiguredHttp, "/friend/SetPlayerVisibilityStateAsync", visibilityArgs, null).ConfigureAwait(false);
            Assert.That(noCfgFriend.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var noCfgEvent = await PostJsonAsync(unconfiguredHttp, "/events/PlayerEnteredGameAsync", enteredArgs, null).ConfigureAwait(false);
            Assert.That(noCfgEvent.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            using var publicServerInfo = await unconfiguredHttp.GetAsync("/ServerInfo").ConfigureAwait(false);
            Assert.That(publicServerInfo.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }
    }
}
