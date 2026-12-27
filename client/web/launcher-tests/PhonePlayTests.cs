using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

/// <summary>The addresses for phones: who is told which one, and the host's switch for the Tailscale address.</summary>
[TestFixture]
[NonParallelizable]
public sealed class PhonePlayTests
{
    private static readonly string Secret = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));

    /// <summary>Each address has a picture; an address of this computer itself is never offered to a phone.</summary>
    [Test]
    public void AddressesForPhones()
    {
        var both = PhonePlay.Create(8080, "10.0.0.5", "100.64.0.9");
        Assert.That(both.Select(a => (a.Kind, a.Url)), Is.EqualTo(new[] { ("home", "http://10.0.0.5:8080/"), ("tailscale", "http://100.64.0.9:8080/") }));
        foreach (var address in both)
        {
            Assert.That(Convert.FromBase64String(address.QrPng).AsSpan(1, 3).ToArray(), Is.EqualTo("PNG"u8.ToArray()), address.Kind);
        }

        Assert.That(PhonePlay.Create(80, "10.0.0.5", null).Single().Url, Is.EqualTo("http://10.0.0.5/"));
        Assert.That(PhonePlay.Create(8080, "127.0.0.1", null), Is.Empty);
        Assert.That(PhonePlay.Create(8080, null, null), Is.Empty);
    }

    /// <summary>The home address only for the home network, the Tailscale address only while the host shows it.</summary>
    /// <param name="isInHomeNetwork">Whether the player is in the home network.</param>
    /// <param name="showTailscale">The host's switch.</param>
    /// <param name="expected">What the player is told.</param>
    [TestCase(false, false, "")]
    [TestCase(true, false, "home")]
    [TestCase(false, true, "tailscale")]
    [TestCase(true, true, "home,tailscale")]
    public void WhatAPlayerIsTold(bool isInHomeNetwork, bool showTailscale, string expected)
    {
        var told = PhonePlay.ForPlayer(PhonePlay.Create(8080, "10.0.0.5", "100.64.0.9"), isInHomeNetwork, showTailscale);
        Assert.That(string.Join(',', told.Select(a => a.Kind)), Is.EqualTo(expected));
    }

    /// <summary>A tunnel or proxy on the host's computer makes everybody look local; nobody counts then.</summary>
    /// <param name="address">The address of the connection.</param>
    /// <param name="header">A header of a proxy.</param>
    /// <param name="expected">Whether the player is in the home network.</param>
    [TestCase("10.0.0.7", null, true)]
    [TestCase("::ffff:10.0.0.7", null, true)]
    [TestCase("127.0.0.1", null, true)]
    [TestCase("100.64.0.7", null, false)]
    [TestCase("203.0.113.7", null, false)]
    [TestCase("127.0.0.1", "X-Forwarded-For", false)]
    [TestCase("10.0.0.7", "CF-Connecting-IP", false)]
    [TestCase("10.0.0.7", "Forwarded", false)]
    public void WhoIsInTheHomeNetwork(string address, string? header, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(address);
        if (header is not null)
        {
            context.Request.Headers[header] = "203.0.113.7";
        }

        Assert.That(PhonePlay.IsInHomeNetwork(context), Is.EqualTo(expected));
    }

    /// <summary>The switch needs the host's token, keeps the other settings, and is seen by the next request of a launcher.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheSwitchOfTheHostAsync()
    {
        var root = Directory.CreateTempSubdirectory("hnmo-phone-play-").FullName;
        var saveDir = Directory.CreateDirectory(Path.Combine(root, "save")).FullName;
        var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");
        HostSettingsStore.Save(settingsPath, new HostSettings { WelcomeCoins = 25, Brand = new HostBrandSettings { Name = "Emerald MU" } });
        try
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(o => o.AddPolicy("per-visitor", _ => RateLimitPartition.GetNoLimiter("test")));
            await using var app = builder.Build();
            app.UseRateLimiter();
            var http = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
            var portalOptions = new PortalOptions { ApiBaseUrl = "http://127.0.0.1:1", SettingsFilePath = settingsPath };
            Portal.Map(app, new Portal(portalOptions, root, http, Microsoft.Extensions.Logging.Abstractions.NullLogger<Portal>.Instance));
            ControlEndpoints.Map(
                app,
                null,
                null,
                new LauncherOptions { HostSetupToken = Secret, SavePath = saveDir, SettingsFilePath = settingsPath, AdminUrl = "http://127.0.0.1:1" },
                root,
                root,
                http,
                Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
                portalOptions);
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };

            Assert.That(await KindsAsync(client), Has.None.EqualTo("tailscale"), "off by default");
            using (var refused = await client.PostAsJsonAsync("/api/control/host-window/show-tailscale", new { enabled = true }))
            {
                Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }

            client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);
            foreach (var enabled in new[] { true, false })
            {
                using var answer = await client.PostAsJsonAsync("/api/control/host-window/show-tailscale", new { enabled });
                Assert.That(answer.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var saved = HostSettingsStore.LoadOrCreateStrict(settingsPath);
                Assert.That((saved.ShowTailscaleToPlayers, saved.WelcomeCoins), Is.EqualTo((enabled, 25)));

                using var summary = JsonDocument.Parse(await client.GetStringAsync("/api/control/host-window/summary"));
                Assert.That(summary.RootElement.GetProperty("showTailscaleToPlayers").GetBoolean(), Is.EqualTo(enabled));
                var hasTailscale = summary.RootElement.GetProperty("phonePlay").EnumerateArray().Any(a => a.GetProperty("kind").GetString() == "tailscale");
                Assert.That((await KindsAsync(client)).Contains("tailscale"), Is.EqualTo(enabled && hasTailscale));
                Assert.That(await KindsAsync(client, "X-Forwarded-For"), Has.None.EqualTo("home"));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<List<string?>> KindsAsync(HttpClient client, string? header = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/website/launcher-info");
        if (header is not null)
        {
            request.Headers.Add(header, "203.0.113.7");
        }

        using var answer = await client.SendAsync(request);
        using var info = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
        Assert.That(info.RootElement.GetProperty("phonePlayAllowed").GetBoolean(), Is.True);
        return info.RootElement.TryGetProperty("phonePlay", out var list) ? [.. list.EnumerateArray().Select(a => a.GetProperty("kind").GetString())] : [];
    }
}
