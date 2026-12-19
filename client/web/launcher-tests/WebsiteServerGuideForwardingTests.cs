// Read-only server-guide forwarding and the existing visitor budget, without a live game backend.
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>Checks the real public bridge route, upstream credential isolation and request limits.</summary>
[TestFixture]
public sealed class WebsiteServerGuideForwardingTests
{
    /// <summary>Checks only GET forwards, no visitor credentials cross upstream and the route uses its visitor policy.</summary>
    [Test]
    public async Task ReadOnlyRouteUsesVisitorBudgetWithoutForwardingCredentialsAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 2; limiter.Window = TimeSpan.FromHours(1); });
        });
        await using var app = builder.Build();
        app.UseRateLimiter();
        using var handler = new PublicHandler();
        using var upstream = new HttpClient(handler);
        Website.Map(app, new PortalOptions { ApiBaseUrl = "http://source.invalid/" }, new FixedClientFactory(upstream));
        await app.StartAsync().ConfigureAwait(false);
        using var visitor = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        visitor.DefaultRequestHeaders.Add("Cookie", "private-session=not-for-upstream");
        visitor.DefaultRequestHeaders.Authorization = new("Bearer", "not-for-upstream");
        using var first = await visitor.GetAsync("/website/server-guide").ConfigureAwait(false);
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(first.Headers.CacheControl?.NoStore, Is.True);
        using var rejectedMethod = await visitor.PostAsync("/website/server-guide", new StringContent("{}")).ConfigureAwait(false);
        Assert.That(rejectedMethod.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
        using var second = await visitor.GetAsync("/website/server-guide").ConfigureAwait(false);
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var limited = await visitor.GetAsync("/website/server-guide").ConfigureAwait(false);
        Assert.That(limited.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(handler.Count, Is.EqualTo(2));
        await app.StopAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task SecondaryRealmWebsiteRoutesReflectLiveToggleWithoutRestartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 20; limiter.Window = TimeSpan.FromHours(1); });
        });
        await using var app = builder.Build();
        app.UseRateLimiter();

        var classicEnabled = false;
        var arenaEnabled = false;
        using var handler = new MultiHostHandler();
        using var upstream = new HttpClient(handler);
        Website.Map(
            app,
            new PortalOptions { ApiBaseUrl = "http://s6.invalid/" },
            new FixedClientFactory(upstream),
            resolveSecondaryApiBaseUrl: season => season switch
            {
                HNMO.Interfaces.HnmoSeasonInstance.Classic => classicEnabled ? "http://classic.invalid/" : null,
                HNMO.Interfaces.HnmoSeasonInstance.Arena => arenaEnabled ? "http://arena.invalid/" : null,
                _ => null,
            });
        await app.StartAsync().ConfigureAwait(false);
        using var visitor = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        using (var disabledClassic = await visitor.GetAsync("/website/data/classic").ConfigureAwait(false))
        {
            Assert.That(disabledClassic.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }
        using (var disabledClassicDetails = await visitor.GetAsync("/website/details?season=classic").ConfigureAwait(false))
        {
            Assert.That(disabledClassicDetails.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }
        using (var disabledArena = await visitor.GetAsync("/website/arena").ConfigureAwait(false))
        {
            Assert.That(disabledArena.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var json = await disabledArena.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(json, Does.Contain("\"enabled\":false"));
        }

        classicEnabled = true;
        arenaEnabled = true;
        using (var enabledClassic = await visitor.GetAsync("/website/data/classic").ConfigureAwait(false))
        {
            Assert.That(enabledClassic.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await enabledClassic.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("classic.invalid"));
        }
        using (var enabledClassicDetails = await visitor.GetAsync("/website/details?season=classic").ConfigureAwait(false))
        {
            Assert.That(enabledClassicDetails.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await enabledClassicDetails.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("classic.invalid"));
        }
        using (var enabledArena = await visitor.GetAsync("/website/arena").ConfigureAwait(false))
        {
            Assert.That(enabledArena.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await enabledArena.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("arena.invalid"));
        }

        classicEnabled = false;
        using (var reDisabledClassic = await visitor.GetAsync("/website/data/classic").ConfigureAwait(false))
        {
            Assert.That(reDisabledClassic.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        await app.StopAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task PortalWebsiteSettingsRoutesBySeasonAndPreservesVipEnabledAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 20; limiter.Window = TimeSpan.FromHours(1); });
        });
        await using var app = builder.Build();
        app.UseRateLimiter();

        var classicEnabled = false;
        using var handler = new MultiSettingsHandler();
        using var upstream = new HttpClient(handler);
        var portal = new Portal(
            new PortalOptions { ApiBaseUrl = "http://s6.invalid/", ConnectServerPort = 44406 },
            Path.GetTempPath(),
            upstream,
            NullLogger<Portal>.Instance,
            resolveSecondaryApiBaseUrl: season => season == HNMO.Interfaces.HnmoSeasonInstance.Classic && classicEnabled ? "http://classic.invalid/" : null);
        Portal.Map(app, portal);
        await app.StartAsync().ConfigureAwait(false);

        using var visitor = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        using (var s6Resp = await visitor.GetAsync("/website/settings").ConfigureAwait(false))
        {
            Assert.That(s6Resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var json = await s6Resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(json, Does.Contain("\"vipEnabled\":true"));
            Assert.That(json, Does.Contain("\"hostTimeZoneId\":\"Australia/Sydney\""));
        }

        using (var classicOff = await visitor.GetAsync("/website/settings?season=classic").ConfigureAwait(false))
        {
            Assert.That(classicOff.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        classicEnabled = true;
        using (var classicOn = await visitor.GetAsync("/website/settings?season=classic").ConfigureAwait(false))
        {
            Assert.That(classicOn.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var json = await classicOn.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(json, Does.Contain("\"vipEnabled\":false"));
        }

        await app.StopAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task WebsiteMountsForwardsLoginAndSeasonQueryAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 20; limiter.Window = TimeSpan.FromHours(1); });
        });
        await using var app = builder.Build();
        app.UseRateLimiter();

        using var handler = new MultiHostHandler();
        using var upstream = new HttpClient(handler);
        Website.Map(
            app,
            new PortalOptions { ApiBaseUrl = "http://s6.invalid/" },
            new FixedClientFactory(upstream),
            resolveSecondaryApiBaseUrl: season => season == HNMO.Interfaces.HnmoSeasonInstance.Classic ? "http://classic.invalid/" : null);
        await app.StartAsync().ConfigureAwait(false);
        using var visitor = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        using var resp = await visitor.GetAsync("/website/mounts?login=Alice97&season=classic").ConfigureAwait(false);
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        Assert.That(json, Does.Contain("classic.invalid"));
        Assert.That(json, Does.Contain("\"query\":\"?login=Alice97\""), $"Expected ?login=Alice97 forwarded, got {json}");

        using var community = await visitor.GetAsync("/website/community?season=classic").ConfigureAwait(false);
        Assert.That(community.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await community.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("classic.invalid"));

        await app.StopAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task PortalWebsiteSettingsSupportsHeadAndSecondaryAccountActionsForwardSeasonAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 40; limiter.Window = TimeSpan.FromHours(1); });
        });
        await using var app = builder.Build();
        app.UseRateLimiter();

        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-portal-head-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var keyFile = Path.Combine(tempDir, "api.key");
        await File.WriteAllTextAsync(keyFile, "test-secret-api-key").ConfigureAwait(false);

        try
        {
            using var handler = new MultiSettingsHandler();
            using var upstream = new HttpClient(handler);
            var portal = new Portal(
                new PortalOptions { ApiBaseUrl = "http://s6.invalid/", ApiKeyFile = keyFile, ConnectServerPort = 44406 },
                tempDir,
                upstream,
                NullLogger<Portal>.Instance,
                resolveSecondaryApiBaseUrl: season => season == HNMO.Interfaces.HnmoSeasonInstance.Classic ? "http://classic.invalid/" : null);
            Portal.Map(app, portal);
            await app.StartAsync().ConfigureAwait(false);

            using var cookieHandler = new HttpClientHandler { UseCookies = true, CookieContainer = new CookieContainer() };
            using var visitor = new HttpClient(cookieHandler) { BaseAddress = new Uri(app.Urls.Single()) };
            using var headReq = new HttpRequestMessage(HttpMethod.Head, "/website/settings?season=classic");
            using var headResp = await visitor.SendAsync(headReq).ConfigureAwait(false);
            Assert.That(headResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), "HEAD /website/settings?season=classic must return 200 OK instead of 405.");
            Assert.That(await headResp.Content.ReadAsStringAsync().ConfigureAwait(false), Is.Empty);

            foreach (var route in new[]
            {
                "/portal/account/password?season=classic",
                "/portal/account/email/state?season=classic",
                "/portal/account/tracker/privacy?season=classic",
                "/portal/safety/account?season=classic",
            })
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, route)
                {
                    Content = new StringContent("{\"loginName\":\"alice\",\"password\":\"pw\"}", System.Text.Encoding.UTF8, "application/json"),
                };
                using var res = await visitor.SendAsync(req).ConfigureAwait(false);
                Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"Expected {route} to forward to classic upstream.");
                Assert.That(handler.SeenHosts.LastOrDefault(), Is.EqualTo("classic.invalid"), $"Expected classic.invalid upstream for {route}.");
            }

            using var signInReq = new HttpRequestMessage(HttpMethod.Post, "/portal/session")
            {
                Content = new StringContent("{\"loginName\":\"alice\",\"password\":\"pw\"}", System.Text.Encoding.UTF8, "application/json"),
            };
            signInReq.Headers.Add("X-HNMO-Session", "1");
            signInReq.Headers.TryAddWithoutValidation("Origin", app.Urls.Single());
            using var signInRes = await visitor.SendAsync(signInReq).ConfigureAwait(false);
            Assert.That(signInRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using var orderReq = new HttpRequestMessage(HttpMethod.Post, "/portal/account/test-topup/orders?season=classic")
            {
                Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
            };
            orderReq.Headers.Add("X-HNMO-Session", "1");
            orderReq.Headers.TryAddWithoutValidation("Origin", app.Urls.Single());
            using var orderRes = await visitor.SendAsync(orderReq).ConfigureAwait(false);
            Assert.That(orderRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(handler.SeenHosts.LastOrDefault(), Is.EqualTo("classic.invalid"));

            await app.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Test]
    public async Task TopUpRoutesForwardSeasonToSelectedRealmAdminAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 20; limiter.Window = TimeSpan.FromHours(1); });
        });
        await using var app = builder.Build();
        app.UseRateLimiter();

        using var handler = new MultiHostHandler();
        using var topUpClient = new HttpClient(handler);
        var portalOptions = new PortalOptions
        {
            ApiBaseUrl = "http://s6.invalid",
            ResolveSecondaryApiBaseUrl = season => season == HNMO.Interfaces.HnmoSeasonInstance.Classic ? "http://classic.invalid" : null,
        };
        Program.MapTopUpRoutes(app, portalOptions, topUpClient, () => "http://s6.invalid");
        await app.StartAsync().ConfigureAwait(false);
        using var visitor = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        using (var info = await visitor.GetAsync("/topup/info?season=classic").ConfigureAwait(false))
        {
            Assert.That(info.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var json = await info.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(json, Does.Contain("classic.invalid"), $"Expected /topup/info?season=classic to hit classic.invalid, got {json}");
        }

        using (var pending = await visitor.PostAsync(
                   "/topup/pending?season=classic",
                   new StringContent("{}", System.Text.Encoding.UTF8, "application/json")).ConfigureAwait(false))
        {
            Assert.That(pending.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var json = await pending.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(json, Does.Contain("classic.invalid"), $"Expected /topup/pending?season=classic to hit classic.invalid, got {json}");
        }

        using (var status = await visitor.GetAsync("/topup/status?t=abc,def&season=classic").ConfigureAwait(false))
        {
            Assert.That(status.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var json = await status.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(json, Does.Contain("classic.invalid"), $"Expected /topup/status?season=classic to hit classic.invalid, got {json}");
            Assert.That(json, Does.Not.Contain("season=classic"), $"Expected season query stripped cleanly before forwarding to /api/topup/status, got {json}");
            Assert.That(json, Does.Contain("abc"), $"Expected t query preserved, got {json}");
        }

        using (var disabled = await visitor.GetAsync("/topup/info?season=arena").ConfigureAwait(false))
        {
            Assert.That(disabled.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            var json = await disabled.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(json, Does.Contain("season-not-connected"));
            Assert.That(json, Does.Contain("arena"));
        }

        using (var invalid = await visitor.GetAsync("/topup/info?season=unknown").ConfigureAwait(false))
        {
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }

        using (var casso = await visitor.PostAsync(
                   "/topup/casso?season=classic",
                   new StringContent("{}", System.Text.Encoding.UTF8, "application/json")).ConfigureAwait(false))
        {
            Assert.That(casso.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await casso.Content.ReadAsStringAsync().ConfigureAwait(false), Does.Contain("s6.invalid"));
        }

        await app.StopAsync().ConfigureAwait(false);
    }

    private sealed class FixedClientFactory(HttpClient client) : IHttpClientFactory
    {
        /// <inheritdoc />
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class PublicHandler : HttpMessageHandler
    {
        /// <summary>Gets the number of upstream reads.</summary>
        public int Count { get; private set; }

        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(request.RequestUri?.AbsolutePath, Is.EqualTo("/api/website/server-guide"));
            Assert.That(request.Headers.Contains("Cookie"), Is.False);
            Assert.That(request.Headers.Contains("Authorization"), Is.False);
            this.Count++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"servers\":[]}") });
        }
    }

    private sealed class MultiHostHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var payload = $"{{\"host\":\"{request.RequestUri?.Host}\",\"path\":\"{request.RequestUri?.AbsolutePath}\",\"query\":\"{request.RequestUri?.Query}\"}}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) });
        }
    }

    private sealed class MultiSettingsHandler : HttpMessageHandler
    {
        public List<string> SeenHosts { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.SeenHosts.Add(request.RequestUri?.Host ?? string.Empty);
            if (string.Equals(request.RequestUri?.AbsolutePath, "/api/website/account/overview", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"loginName\":\"alice\"}"),
                });
            }

            var isClassic = string.Equals(request.RequestUri?.Host, "classic.invalid", StringComparison.OrdinalIgnoreCase);
            var payload = isClassic
                ? "{\"googleClientId\":\"\",\"theme\":\"classic\",\"requireWebsiteLogin\":false,\"brand\":{},\"vipEnabled\":false,\"hostTimeZoneId\":\"Australia/Sydney\"}"
                : "{\"googleClientId\":\"\",\"theme\":\"classic\",\"requireWebsiteLogin\":false,\"brand\":{},\"vipEnabled\":true,\"hostTimeZoneId\":\"Australia/Sydney\"}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) });
        }
    }
}
