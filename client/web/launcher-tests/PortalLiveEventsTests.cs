using System.Net;
using System.Net.Http.Json;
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

    private sealed class LiveEventsBackend : HttpMessageHandler
    {
        public Uri? LastUri { get; set; }

        public string? LastPlayerLogin { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsolutePath == "/api/website/account/overview")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { loginName = "ann", accountId = "acc-1" }),
                });
            }

            this.LastUri = request.RequestUri;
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
