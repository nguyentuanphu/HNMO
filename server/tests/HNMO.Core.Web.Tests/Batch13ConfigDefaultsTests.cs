// <copyright file="Batch13ConfigDefaultsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Tests the LiveEvents RequireAuthenticatedViewer toggle and Startup appsettings.json default parity.</summary>
[TestFixture]
internal sealed class Batch13ConfigDefaultsTests
{
    /// <summary>Verifies LiveEventsOptions defaults to RequireAuthenticatedViewer = true and Startup appsettings.json matches.</summary>
    [Test]
    public void LiveEventsOptionDefaultsToTrueAndAppsettingsMatches()
    {
        Assert.That(new LiveEventsOptions().RequireAuthenticatedViewer, Is.True);

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "server", "src", "Core", "Startup", "appsettings.json")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null);
        var path = Path.Combine(dir!.FullName, "server", "src", "Core", "Startup", "appsettings.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var value = doc.RootElement
            .GetProperty("AdminPanel")
            .GetProperty("LiveEvents")
            .GetProperty("RequireAuthenticatedViewer")
            .GetBoolean();
        Assert.That(value, Is.True);
    }

    /// <summary>Verifies /api/live-events denies unauthenticated callers when RequireAuthenticatedViewer is true (default) and allows Viewer roles and anonymous callers when false.</summary>
    /// <param name="requireAuth">Whether authentication is required.</param>
    /// <param name="headerRole">Optional simulated role header.</param>
    /// <param name="expectedStatus">Expected HTTP status code.</param>
    /// <returns>The task.</returns>
    [TestCase(true, null, HttpStatusCode.Unauthorized)]
    [TestCase(true, "NoAccessRole", HttpStatusCode.Forbidden)]
    [TestCase(true, nameof(AdminRole.Viewer), HttpStatusCode.OK)]
    [TestCase(true, nameof(AdminRole.Administrator), HttpStatusCode.OK)]
    [TestCase(false, null, HttpStatusCode.OK)]
    public async Task LiveEventsEndpointHonorsRequireAuthenticatedViewerAsync(bool requireAuth, string? headerRole, HttpStatusCode expectedStatus)
    {
        var configData = new Dictionary<string, string?>
        {
            ["AdminPanel:LiveEvents:RequireAuthenticatedViewer"] = requireAuth ? "true" : "false",
            ["AdminPanel:LiveEvents:UnknownExtraSetting"] = "preserve-me",
        };
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(configData);
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        builder.Services.AddSingleton<IManageableServer>(new FakeEventGameServer());
        builder.Services.AddAdminPanel(builder.Configuration);
        builder.Services.PostConfigure<AuthenticationOptions>(o =>
        {
            o.DefaultAuthenticateScheme = AdminAuthenticationDefaults.AuthenticationScheme;
            o.DefaultChallengeScheme = AdminAuthenticationDefaults.AuthenticationScheme;
        });
        builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, HeaderRoleAuthHandler>("HeaderTest", _ => { });
        builder.Services.PostConfigure<AuthenticationOptions>(o => o.DefaultAuthenticateScheme = "HeaderTest");

        await using var app = builder.Build();
        app.MapAdminPanel();
        await app.StartAsync().ConfigureAwait(false);
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/live-events");
            if (headerRole is not null)
            {
                request.Headers.Add("X-Test-Role", headerRole);
            }

            using var response = await client.SendAsync(request).ConfigureAwait(false);
            Assert.That(response.StatusCode, Is.EqualTo(expectedStatus));

            if (expectedStatus == HttpStatusCode.OK)
            {
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                Assert.Multiple(() =>
                {
                    Assert.That(doc.RootElement.ValueKind, Is.EqualTo(JsonValueKind.Array));
                    Assert.That(doc.RootElement.GetArrayLength(), Is.EqualTo(1));
                    Assert.That(doc.RootElement[0].GetProperty("name").GetString(), Is.EqualTo("Blood Castle"));
                    Assert.That(doc.RootElement[0].GetProperty("active").GetBoolean(), Is.True);
                });
            }

            // Unknown setting under AdminPanel:LiveEvents stays intact in IConfiguration.
            Assert.That(app.Configuration["AdminPanel:LiveEvents:UnknownExtraSetting"], Is.EqualTo("preserve-me"));
        }
        finally
        {
            await app.StopAsync().ConfigureAwait(false);
        }
    }

    private sealed class HeaderRoleAuthHandler(
        Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
        Microsoft.Extensions.Logging.ILoggerFactory logger,
        System.Text.Encodings.Web.UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!this.Request.Headers.TryGetValue("X-Test-Role", out var roleHeader) || string.IsNullOrWhiteSpace(roleHeader))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "test-viewer"), new Claim(ClaimTypes.Role, roleHeader.ToString())],
                this.Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), this.Scheme.Name)));
        }
    }

    private sealed class FakeEventGameServer : IManageableServer, IGameServerAdministration
    {
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public int Id => 1;

        public Guid ConfigurationId => Guid.Empty;

        public string Description => "FakeGS";

        public ServerType Type => ServerType.GameServer;

        public ServerState ServerState => ServerState.Started;

        public int MaximumConnections => 100;

        public int CurrentConnections => 1;

        public ValueTask StartAsync() => default;

        public ValueTask ShutdownAsync() => default;

        Task Microsoft.Extensions.Hosting.IHostedService.StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        Task Microsoft.Extensions.Hosting.IHostedService.StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask<IReadOnlyList<LiveEventInfo>> GetEventsAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult<IReadOnlyList<LiveEventInfo>>([new("BloodCastle", "Blood Castle", true, true, null, 3)]);

        public ValueTask<IReadOnlyList<LivePlayerInfo>> GetPlayerSnapshotAsync(CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<LivePlayerPage> GetPlayersAsync(ushort? mapNumber, uint? guildId, int offset, int limit, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<LivePlayerInfo?> GetPlayerAsync(string characterName, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<GameServerAdminResult> TeleportAsync(string characterName, Guid characterId, ushort mapNumber, byte x, byte y, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<GameServerAdminResult> GiveItemAsync(string characterName, Guid characterId, ItemSpecification item, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<GameServerAdminResult> SetLevelAsync(string characterName, Guid characterId, int level, bool master, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<GameServerAdminResult> ApplyBuffAsync(string characterName, Guid characterId, short effectNumber, int durationSeconds, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<GameServerAdminResult> ClearBuffsAsync(string characterName, Guid characterId, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<GameServerAdminResult> StartEventAsync(string eventType, bool restart, LiveEventInfo expectedEvent, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<AdminPluginOperationInfo>> GetAdminOperationsAsync(CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<JsonObject> ReadAdminOperationAsync(Guid plugInId, string operation, string argumentsJson, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<JsonObject> PreviewAdminOperationAsync(Guid plugInId, string operation, string argumentsJson, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<JsonObject> ExecuteAdminOperationAsync(Guid plugInId, string operation, string argumentsJson, JsonObject expectedState, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
