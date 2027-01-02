using System.Net;
using System.Net.Http.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>Verifies the bridge forwards <c>GET /api/events/live</c> with the signed-in session header.</summary>
[TestFixture]
public sealed class PortalLiveEventsTests
{
    /// <summary>Anonymous requests are rejected with 401; signed-in requests forward <c>X-HNMO-Player-Login</c> and query string.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task LiveEvents_RequiresSessionAndForwardsLoginHeaderAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-live-events-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new LiveEventsBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = "http://s6.test/", ApiKeyFile = "key" }, folder, api, NullLogger<Portal>.Instance));

        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var cookies = new HttpClientHandler { CookieContainer = new CookieContainer() };
            using var browser = new HttpClient(cookies) { BaseAddress = new Uri(address) };
            browser.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            browser.DefaultRequestHeaders.Add("Origin", address);

            var anonResponse = await browser.GetAsync("/api/events/live");
            Assert.That(anonResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(backend.LastUri, Is.Null);

            Assert.That((await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" })).IsSuccessStatusCode, Is.True);
            backend.LastUri = null;
            backend.LastPlayerLogin = null;

            var authedResponse = await browser.GetAsync("/api/events/live?type=BloodCastle&level=1");
            var body = await authedResponse.Content.ReadAsStringAsync();

            Assert.Multiple(() =>
            {
                Assert.That(authedResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(backend.LastUri?.PathAndQuery, Is.EqualTo("/api/events/live?type=BloodCastle&level=1"));
                Assert.That(backend.LastPlayerLogin, Is.EqualTo("ann"));
                Assert.That(body, Does.Contain("\"remainingSeconds\":42"));
            });
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Desktop ticket redeem only mints a <c>DesktopSpectate</c> cookie for same-origin opt-in requests, and that session cannot hit account endpoints.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task DesktopTicketRedeem_CookieScopeAndRestrictionsAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-desktop-ticket-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new LiveEventsBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = "http://s6.test/", ApiKeyFile = "key" }, folder, api, NullLogger<Portal>.Instance));

        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var payload = new { loginName = "ann", ticket = "sample-desktop-ticket", serverId = "srv1", season = "s6" };

            // Launcher without X-HNMO-Session: 1 -> 200 JSON, no Set-Cookie.
            using var launcherClient = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(address) };
            var launcherResponse = await launcherClient.PostAsJsonAsync("/portal/desktop-ticket/redeem", payload);
            Assert.Multiple(() =>
            {
                Assert.That(launcherResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(launcherResponse.Headers.Contains("Set-Cookie"), Is.False);
            });

            // Foreign-origin browser -> 200 JSON, no Set-Cookie.
            using var foreignClient = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(address) };
            foreignClient.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            foreignClient.DefaultRequestHeaders.Add("Origin", "https://foreign.example");
            var foreignResponse = await foreignClient.PostAsJsonAsync("/portal/desktop-ticket/redeem", payload);
            Assert.Multiple(() =>
            {
                Assert.That(foreignResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(foreignResponse.Headers.Contains("Set-Cookie"), Is.False);
            });

            // Same-origin browser with X-HNMO-Session: 1 on launcher /redeem must NOT mint a watch cookie.
            using var sameOriginCookies = new HttpClientHandler { CookieContainer = new CookieContainer() };
            using var sameOriginClient = new HttpClient(sameOriginCookies) { BaseAddress = new Uri(address) };
            sameOriginClient.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            sameOriginClient.DefaultRequestHeaders.Add("Origin", address);
            var launcherOptInResponse = await sameOriginClient.PostAsJsonAsync("/portal/desktop-ticket/redeem", payload);
            Assert.Multiple(() =>
            {
                Assert.That(launcherOptInResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(launcherOptInResponse.Headers.Contains("Set-Cookie"), Is.False);
            });

            // Same-origin browser with X-HNMO-Session: 1 on /watch-redeem -> sets DesktopSpectate session cookie.
            var redeemResponse = await sameOriginClient.PostAsJsonAsync("/portal/desktop-ticket/watch-redeem", payload);
            Assert.Multiple(() =>
            {
                Assert.That(redeemResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(redeemResponse.Headers.Contains("Set-Cookie"), Is.True);
            });

            var sessionResponse = await sameOriginClient.GetAsync("/portal/session");
            var sessionBody = await sessionResponse.Content.ReadAsStringAsync();
            Assert.Multiple(() =>
            {
                Assert.That(sessionResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(sessionBody, Does.Contain("\"authMethod\":\"desktop_spectate\""));
            });

            // DesktopSpectate session must be refused on account/password endpoints.
            var overviewResponse = await sameOriginClient.PostAsJsonAsync("/portal/account/overview", new { page = 0 });
            var passwordResponse = await sameOriginClient.PostAsJsonAsync("/portal/account/password", new { newPassword = "newsecret" });
            var eventsLiveResponse = await sameOriginClient.GetAsync("/api/events/live");
            Assert.Multiple(() =>
            {
                Assert.That(overviewResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(passwordResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(eventsLiveResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            });

            // Existing Password session cookie must be preserved instead of being downgraded to DesktopSpectate.
            using var passwordCookies = new HttpClientHandler { CookieContainer = new CookieContainer() };
            using var passwordClient = new HttpClient(passwordCookies) { BaseAddress = new Uri(address) };
            passwordClient.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            passwordClient.DefaultRequestHeaders.Add("Origin", address);
            Assert.That((await passwordClient.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" })).IsSuccessStatusCode, Is.True);
            var originalCookie = passwordCookies.CookieContainer.GetCookies(new Uri(address))[WebsiteSessions.CookieName]?.Value;
            Assert.That(originalCookie, Is.Not.Null.And.Not.Empty);

            var existingSessionRedeem = await passwordClient.PostAsJsonAsync("/portal/desktop-ticket/redeem", payload);
            var preservedCookie = passwordCookies.CookieContainer.GetCookies(new Uri(address))[WebsiteSessions.CookieName]?.Value;
            var preservedSessionResponse = await passwordClient.GetAsync("/portal/session");
            var preservedSessionBody = await preservedSessionResponse.Content.ReadAsStringAsync();
            Assert.Multiple(() =>
            {
                Assert.That(existingSessionRedeem.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(existingSessionRedeem.Headers.Contains("Set-Cookie"), Is.False);
                Assert.That(preservedCookie, Is.EqualTo(originalCookie));
                Assert.That(preservedSessionResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(preservedSessionBody, Does.Contain("\"authMethod\":\"password\""));
            });

            // A second DesktopSpectate session for the same account replaces the previous one.
            using var secondWatchCookies = new HttpClientHandler { CookieContainer = new CookieContainer() };
            using var secondWatchClient = new HttpClient(secondWatchCookies) { BaseAddress = new Uri(address) };
            secondWatchClient.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            secondWatchClient.DefaultRequestHeaders.Add("Origin", address);
            var secondWatchRedeem = await secondWatchClient.PostAsJsonAsync("/portal/desktop-ticket/watch-redeem", payload);
            var oldWatchSessionBody = await (await sameOriginClient.GetAsync("/portal/session")).Content.ReadAsStringAsync();
            var newWatchSessionBody = await (await secondWatchClient.GetAsync("/portal/session")).Content.ReadAsStringAsync();
            Assert.Multiple(() =>
            {
                Assert.That(secondWatchRedeem.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(oldWatchSessionBody, Does.Contain("\"authenticated\":false"));
                Assert.That(newWatchSessionBody, Does.Contain("\"authenticated\":true"));
                Assert.That(newWatchSessionBody, Does.Contain("\"authMethod\":\"desktop_spectate\""));
            });
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Watch sessions use a separate 10-minute bounded pool and keep at most one session per account.</summary>
    [Test]
    public void WebsiteSessions_SpectatePoolIsBoundedAndOnePerAccount()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var sessions = new WebsiteSessions(clock, capacity: 2, spectateCapacity: 2);

        var first = sessions.Create("ann", string.Empty, WebsiteAuthMethod.DesktopSpectate);
        var second = sessions.Create("ann", string.Empty, WebsiteAuthMethod.DesktopSpectate);
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
            Assert.That(sessions.TryGet(first, out _), Is.False);
            Assert.That(sessions.TryGet(second, out var active), Is.True);
            Assert.That(active?.AuthMethod, Is.EqualTo(WebsiteAuthMethod.DesktopSpectate));
        });

        var bob = sessions.Create("bob", string.Empty, WebsiteAuthMethod.DesktopSpectate);
        var carol = sessions.Create("carol", string.Empty, WebsiteAuthMethod.DesktopSpectate);
        var passwordSession = sessions.Create("dave", "pw", WebsiteAuthMethod.Password);
        Assert.Multiple(() =>
        {
            Assert.That(bob, Is.Not.Null);
            Assert.That(carol, Is.Null);
            Assert.That(passwordSession, Is.Not.Null);
        });

        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Multiple(() =>
        {
            Assert.That(sessions.TryGet(second, out _), Is.False);
            Assert.That(sessions.TryGet(passwordSession, out _), Is.True);
        });
    }

    /// <summary>TouchSpectate keeps an active stream alive past 10 minutes without eviction when another watcher joins.</summary>
    [Test]
    public void WebsiteSessions_TouchSpectateKeepsSessionAlivePastTenMinutes()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var sessions = new WebsiteSessions(clock, capacity: 4, spectateCapacity: 2);

        var activeWatcher = sessions.Create("ann", string.Empty, WebsiteAuthMethod.DesktopSpectate);
        Assert.That(activeWatcher, Is.Not.Null);

        clock.Advance(TimeSpan.FromMinutes(5));
        sessions.TouchSpectate(activeWatcher);
        clock.Advance(TimeSpan.FromMinutes(5));
        sessions.TouchSpectate(activeWatcher);
        clock.Advance(TimeSpan.FromMinutes(5));
        sessions.TouchSpectate(activeWatcher);

        // 15 minutes have elapsed since creation; another watcher joining must not evict ann.
        var secondWatcher = sessions.Create("bob", string.Empty, WebsiteAuthMethod.DesktopSpectate);
        Assert.Multiple(() =>
        {
            Assert.That(secondWatcher, Is.Not.Null);
            Assert.That(sessions.TryGet(activeWatcher, out var active), Is.True);
            Assert.That(active?.AuthMethod, Is.EqualTo(WebsiteAuthMethod.DesktopSpectate));
        });

        // After the 8-hour hard cap, even a touched session expires.
        clock.Advance(TimeSpan.FromHours(8));
        Assert.That(sessions.TryGet(activeWatcher, out _), Is.False);
    }

    /// <summary>Changing an account password revokes its active desktop spectate watch sessions.</summary>
    [Test]
    public void WebsiteSessions_OnPasswordChangedRevokesWatchSessions()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var sessions = new WebsiteSessions(clock, capacity: 4, spectateCapacity: 4);

        var passwordSession = sessions.Create("ann", "oldpw", WebsiteAuthMethod.Password);
        var watchSession = sessions.Create("ann", string.Empty, WebsiteAuthMethod.DesktopSpectate);
        var otherWatchSession = sessions.Create("bob", string.Empty, WebsiteAuthMethod.DesktopSpectate);
        Assert.Multiple(() =>
        {
            Assert.That(sessions.TryGet(watchSession, out var watch), Is.True);
            Assert.That(watch?.RevokedToken.IsCancellationRequested, Is.False);
        });

        sessions.TryGet(watchSession, out var annWatch);
        sessions.OnPasswordChanged("ann", passwordSession, "newpw");

        Assert.Multiple(() =>
        {
            Assert.That(sessions.TryGet(passwordSession, out _), Is.True);
            Assert.That(sessions.TryGet(watchSession, out _), Is.False);
            Assert.That(annWatch?.RevokedToken.IsCancellationRequested, Is.True);
            Assert.That(sessions.TryGet(otherWatchSession, out _), Is.True);
        });
    }

    /// <summary>Second-season desktop watch tickets route to that season's base URL and API key.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task DesktopWatchTicketRedeem_RoutesSecondarySeasonToSecondaryBaseUrlAndApiKeyAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-watch-season-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "s6-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new LiveEventsBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        var options = new PortalOptions
        {
            ApiBaseUrl = "http://s6.test/",
            ApiKeyFile = "key",
            SecondaryApiBaseUrls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [HnmoSeasonInstance.SeasonNine] = "http://s9.test/",
            },
            SecondaryApiKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [HnmoSeasonInstance.SeasonNine] = "s9-key",
            },
        };
        Portal.Map(app, new Portal(options, folder, api, NullLogger<Portal>.Instance));

        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var cookies = new HttpClientHandler { CookieContainer = new CookieContainer() };
            using var browser = new HttpClient(cookies) { BaseAddress = new Uri(address) };
            browser.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            browser.DefaultRequestHeaders.Add("Origin", address);

            var payload = new { loginName = "ann", ticket = "s9-ticket", serverId = "srv9", season = "s9" };
            var response = await browser.PostAsJsonAsync("/portal/desktop-ticket/watch-redeem", payload);
            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(backend.LastUri?.ToString(), Is.EqualTo("http://s9.test/api/website/login-ticket/watch-redeem"));
                Assert.That(backend.LastApiKey, Is.EqualTo("s9-key"));
                Assert.That(response.Headers.Contains("Set-Cookie"), Is.True);
            });
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Launcher desktop ticket redeem stays on the main season even when payload specifies another season.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task DesktopTicketRedeem_StaysOnMainSeasonWhenSecondaryConfiguredAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-redeem-main-season-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "s6-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new LiveEventsBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        var options = new PortalOptions
        {
            ApiBaseUrl = "http://s6.test/",
            ApiKeyFile = "key",
            SecondaryApiBaseUrls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [HnmoSeasonInstance.SeasonNine] = "http://s9.test/",
            },
            SecondaryApiKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [HnmoSeasonInstance.SeasonNine] = "s9-key",
            },
        };
        Portal.Map(app, new Portal(options, folder, api, NullLogger<Portal>.Instance));

        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var launcherClient = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(address) };

            var payload = new { loginName = "ann", ticket = "s9-launcher-ticket", serverId = "srv9", season = "s9" };
            var response = await launcherClient.PostAsJsonAsync("/portal/desktop-ticket/redeem", payload);
            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(backend.LastUri?.ToString(), Is.EqualTo("http://s6.test/api/website/login-ticket/desktop/redeem"));
                Assert.That(backend.LastApiKey, Is.EqualTo("s6-key"));
                Assert.That(response.Headers.Contains("Set-Cookie"), Is.False);
            });
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>When the spectate session pool is full, watch-redeem returns 503 with spectate_pool_full instead of 200 without a cookie.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task DesktopWatchTicketRedeem_Returns503WhenSpectatePoolIsFullAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-watch-pool-full-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 10000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new LiveEventsBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        Portal.Map(app, new Portal(new PortalOptions { ApiBaseUrl = "http://s6.test/", ApiKeyFile = "key" }, folder, api, NullLogger<Portal>.Instance));

        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

            for (var i = 0; i < WebsiteSessions.MaxSpectateSessions; i++)
            {
                backend.RedeemLoginName = $"u{i}";
                using var fillClient = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(address) };
                fillClient.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
                fillClient.DefaultRequestHeaders.Add("Origin", address);
                var fillResponse = await fillClient.PostAsJsonAsync("/portal/desktop-ticket/watch-redeem", new { loginName = $"u{i}", ticket = "tkt", serverId = "srv1", season = "s6" });
                Assert.That(fillResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            backend.RedeemLoginName = "overflow";
            using var overflowClient = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(address) };
            overflowClient.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            overflowClient.DefaultRequestHeaders.Add("Origin", address);
            var overflowResponse = await overflowClient.PostAsJsonAsync("/portal/desktop-ticket/watch-redeem", new { loginName = "overflow", ticket = "tkt", serverId = "srv1", season = "s6" });
            var overflowBody = await overflowResponse.Content.ReadAsStringAsync();

            Assert.Multiple(() =>
            {
                Assert.That(overflowResponse.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
                Assert.That(overflowBody, Does.Contain("\"error\":\"spectate_pool_full\""));
                Assert.That(overflowResponse.Headers.Contains("Set-Cookie"), Is.False);
            });
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now = this._now.Add(delta);
    }

    private sealed class LiveEventsBackend : HttpMessageHandler
    {
        public Uri? LastUri { get; set; }

        public string? LastPlayerLogin { get; set; }

        public string? LastApiKey { get; set; }

        public string RedeemLoginName { get; set; } = "ann";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.LastUri = request.RequestUri;
            this.LastApiKey = request.Headers.TryGetValues("X-Api-Key", out var apiKeys)
                ? apiKeys.FirstOrDefault()
                : null;

            if (request.RequestUri?.AbsolutePath == "/api/website/account/overview")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { loginName = "ann", accountId = "acc-1" }),
                });
            }

            if (request.RequestUri?.AbsolutePath is "/api/website/login-ticket/desktop/redeem" or "/api/website/login-ticket/watch-redeem")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { loginName = this.RedeemLoginName, ok = true }),
                });
            }

            this.LastPlayerLogin = request.Headers.TryGetValues("X-HNMO-Player-Login", out var values)
                ? values.FirstOrDefault()
                : null;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    enabled = true,
                    activeViewers = 1,
                    maxViewers = 25,
                    events = new[]
                    {
                        new { eventType = "BloodCastle", gameLevel = 1, state = "Playing", remainingSeconds = 42 },
                    },
                }),
            });
        }
    }
}
