using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[NonParallelizable]
public sealed class HostMediaRoutesTests
{
    [Test]
    public async Task BrandPackStaysOffByDefaultAndServesVerifiedAssetsWhenEnabledAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-host-media-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(save, "hub-brain"));
        File.WriteAllText(Path.Combine(save, "hnmo-settings.json"), "{}");

        File.WriteAllText(
            Path.Combine(save, "hub-brain", "brand-pack.json"),
            """
            HNMO-BRAND-PACK-V1
            {"serverName":"HNMO Host","tagline":{"en":"Welcome","vi":"Chào mừng"},"assets":[{"slot":"logo","url":"https://download.hnmo.au/brand/logo.png","sha256":"abc"},{"slot":"web_bg","url":"https://evil.example/bg.png","sha256":"def"}]}
            ---SIG---
            dummy
            """);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(o => o.AddFixedWindowLimiter("read", opt =>
        {
            opt.PermitLimit = 100;
            opt.Window = TimeSpan.FromMinutes(1);
        }));
        await using var app = builder.Build();
        app.UseRateLimiter();
        HostMediaRoutes.Map(app, new PortalOptions { SettingsFilePath = Path.Combine(save, "hnmo-settings.json") }, "read");
        await app.StartAsync().ConfigureAwait(false);
        var port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port;
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

        try
        {
            using var offBrand = await http.GetFromJsonAsync<JsonDocument>("/api/website/brand-pack").ConfigureAwait(false);
            Assert.That(offBrand!.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
            Assert.That(offBrand.RootElement.GetProperty("assets").GetArrayLength(), Is.EqualTo(0));

            HostMediaRoutes.OverrideFeatureForTests = key => key == "hub-brain:cloud-brand-studio";

            using var onBrand = await http.GetFromJsonAsync<JsonDocument>("/api/website/brand-pack").ConfigureAwait(false);
            Assert.That(onBrand!.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(onBrand.RootElement.GetProperty("serverName").GetString(), Is.EqualTo("HNMO Host"));
            Assert.That(onBrand.RootElement.GetProperty("assets").GetArrayLength(), Is.EqualTo(1));
            Assert.That(onBrand.RootElement.GetProperty("assets")[0].GetProperty("slot").GetString(), Is.EqualTo("logo"));
        }
        finally
        {
            HostMediaRoutes.OverrideFeatureForTests = null;
            await app.StopAsync().ConfigureAwait(false);
            Directory.Delete(root, recursive: true);
        }
    }
}
