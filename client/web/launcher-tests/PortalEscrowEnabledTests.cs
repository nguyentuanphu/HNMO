using System.Net;
using System.Text;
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

/// <summary>Verifies <c>/website/settings</c> forwards <c>escrowEnabled</c> from <c>api/website/settings/public</c>.</summary>
[TestFixture]
public sealed class PortalEscrowEnabledTests
{
    /// <summary>Passes through boolean true, false, or null for <c>escrowEnabled</c> per realm.</summary>
    /// <param name="rawValue">The raw JSON value returned by the backend (or null to omit).</param>
    /// <param name="expectedKind">The expected JSON value kind in <c>/website/settings</c>.</param>
    /// <returns>The test task.</returns>
    [TestCase("false", JsonValueKind.False)]
    [TestCase("true", JsonValueKind.True)]
    [TestCase(null, JsonValueKind.Null)]
    public async Task WebsiteSettingsForwardsEscrowEnabledAsync(string? rawValue, JsonValueKind expectedKind)
    {
        var folder = Path.Combine(Path.GetTempPath(), "hnmo-escrow-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "key"), "operator-key");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("per-visitor", limiter => { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
        await using var app = builder.Build();
        var escrowField = rawValue is null ? string.Empty : $",\"escrowEnabled\":{rawValue}";
        var backendJson = $"{{\"googleClientId\":\"\",\"requireWebsiteLogin\":false,\"theme\":\"classic\",\"vipEnabled\":false{escrowField},\"hostTimeZoneId\":\"UTC\"}}";
        using var api = new HttpClient(new StaticJsonHandler(backendJson));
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
            ResolveSecondaryApiBaseUrl = season => season == "classic" ? "http://classic.test/" : null,
        };
        Portal.Map(app, new Portal(options, folder, api, NullLogger<Portal>.Instance));

        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var browser = new HttpClient { BaseAddress = new Uri(address) };
            using var response = await browser.GetAsync("/website/settings?season=classic");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.That(doc.RootElement.TryGetProperty("escrowEnabled", out var escrow), Is.True);
            Assert.That(escrow.ValueKind, Is.EqualTo(expectedKind));
            Assert.That(doc.RootElement.GetProperty("vipEnabled").ValueKind, Is.EqualTo(JsonValueKind.False));
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(folder, true);
        }
    }

    private sealed class StaticJsonHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
    }
}
