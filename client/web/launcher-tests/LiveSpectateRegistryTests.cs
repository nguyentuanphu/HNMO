// <copyright file="LiveSpectateRegistryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.WebSockets;
using System.Text;
using HNMO.Integrity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Focused tests for the bridge's read-only 3D watch-live WebSocket lease registry and client frame guard.
/// </summary>
[TestFixture]
public sealed class LiveSpectateRegistryTests
{
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void LeaseRegistry_EnforcesPerCharacterCapAndFreesOnDispose(string realm)
    {
        var registry = new Portal.LiveSpectatorLeaseRegistry(maxPerCharacter: 2, maxPerRealm: 50);

        Assert.That(registry.TryAcquire(realm, "Hero", out var l1), Is.True);
        Assert.That(registry.TryAcquire(realm, "Hero", out var l2), Is.True);
        Assert.That(registry.TryAcquire(realm, "Hero", out var l3), Is.False);
        Assert.That(l3, Is.Null);

        l1!.Dispose();
        Assert.That(registry.TryAcquire(realm, "Hero", out var l4), Is.True);
        l2!.Dispose();
        l4!.Dispose();
    }

    [Test]
    public void LeaseRegistry_EnforcesPerRealmCap()
    {
        var registry = new Portal.LiveSpectatorLeaseRegistry(maxPerCharacter: 2, maxPerRealm: 50);
        var leases = new IDisposable[50];
        for (var i = 0; i < 50; i++)
        {
            Assert.That(registry.TryAcquire("s6", $"Hero{i}", out var lease), Is.True);
            leases[i] = lease!;
        }

        Assert.That(registry.TryAcquire("s6", "Overflow", out _), Is.False);
        foreach (var lease in leases)
        {
            lease.Dispose();
        }

        Assert.That(registry.TryAcquire("s6", "Overflow", out var after), Is.True);
        after!.Dispose();
    }

    [Test]
    public void IsAllowedSpectatorClientMessage_AllowsOnlyJsonPing()
    {
        Assert.That(Portal.IsAllowedSpectatorClientMessage(WebSocketMessageType.Text, Encoding.UTF8.GetBytes("""{"type":"ping"}""")), Is.True);
        Assert.That(Portal.IsAllowedSpectatorClientMessage(WebSocketMessageType.Binary, [0xC1, 0x04, 0x15, 0x00]), Is.False);
        Assert.That(Portal.IsAllowedSpectatorClientMessage(WebSocketMessageType.Text, Encoding.UTF8.GetBytes("""{"type":"move","x":1}""")), Is.False);
        Assert.That(Portal.IsAllowedSpectatorClientMessage(WebSocketMessageType.Text, Encoding.UTF8.GetBytes("not-json")), Is.False);
    }

    [Test]
    public void LeaseRegistry_EnforcesPerAccountCapAndRejectsInvalidRealmOrLongName()
    {
        var registry = new Portal.LiveSpectatorLeaseRegistry(maxPerCharacter: 2, maxPerRealm: 50, maxPerAccount: 2);
        Assert.That(registry.TryAcquire("bogus", "Hero", out _), Is.False);
        Assert.That(registry.TryAcquire("s6", "NameOverTenChars", out _), Is.False);
        Assert.That(registry.TryAcquire("s6", "alice", "Hero1", out var l1), Is.True);
        Assert.That(registry.TryAcquire("s6", "alice", "Hero2", out var l2), Is.True);
        Assert.That(registry.TryAcquire("s6", "alice", "Hero3", out _), Is.False);
        l1!.Dispose();
        l2!.Dispose();
    }

    [Test]
    public async Task LiveSpectateAndStream_EnforceOriginSeasonFeatureGateAndPreFlushAuthAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-i311-live-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        File.WriteAllText(Path.Combine(tempDir, "api-key.txt"), "test-api-key");
        var prevGate = BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests;
        try
        {
            var stub = new StubUpstreamHandler();
            using var http = new HttpClient(stub);
            var options = new PortalOptions { ApiBaseUrl = "http://127.0.0.1:18095", ApiKeyFile = "api-key.txt" };
            var portal = new Portal(options, tempDir, http, NullLogger<Portal>.Instance);
            var token = portal.Sessions.Create("alice", string.Empty, WebsiteAuthMethod.Google, DateTimeOffset.UtcNow)!;

            // Missing Origin on WS must fail with 403.
            var wsNoOrigin = CreateWsContext(token, "Hero", origin: null);
            await portal.LiveSpectateAsync(wsNoOrigin);
            Assert.That(wsNoOrigin.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

            // Invalid season propagates 400 (not flattened to 404).
            var wsBadSeason = CreateWsContext(token, "Hero", origin: "http://localhost:8080", season: "badrealm");
            await portal.LiveSpectateAsync(wsBadSeason);
            Assert.That(wsBadSeason.Response.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

            // Feature gate denied returns 403 before upstream call.
            BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests = _ => false;
            var wsGated = CreateWsContext(token, "Hero", origin: "http://localhost:8080");
            await portal.LiveSpectateAsync(wsGated);
            Assert.That(wsGated.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

            // Upstream authorization ok -> explicit 501 (not fake WS upgrade).
            BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests = _ => true;
            var wsAuthOk = CreateWsContext(token, "Hero", origin: "http://localhost:8080");
            await portal.LiveSpectateAsync(wsAuthOk);
            Assert.That(wsAuthOk.Response.StatusCode, Is.EqualTo(StatusCodes.Status501NotImplemented));

            // Upstream denies ownership/VIP -> propagates 403.
            stub.AuthorizeStatus = HttpStatusCode.Forbidden;
            var wsDenied = CreateWsContext(token, "Hero", origin: "http://localhost:8080");
            await portal.LiveSpectateAsync(wsDenied);
            Assert.That(wsDenied.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

            // SSE without Sec-Fetch-Site/Origin returns 403.
            var sseNoOrigin = CreateHttpContext(token, "Hero");
            await portal.LiveStreamAsync(sseNoOrigin);
            Assert.That(sseNoOrigin.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

            // SSE upstream 404 returns 404 BEFORE flushing text/event-stream.
            stub.StateStatus = HttpStatusCode.NotFound;
            var sseNotFound = CreateHttpContext(token, "Hero", fetchSite: "same-origin", origin: "http://localhost:8080");
            await portal.LiveStreamAsync(sseNotFound);
            Assert.Multiple(() =>
            {
                Assert.That(sseNotFound.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
                Assert.That(sseNotFound.Response.ContentType, Is.Not.EqualTo("text/event-stream"));
            });
        }
        finally
        {
            BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests = prevGate;
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static DefaultHttpContext CreateWsContext(string token, string character, string? origin, string? season = null)
    {
        var ctx = CreateHttpContext(token, character, fetchSite: "same-origin", origin: origin, season: season);
        ctx.Features.Set<IHttpWebSocketFeature>(new FakeWebSocketFeature());
        return ctx;
    }

    private static DefaultHttpContext CreateHttpContext(string token, string character, string? fetchSite = null, string? origin = null, string? season = null)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Scheme = "http";
        ctx.Request.Host = new HostString("localhost:8080");
        ctx.Request.Headers.Cookie = $"{WebsiteSessions.CookieName}={token}";
        if (fetchSite is not null) ctx.Request.Headers["Sec-Fetch-Site"] = fetchSite;
        if (origin is not null) ctx.Request.Headers.Origin = origin;
        ctx.Request.QueryString = season is null
            ? new QueryString($"?character={Uri.EscapeDataString(character)}")
            : new QueryString($"?character={Uri.EscapeDataString(character)}&season={Uri.EscapeDataString(season)}");
        ctx.Response.Body = new MemoryStream();
        ctx.RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider();
        return ctx;
    }

    private sealed class FakeWebSocketFeature : IHttpWebSocketFeature
    {
        public bool IsWebSocketRequest => true;

        public Task<WebSocket> AcceptAsync(WebSocketAcceptContext context)
            => throw new InvalidOperationException("Should not upgrade socket in these test paths.");
    }

    private sealed class StubUpstreamHandler : HttpMessageHandler
    {
        public HttpStatusCode AuthorizeStatus { get; set; } = HttpStatusCode.OK;

        public HttpStatusCode StateStatus { get; set; } = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/live/spectate/authorize", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(this.AuthorizeStatus)
                {
                    Content = new StringContent("""{"ok":true}""", Encoding.UTF8, "application/json"),
                });
            }

            if (path.EndsWith("/live/state", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(this.StateStatus)
                {
                    Content = new StringContent("""{"error":"character_not_found"}""", Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
