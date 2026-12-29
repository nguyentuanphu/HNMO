// <copyright file="Track3McpParityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Mcp;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Server;

/// <summary>Tests for MCP endpoint mapping, tool-group enforcement, privileged-target guards, permissions propagation, and MCP transport guards.</summary>
[TestFixture]
internal sealed class Track3McpParityTests
{
    /// <summary>All 11 Core MCP tool classes carry [McpServerToolType] and all 70 tool methods carry valid [McpServerTool] names.</summary>
    [Test]
    public void AllCoreMcpToolsAreAttributedWithValidSnakeCaseNames()
    {
        var toolTypes = typeof(AdminMcpExtensions).Assembly.GetTypes()
            .Where(t => t.IsClass && t.IsPublic && t.Name.EndsWith("Tools", StringComparison.Ordinal))
            .ToList();

        Assert.That(toolTypes, Has.Count.EqualTo(11));

        var toolCount = 0;
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in toolTypes)
        {
            Assert.That(type.GetCustomAttribute<McpServerToolTypeAttribute>(), Is.Not.Null, $"{type.Name} missing [McpServerToolType].");
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.ReturnType.IsGenericType && m.ReturnType.GetGenericTypeDefinition() == typeof(Task<>))
                .ToList();
            foreach (var method in methods)
            {
                var attr = method.GetCustomAttribute<McpServerToolAttribute>();
                Assert.That(attr, Is.Not.Null, $"{type.Name}.{method.Name} missing [McpServerTool].");
                Assert.That(attr!.Name, Is.Not.Null.And.Not.Empty);
                Assert.That(AdminToolGroups.IsValid(attr.Name), Is.True, $"Invalid tool name '{attr.Name}'.");
                Assert.That(seenNames.Add(attr.Name!), Is.True, $"Duplicate tool name '{attr.Name}'.");
                toolCount++;
            }
        }

        Assert.That(toolCount, Is.EqualTo(70));
    }

    /// <summary>Empty API-key tool groups deny reads, previews, and writes; matching group allows only its own tools.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ToolGroupsEnforcedOnReadsPreviewsAndWritesAsync()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AdminToolGroups.AllowsForApiKey(null, "players_get"), Is.False);
            Assert.That(AdminToolGroups.AllowsForApiKey(string.Empty, "players_get"), Is.False);
            Assert.That(AdminToolGroups.AllowsForApiKey("   ", "players_get"), Is.False);
            Assert.That(AdminToolGroups.AllowsForApiKey("players_*", "players_get"), Is.True);
            Assert.That(AdminToolGroups.AllowsForApiKey("players_*", "accounts_get"), Is.False);
        });

        var bridge = new FakeLiveBridge();
        var audit = new RecordingAudit();
        var writable = new AdminWriteSettings { ReadOnly = false };
        var emptyActor = new AdminActor("k-1", "empty-key", "mcp", [nameof(AdminRole.Operator)]) { AllowedToolGroups = string.Empty };
        var emptyOps = new LiveGameOperations(CreateExecutor(emptyActor, audit), bridge, writeSettings: writable);
        var emptyAccountReads = new AccountReadOperations(CreateExecutor(emptyActor, audit));

        Assert.ThrowsAsync<AdminOperationException>(async () => await emptyOps.GetPlayerAsync("hero").ConfigureAwait(false));
        Assert.ThrowsAsync<AdminOperationException>(async () => await emptyAccountReads.GetAsync("alice").ConfigureAwait(false));
        Assert.ThrowsAsync<AdminOperationException>(async () => await emptyOps.GiveItemAsync("hero", new AdminItemGrantSpec(14, 13), apply: false).ConfigureAwait(false));
        Assert.ThrowsAsync<AdminOperationException>(async () => await emptyOps.TeleportPlayerAsync("hero", 0, 10, 10).ConfigureAwait(false));

        var playersOnlyActor = new AdminActor("k-2", "players-key", "mcp", [nameof(AdminRole.Operator)]) { AllowedToolGroups = "players_*" };
        var playersOps = new LiveGameOperations(CreateExecutor(playersOnlyActor, audit), bridge, writeSettings: writable);
        var playersAccountReads = new AccountReadOperations(CreateExecutor(playersOnlyActor, audit));

        Assert.That(await playersOps.GetPlayerAsync("hero").ConfigureAwait(false), Is.Not.Null);
        Assert.That(await playersOps.GiveItemAsync("hero", new AdminItemGrantSpec(14, 13), apply: false).ConfigureAwait(false), Is.Not.Null);
        Assert.ThrowsAsync<AdminOperationException>(async () => await playersAccountReads.GetAsync("alice").ConfigureAwait(false));
        Assert.ThrowsAsync<AdminOperationException>(async () => await playersOps.StartEventAsync(1, "BloodCastle", apply: false).ConfigureAwait(false));
    }

    /// <summary>Operator cannot modify a privileged GM/Admin target for level, teleport, or items; Administrator can.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OperatorCannotTargetPrivilegedAccountForLevelTeleportOrItemsAsync()
    {
        var liveBridge = new FakeLiveBridge(privilegedName: "GameMasterBob");
        var charBridge = new FakeCharacterBridge(privilegedName: "GameMasterBob");
        var audit = new RecordingAudit();

        var opActor = new AdminActor("op-1", "op", "panel", [nameof(AdminRole.Operator)]);
        var opLive = new LiveGameOperations(CreateExecutor(opActor, audit), liveBridge);
        var opChars = new CharacterWriteOperations(CreateExecutor(opActor, audit), charBridge);

        var adminActor = new AdminActor("adm-1", "admin", "panel", [nameof(AdminRole.Administrator)]);
        var adminLive = new LiveGameOperations(CreateExecutor(adminActor, audit), liveBridge);
        var adminChars = new CharacterWriteOperations(CreateExecutor(adminActor, audit), charBridge);

        Assert.ThrowsAsync<AdminOperationException>(async () => await opLive.SetPlayerLevelAsync("GameMasterBob", 400).ConfigureAwait(false));
        Assert.ThrowsAsync<AdminOperationException>(async () => await opLive.TeleportPlayerAsync("GameMasterBob", 0, 125, 125).ConfigureAwait(false));
        Assert.ThrowsAsync<AdminOperationException>(async () => await opLive.GiveItemAsync("GameMasterBob", new AdminItemGrantSpec(14, 13), apply: false).ConfigureAwait(false));
        Assert.ThrowsAsync<AdminOperationException>(async () => await opChars.AddItemAsync("GameMasterBob", 14, 13, 0).ConfigureAwait(false));

        Assert.That(await adminLive.SetPlayerLevelAsync("GameMasterBob", 400).ConfigureAwait(false), Is.Not.Null);
        Assert.That(await adminLive.TeleportPlayerAsync("GameMasterBob", 0, 125, 125).ConfigureAwait(false), Is.Not.Null);
        Assert.That(await adminLive.GiveItemAsync("GameMasterBob", new AdminItemGrantSpec(14, 13), apply: false).ConfigureAwait(false), Is.Not.Null);
        Assert.That(await adminChars.AddItemAsync("GameMasterBob", 14, 13, 0).ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>AdminOperationContext populates Actor.Permissions from serialized API-key permission claims.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminOperationContextPopulatesPermissionsFromClaimsAsync()
    {
        var perms = new Dictionary<string, AdminPermissionLevel>
        {
            ["Players"] = AdminPermissionLevel.Change,
            ["CashShop"] = AdminPermissionLevel.View,
        };
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.Name, "scoped-key"),
                new Claim(ClaimTypes.Role, nameof(AdminRole.Viewer)),
                new Claim(AdminToolGroups.ClaimType, "players_*"),
                new Claim(ApiKeyAuthenticationHandler.PermissionsClaimType, JsonSerializer.Serialize(perms)),
            ],
            ApiKeyAuthenticationDefaults.AuthenticationScheme)),
        };
        httpContext.Request.Path = "/mcp";

        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        var opContext = new AdminOperationContext(accessor, new AdminAuditSettings());
        var actor = await opContext.GetActorAsync(CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(actor.Frontend, Is.EqualTo("mcp"));
            Assert.That(actor.Permissions, Is.Not.Null);
            Assert.That(actor.Permissions!["Players"], Is.EqualTo(AdminPermissionLevel.Change));
            Assert.That(actor.Permissions["CashShop"], Is.EqualTo(AdminPermissionLevel.View));
        });

        var executor = new AdminOperationExecutor(opContext, new RecordingAudit(), new AdminWriteSettings(), new AdminAuditSettings(), NullLogger<AdminOperationExecutor>.Instance);
        Assert.That(await executor.RequireAsync(nameof(AdminRole.Operator), CancellationToken.None, "players_get").ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>Live HTTP test verifies /mcp is mapped and enforces HTTPS-or-localhost, body size 413, failed-key 429, rate limit 429, and empty tool-group denial.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task McpEndpointMapsAndEnforcesAllFourSecurityGuardsOverHttpAsync()
    {
        var (emptyKey, emptyHash, _) = ApiKeyRegistry.GenerateKey();
        var (validKey, validHash, _) = ApiKeyRegistry.GenerateKey();
        var registry = new ApiKeyRegistry();
        registry.Register(Guid.NewGuid(), "empty-mcp", emptyHash, [nameof(AdminRole.Viewer)], allowedToolGroups: string.Empty);
        registry.Register(Guid.NewGuid(), "valid-mcp", validHash, [nameof(AdminRole.Viewer)], allowedToolGroups: "server_*");

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{AdminMcpOptions.SectionName}:Enabled"] = "true",
                [$"{AdminMcpOptions.SectionName}:RequestsPerMinute"] = "2",
                [$"{AdminMcpOptions.SectionName}:MaxRequestBodyBytes"] = "512",
            })
            .Build();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<IApiKeyRegistry>(registry);
        builder.Services.AddAdminPanel(config);

        await using var app = builder.Build();
        app.MapAdminPanel();
        await app.StartAsync().ConfigureAwait(false);

        try
        {
            var baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // 1. Non-HTTPS remote request is rejected with 403.
            using var remotePlainReq = new HttpRequestMessage(HttpMethod.Post, "/mcp")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            remotePlainReq.Headers.Add("X-Forwarded-For", "203.0.113.10");
            using var remotePlainResp = await http.SendAsync(remotePlainReq).ConfigureAwait(false);
            Assert.That(remotePlainResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            // 2. Oversized request body returns 413.
            using var bigReq = new HttpRequestMessage(HttpMethod.Post, "/mcp")
            {
                Content = new StringContent(new string('a', 1024), Encoding.UTF8, "application/json"),
            };
            bigReq.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, validKey);
            using var bigResp = await http.SendAsync(bigReq).ConfigureAwait(false);
            Assert.That(bigResp.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));

            // 3. Valid API key reaches /mcp (200 OK on initialize) and hits per-minute rate limit (429) on 3rd request.
            const string initPayload = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test-client","version":"1.0"}}}""";
            using var ok1 = await SendMcpAsync(http, validKey, initPayload).ConfigureAwait(false);
            var validSessionId = ok1.Headers.TryGetValues("Mcp-Session-Id", out var validSessions) ? validSessions.FirstOrDefault() : null;
            using var ok2 = await SendMcpAsync(http, validKey, """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""", validSessionId).ConfigureAwait(false);
            using var limited = await SendMcpAsync(http, validKey, """{"jsonrpc":"2.0","id":3,"method":"tools/list","params":{}}""", validSessionId).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(ok1.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(ok2.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(limited.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            });

            // 4. Empty tool-group key calling a tool over a real MCP session is denied by the call-tool filter.
            using var emptyInit = await SendMcpAsync(http, emptyKey, initPayload).ConfigureAwait(false);
            var emptySessionId = emptyInit.Headers.TryGetValues("Mcp-Session-Id", out var emptySessions) ? emptySessions.FirstOrDefault() : null;
            const string callToolPayload = """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"server_overview","arguments":{}}}""";
            using var emptyCall = await SendMcpAsync(http, emptyKey, callToolPayload, emptySessionId).ConfigureAwait(false);
            var emptyBody = await emptyCall.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(emptyInit.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(emptyCall.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(emptyBody, Does.Contain("not permitted").Or.Contain("forbidden").IgnoreCase);
            });

            // 5. Failed-key limiter blocks repeated invalid API keys with 429 (limit = min(RequestsPerMinute=2, 30) = 2 -> 3rd returns 429).
            using var bad1 = await SendMcpAsync(http, "bad-key-1", initPayload).ConfigureAwait(false);
            using var bad2 = await SendMcpAsync(http, "bad-key-2", initPayload).ConfigureAwait(false);
            using var bad3 = await SendMcpAsync(http, "bad-key-3", initPayload).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(bad1.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
                Assert.That(bad2.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
                Assert.That(bad3.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            });
        }
        finally
        {
            await app.StopAsync().ConfigureAwait(false);
        }
    }

    private static async Task<HttpResponseMessage> SendMcpAsync(HttpClient http, string apiKey, string json, string? sessionId = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        req.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, apiKey);
        if (!string.IsNullOrEmpty(sessionId))
        {
            req.Headers.Add("Mcp-Session-Id", sessionId);
        }

        return await http.SendAsync(req).ConfigureAwait(false);
    }

    private static AdminOperationExecutor CreateExecutor(AdminActor actor, IAdminAuditRepository audit)
        => new(new StaticActorContext(actor), audit, new AdminWriteSettings(), new AdminAuditSettings(), NullLogger<AdminOperationExecutor>.Instance);

    private sealed class StaticActorContext(AdminActor actor) : IAdminOperationContext
    {
        public ValueTask<AdminActor> GetActorAsync(CancellationToken cancellationToken) => new(actor);
    }

    private sealed class RecordingAudit : IAdminAuditRepository
    {
        public List<AdminAuditEntry> Entries { get; } = [];

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken)
            => new(this.Entries.FirstOrDefault(e => e.Id == id));

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken)
        {
            this.Entries.Add(entry);
            return default;
        }

        public ValueTask CompleteAsync(Guid id, string status, string? resultJson, string? errorMessage, CancellationToken cancellationToken) => default;

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken)
            => new((this.Entries.Skip(offset).Take(limit).ToList(), this.Entries.Count));
    }

    private sealed class FakeLiveBridge(string? privilegedName = null) : LiveGameOperations.ILiveGameBridge
    {
        public Task<object?> GetPlayerAsync(string characterName, CancellationToken cancellationToken)
            => Task.FromResult<object?>(new { name = characterName });

        public Task<IReadOnlyList<object>> GetEventScheduleAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<object>>([]);

        public Task<bool> TeleportPlayerAsync(string characterName, short mapNumber, byte x, byte y, CancellationToken cancellationToken)
            => Task.FromResult(true);

        public Task<bool> SetPlayerLevelAsync(string characterName, int level, CancellationToken cancellationToken)
            => Task.FromResult(true);

        public Task<bool> IsPrivilegedCharacterAsync(string characterName, CancellationToken cancellationToken)
            => Task.FromResult(privilegedName is not null && string.Equals(characterName, privilegedName, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class FakeCharacterBridge(string? privilegedName = null) : CharacterWriteOperations.ICharacterAdminBridge
    {
        public Task<bool> DisconnectAsync(string characterName, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> BanAsync(string characterName, string reason, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> AddItemAsync(string characterName, byte group, short number, byte level, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> IsPrivilegedCharacterAsync(string characterName, CancellationToken cancellationToken)
            => Task.FromResult(privilegedName is not null && string.Equals(characterName, privilegedName, StringComparison.OrdinalIgnoreCase));
    }
}
