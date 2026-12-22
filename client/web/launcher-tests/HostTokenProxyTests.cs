using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// i072: a reverse proxy on the host computer (a default nginx: loopback address, Host 127.0.0.1:port, no forwarding
/// headers) looks exactly like a local tool. Such a request must never be handed the host secret, nor stop HNMO or read
/// its logs; only a request that already knows the secret (HNMO's own links after the #, its tray and scripts) gets in.
/// </summary>
[TestFixture]
public class HostTokenProxyTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Test]
    public async Task ARequestThatLooksLocalGetsNoSecretAndNoControlAsync()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "hnmo-hosttoken-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(webRoot);
        await File.WriteAllTextAsync(Path.Combine(webRoot, "control-recovery.html"), "<!doctype html><title>recovery</title>");
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { HostSetupToken = Secret, AdminUrl = "http://127.0.0.1:1", SavePath = Path.Combine(webRoot, "save") };
        ControlEndpoints.Map(app, null, null, options, webRoot, webRoot, http, NullLogger.Instance);
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true, AllowAutoRedirect = false };
            using var visitor = new HttpClient(handler) { BaseAddress = new Uri(address) };

            // The page loads (it is static), but no longer carries the secret.
            var page = await visitor.GetAsync("/control");
            Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(page.Headers.TryGetValues("Set-Cookie", out var pageCookies) ? pageCookies : [], Is.Empty);

            // Without the secret: no status/ports/settings/update/stop/logs/start/client-update/tunnel.
            foreach (var getPath in new[] { "/api/control/status", "/api/control/ports", "/api/control/update", "/api/control/updates", "/api/control/maintenance-settings", "/api/control/client-update", "/api/control/tunnel/status", "/api/control/logs", "/api/control/logs/download" })
            {
                Assert.That((await visitor.GetAsync(getPath)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), getPath);
            }

            foreach (var postPath in new[] { "/api/control/shutdown", "/api/control/start", "/api/control/stop", "/api/control/restart", "/api/control/backup", "/api/control/vacuum", "/api/control/maintenance-settings", "/api/control/client-update/publish", "/api/control/tunnel/start", "/api/control/tunnel/stop" })
            {
                using var body = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
                Assert.That((await visitor.PostAsync(postPath, body)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), postPath);
            }

            // A wrong or missing secret claims nothing.
            Assert.That((await visitor.PostAsync("/api/control/claim", null)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            using (var wrong = new HttpRequestMessage(HttpMethod.Post, "/api/control/claim"))
            {
                wrong.Headers.Add(HostSetupSecret.HeaderName, new string('0', 64));
                var refused = await visitor.SendAsync(wrong);
                Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(refused.Headers.Contains("Set-Cookie"), Is.False);
            }

            // Forwarding headers or rewritten Host are refused even when carrying the valid secret.
            foreach (var (hdrName, hdrVal) in new[] { ("X-Forwarded-For", "203.0.113.5"), ("X-Forwarded-Host", "play.example.com"), ("Origin", "https://evil.example") })
            {
                using var proxied = new HttpRequestMessage(HttpMethod.Get, "/api/control/status");
                proxied.Headers.Add(HostSetupSecret.HeaderName, Secret);
                proxied.Headers.TryAddWithoutValidation(hdrName, hdrVal);
                Assert.That((await visitor.SendAsync(proxied)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), hdrName);
            }

            // HNMO's own link: the page trades the secret for the cookie, then status, settings and logs open.
            using (var claim = new HttpRequestMessage(HttpMethod.Post, "/api/control/claim"))
            {
                claim.Headers.Add(HostSetupSecret.HeaderName, Secret);
                var claimed = await visitor.SendAsync(claim);
                Assert.That(claimed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(string.Join(";", claimed.Headers.GetValues("Set-Cookie")), Does.Contain(HostOnly.HostTokenCookieName + "="));
            }

            Assert.That((await visitor.GetAsync("/api/control/status")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await visitor.GetAsync("/api/control/ports")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await visitor.GetAsync("/api/control/maintenance-settings")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await visitor.GetAsync("/api/control/client-update")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await visitor.GetAsync("/api/control/tunnel/status")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await visitor.GetAsync("/api/control/logs")).StatusCode, Is.Not.EqualTo(HttpStatusCode.Forbidden));
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(webRoot, true); } catch (IOException) { }
        }
    }

    [Test]
    public async Task EmptyHostTokenFailsClosedOnLoopbackAsync()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "hnmo-hosttoken-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(webRoot);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { HostSetupToken = string.Empty, SavePath = Path.Combine(webRoot, "save") };
        ControlEndpoints.Map(app, null, null, options, webRoot, webRoot, http, NullLogger.Instance);
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var visitor = new HttpClient { BaseAddress = new Uri(address) };

            Assert.That((await visitor.GetAsync("/api/control/status")).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await visitor.GetAsync("/api/control/maintenance-settings")).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await visitor.PostAsync("/api/control/claim", null)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await visitor.PostAsync("/api/control/shutdown", null)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            var ipv6 = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            ipv6.Connection.RemoteIpAddress = IPAddress.IPv6Loopback;
            ipv6.Request.Host = new Microsoft.AspNetCore.Http.HostString("[::1]", 8080);
            Assert.That(HostOnly.HasHostToken(ipv6, string.Empty), Is.False);
            ipv6.Request.Headers[HostSetupSecret.HeaderName] = Secret;
            Assert.That(HostOnly.HasHostToken(ipv6, Secret), Is.True);
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(webRoot, true); } catch (IOException) { }
        }
    }
}
