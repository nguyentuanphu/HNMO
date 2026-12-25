using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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

/// <summary>Verifies bridge VIP endpoints fail closed when secondary realms are disconnected and isolate routing by <c>?season=</c>.</summary>
[TestFixture]
public sealed class PortalVipRoutingTests
{
    /// <summary>Secondary VIP requests fail closed with 404 when disconnected and never fall back to Season 6.3.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SecondaryRealmsFailClosedWithoutTouchingSeason6Async()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-vip-routing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new RoutingBackend();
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

            Assert.That((await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" })).IsSuccessStatusCode, Is.True);
            backend.Requests.Clear();

            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state?season=s6", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(backend.Requests.Count, Is.EqualTo(2));
            Assert.That(backend.Requests.All(uri => uri.Host == "s6.test"), Is.True);

            backend.Requests.Clear();
            foreach (var realm in new[] { "s9", "arena", "classic" })
            {
                foreach (var action in new[] { "state", "purchase", "daily" })
                {
                    var response = await browser.PostAsJsonAsync($"/portal/account/vip/{action}?season={realm}", new { });
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), $"Expected 404 for {realm}/{action}");
                    Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("season-not-connected"));
                }
            }

            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state?season=unknown", new { })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state?season=s9&season=s6", new { })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(backend.Requests, Is.Empty, "Disconnected or invalid secondary VIP requests must send 0 requests to Season 6.3.");
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Connected secondary realms route state, purchase, and daily ONLY to their configured API URL without calling Season 6.3.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ConnectedSecondaryRealmsRouteOnlyToMatchingRealmAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-vip-routing-connected-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new RoutingBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        var options = new PortalOptions
        {
            ApiBaseUrl = "http://s6.test/",
            ApiKeyFile = "key",
            SecondaryApiBaseUrls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["classic"] = "http://classic.test/",
            },
            ResolveSecondaryApiBaseUrl = season => season switch
            {
                "s6" => "http://s6.test/",
                "s9" => "http://s9.test/",
                "arena" => "http://arena.test/",
                _ => null,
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

            Assert.That((await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" })).IsSuccessStatusCode, Is.True);
            backend.Requests.Clear();

            foreach (var (realm, expectedHost) in new[] { ("s9", "s9.test"), ("arena", "arena.test"), ("classic", "classic.test") })
            {
                foreach (var action in new[] { "state", "purchase", "daily" })
                {
                    var response = await browser.PostAsJsonAsync($"/portal/account/vip/{action}?season={realm}", new { });
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"Expected 200 for {realm}/{action}");
                    Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain(expectedHost));
                }
            }

            Assert.That(backend.Requests.Count(uri => uri.Host == "s6.test"), Is.Zero, "Secondary realm VIP requests must never touch Season 6.3.");
            Assert.That(backend.Requests.Count(uri => uri.Host == "s9.test"), Is.EqualTo(3));
            Assert.That(backend.Requests.Count(uri => uri.Host == "arena.test"), Is.EqualTo(3));
            Assert.That(backend.Requests.Count(uri => uri.Host == "classic.test"), Is.EqualTo(3));

            backend.Requests.Clear();
            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state?season=s6", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(backend.Requests.Select(uri => uri.Host), Is.EqualTo(new[] { "s6.test" }));
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Per-realm secondary API keys override the primary key cleanly without changing S6 routing.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SecondaryApiKeysAreScopedPerRealmWithoutLeakingPrimaryKeyAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-vip-routing-keys-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "primary-s6-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new RoutingBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        var options = new PortalOptions
        {
            ApiBaseUrl = "http://s6.test/",
            ApiKeyFile = "key",
            ResolveSecondaryApiBaseUrl = season => season switch
            {
                "s6" => "http://s6.test/",
                "s9" => "http://s9.test/",
                "arena" => "http://arena.test/",
                _ => null,
            },
            SecondaryApiKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["s9"] = "s9-realm-key",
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

            Assert.That((await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" })).IsSuccessStatusCode, Is.True);
            backend.Requests.Clear();
            backend.Headers.Clear();

            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state?season=s6", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state?season=s9", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state?season=arena", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));

            Assert.That(backend.Headers, Is.EqualTo(new[]
            {
                ("s6.test", "primary-s6-key"),
                ("s9.test", "s9-realm-key"),
                ("arena.test", "primary-s6-key"),
            }));
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Wired per-season resolver reads save/s9, save/arena, and save/classic key files first and falls back to SecondaryApiKeys or primary key.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task WiredResolveSecondaryApiKeyFileRoutesPerSeasonVipKeysAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-vip-routing-files-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(folder, "save");
        Directory.CreateDirectory(Path.Combine(saveDir, "s9"));
        Directory.CreateDirectory(Path.Combine(saveDir, "arena"));
        await File.WriteAllTextAsync(Path.Combine(saveDir, "api-key.txt"), "primary-s6-file-key");
        await File.WriteAllTextAsync(Path.Combine(saveDir, "s9", "api-key.txt"), "s9-file-key");
        await File.WriteAllTextAsync(Path.Combine(saveDir, "arena", "api-key.txt"), "arena-file-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new RoutingBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        PortalOptions? portalOptions = null;
        portalOptions = new PortalOptions
        {
            ApiBaseUrl = "http://s6.test/",
            ApiKeyFile = Path.Combine("save", "api-key.txt"),
            SecondaryApiBaseUrls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["classic"] = "http://classic.test/",
            },
            SecondaryApiKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["classic"] = "classic-config-key",
            },
            ResolveSecondaryApiBaseUrl = season => season switch
            {
                "s6" => "http://s6.test/",
                "s9" => "http://s9.test/",
                "arena" => "http://arena.test/",
                _ => null,
            },
            ResolveSecondaryApiKey = season => Portal.ResolveSecondaryApiKeyFile(season, portalOptions!, folder),
        };
        Portal.Map(app, new Portal(portalOptions, folder, api, NullLogger<Portal>.Instance));

        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var cookies = new HttpClientHandler { CookieContainer = new CookieContainer() };
            using var browser = new HttpClient(cookies) { BaseAddress = new Uri(address) };
            browser.DefaultRequestHeaders.Add("X-HNMO-Session", "1");
            browser.DefaultRequestHeaders.Add("Origin", address);

            Assert.That((await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" })).IsSuccessStatusCode, Is.True);
            backend.Requests.Clear();
            backend.Headers.Clear();

            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state?season=s6", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state?season=s9", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state?season=arena", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await browser.PostAsJsonAsync("/portal/account/vip/state?season=classic", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));

            Assert.That(backend.Headers, Is.EqualTo(new[]
            {
                ("s6.test", "primary-s6-file-key"),
                ("s9.test", "s9-file-key"),
                ("arena.test", "arena-file-key"),
                ("classic.test", "classic-config-key"),
            }));
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Non-VIP endpoints targeting a secondary season base URL also receive that season's API key via <c>ApiRequest</c>.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SecondaryRealmsRouteOtherEndpointsWithSeasonKeyAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-other-key-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "api-key.txt"), "primary-s6-key");
        Directory.CreateDirectory(Path.Combine(folder, "s9"));
        await File.WriteAllTextAsync(Path.Combine(folder, "s9", "api-key.txt"), "s9-file-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new RoutingBackend();
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        var options = new PortalOptions
        {
            ApiBaseUrl = "http://s6.test/",
            ApiKeyFile = "api-key.txt",
            SeasonNineApiBaseUrl = () => "http://s9.test/",
            ResolveSecondaryApiKey = season => Portal.ResolveSecondaryApiKeyFile(season, new PortalOptions { ApiKeyFile = "api-key.txt" }, folder),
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

            Assert.That((await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" })).IsSuccessStatusCode, Is.True);
            backend.Requests.Clear();
            backend.Headers.Clear();

            Assert.That((await browser.PostAsJsonAsync("/portal/resets/account?season=s9", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await browser.PostAsJsonAsync("/portal/jewel-bank/account?season=s9", new { })).StatusCode, Is.EqualTo(HttpStatusCode.OK));

            Assert.That(backend.Headers, Is.EqualTo(new[]
            {
                ("s9.test", "s9-file-key"),
                ("s9.test", "s9-file-key"),
            }));
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>When a stale per-season key file exists on disk but the upstream server only accepts the primary key, VIP falls back to the primary key.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task StaleSecondaryApiKeyFileFallsBackToPrimaryKeyWhenServerAcceptsPrimaryAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-stale-key-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "api-key.txt"), "primary-s6-key");
        Directory.CreateDirectory(Path.Combine(folder, "s9"));
        await File.WriteAllTextAsync(Path.Combine(folder, "s9", "api-key.txt"), "stale-s9-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var backend = new RoutingBackend { RequireKeyForS9 = "primary-s6-key" };
        using var api = new HttpClient(backend);
        app.UseRouting();
        app.UseRateLimiter();
        var options = new PortalOptions
        {
            ApiBaseUrl = "http://s6.test/",
            ApiKeyFile = "api-key.txt",
            SeasonNineApiBaseUrl = () => "http://s9.test/",
            ResolveSecondaryApiKey = season => Portal.ResolveSecondaryApiKeyFile(season, new PortalOptions { ApiKeyFile = "api-key.txt" }, folder),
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

            Assert.That((await browser.PostAsJsonAsync("/portal/session", new { loginName = "ann", password = "secret" })).IsSuccessStatusCode, Is.True);
            backend.Requests.Clear();
            backend.Headers.Clear();

            var resp = await browser.PostAsJsonAsync("/portal/account/vip/state?season=s9", new { });
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(backend.Headers, Is.EqualTo(new[]
            {
                ("s9.test", "stale-s9-key"),
                ("s9.test", "primary-s6-key"),
            }));
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    private sealed class RoutingBackend : HttpMessageHandler
    {
        public string? RequireKeyForS9 { get; init; }
        public List<Uri> Requests { get; } = [];
        public List<(string Host, string? ApiKey)> Headers { get; } = [];

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests.Add(request.RequestUri!);
            request.Headers.TryGetValues("X-Api-Key", out var keys);
            var presented = keys?.FirstOrDefault();
            this.Headers.Add((request.RequestUri!.Host, presented));
            if (request.RequestUri!.Host == "s9.test" && this.RequireKeyForS9 is not null && !string.Equals(presented, this.RequireKeyForS9, StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/website/account/overview")
            {
                using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                var ok = doc.RootElement.GetProperty("loginName").GetString() == "ann" && doc.RootElement.GetProperty("password").GetString() == "secret";
                return new HttpResponseMessage(ok ? HttpStatusCode.OK : HttpStatusCode.Unauthorized)
                {
                    Content = JsonContent.Create(new { loginName = "ann", page = 0 }),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { realmHost = request.RequestUri.Host, status = "Ok", enabled = true, offers = Array.Empty<object>(), daily = new { available = false, claimed = false } }),
            };
        }
    }
}
