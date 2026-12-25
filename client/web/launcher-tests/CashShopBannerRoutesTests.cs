using System.Diagnostics;
using System.Net;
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

/// <summary>The bridge's cash shop banner: from the shared save folder, or from the game server; never an error page.</summary>
[TestFixture]
[NonParallelizable]
public sealed class CashShopBannerRoutesTests
{
    private const string Description = "/api/website/cash-shop-banner";
    private string _folder = null!;

    private string SettingsPath => Path.Combine(this._folder, "save", "hnmo-settings.json");

    [SetUp]
    public void SetUp()
    {
        this._folder = Path.Combine(Path.GetTempPath(), "hnmo-bridge-banner-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(this._folder, "save"));
    }

    [TearDown]
    public void TearDown() => Directory.Delete(this._folder, recursive: true);

    [Test]
    public async Task SharedFolderIsUsedWithoutTheServerAsync()
    {
        await using var bridge = await this.StartBridgeAsync("http://127.0.0.1:1");
        using var client = CreateClient(bridge);
        await AssertNoBannerAsync(client);

        var banner = new CashShopBanner(BuildImage(2000), "/topup.html?a=1");
        CashShopBannerStore.Save(this.SettingsPath, banner);
        foreach (var season in new[] { string.Empty, "?season=season6", "?season=season9", "?season=arena", "?season=classic" })
        {
            using var json = JsonDocument.Parse(await client.GetStringAsync(Description + season));
            Assert.That(json.RootElement.EnumerateObject().Select(p => p.Name), Is.EqualTo(new[] { "hasCustomBanner", "version", "linkPath" }));
            Assert.That(json.RootElement.GetProperty("hasCustomBanner").GetBoolean(), Is.True);
            Assert.That(json.RootElement.GetProperty("version").GetString(), Is.EqualTo(banner.Version));
            Assert.That(json.RootElement.GetProperty("linkPath").GetString(), Is.EqualTo("/topup.html?a=1"));
        }

        using var image = await client.GetAsync($"{Description}/image?v={banner.Version}");
        Assert.That(await image.Content.ReadAsByteArrayAsync(), Is.EqualTo(banner.Image));
        Assert.That(image.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/jpeg"));
        Assert.That(image.Headers.GetValues("X-Content-Type-Options"), Is.EqualTo(new[] { "nosniff" }));
        Assert.That(image.Headers.CacheControl?.MaxAge, Is.EqualTo(TimeSpan.FromMinutes(5)));
        using var old = await client.GetAsync(Description + "/image?v=old");
        Assert.That(old.Headers.CacheControl?.NoCache, Is.True);
    }

    [Test]
    public async Task ServerIsAskedWithoutSharedFolderAsync()
    {
        var picture = BuildImage(2000);
        await using var server = await StartServerAsync("""{"hasCustomBanner":true,"version":"x","linkPath":"/news","more":"text"}""", async context =>
        {
            context.Response.ContentType = "text/html";
            await context.Response.Body.WriteAsync(picture);
        });
        await using var bridge = await this.StartBridgeAsync(AddressOf(server));
        using var client = CreateClient(bridge);

        using var json = JsonDocument.Parse(await client.GetStringAsync(Description));
        Assert.That(json.RootElement.EnumerateObject().Count(), Is.EqualTo(3), "nothing else of the server's answer is passed on");
        Assert.That(json.RootElement.GetProperty("linkPath").GetString(), Is.EqualTo("/news"));
        using var image = await client.GetAsync(Description + "/image");
        Assert.That(await image.Content.ReadAsByteArrayAsync(), Is.EqualTo(picture));
        Assert.That(image.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/jpeg"));
    }

    [Test]
    public async Task LinkToAnotherWebsiteIsNotPassedOnAsync()
    {
        await using var server = await StartServerAsync("""{"hasCustomBanner":true,"version":"x","linkPath":"//other.example.org"}""", context => context.Response.Body.WriteAsync(BuildImage(2000)).AsTask());
        await using var bridge = await this.StartBridgeAsync(AddressOf(server));
        using var client = CreateClient(bridge);
        using var json = JsonDocument.Parse(await client.GetStringAsync(Description));
        Assert.That(json.RootElement.GetProperty("hasCustomBanner").GetBoolean(), Is.True);
        Assert.That(json.RootElement.GetProperty("linkPath").GetString(), Is.Empty);
    }

    [TestCase("page")]
    [TestCase("huge")]
    [TestCase("endless")]
    [TestCase("slow")]
    [TestCase("error")]
    [TestCase("notjson")]
    [TestCase("none")]
    public async Task BadServerAnswerMeansNoBannerAsync(string kind)
    {
        const string yes = """{"hasCustomBanner":true,"version":"x","linkPath":""}""";
        var text = kind switch { "notjson" => "<html>", "none" => "[1]", _ => yes };
        await using var server = await StartServerAsync(text, async context =>
        {
            switch (kind)
            {
                case "page":
                    await context.Response.WriteAsync("<html><script>x</script></html>");
                    break;
                case "huge":
                    await context.Response.Body.WriteAsync(BuildImage(64 * 1024));
                    break;
                case "endless":
                    while (!context.RequestAborted.IsCancellationRequested)
                    {
                        await context.Response.Body.WriteAsync(new byte[8192], context.RequestAborted);
                    }

                    break;
                case "slow":
                    await Task.Delay(TimeSpan.FromSeconds(20), context.RequestAborted);
                    break;
                default:
                    context.Response.StatusCode = 500;
                    break;
            }
        });
        await using var bridge = await this.StartBridgeAsync(AddressOf(server));
        using var client = CreateClient(bridge);
        var watch = Stopwatch.StartNew();
        await AssertNoBannerAsync(client);
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(10)));
    }

    private static async Task AssertNoBannerAsync(HttpClient client)
    {
        using var description = await client.GetAsync(Description);
        Assert.That(description.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var json = JsonDocument.Parse(await description.Content.ReadAsStringAsync());
        Assert.That(json.RootElement.GetProperty("hasCustomBanner").GetBoolean(), Is.False);
        Assert.That(json.RootElement.GetProperty("linkPath").GetString(), Is.Empty);
        using var image = await client.GetAsync(Description + "/image?v=x");
        Assert.That(image.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await image.Content.ReadAsStringAsync(), Is.Empty);
    }

    private static byte[] BuildImage(int length)
    {
        var image = new byte[length];
        new byte[] { 0xFF, 0xD8, 0xFF, 0xC0, 0, 17, 8, 0, CashShopBannerStore.Height, 0, CashShopBannerStore.Width, 3 }.CopyTo(image, 0);
        return image;
    }

    private static string AddressOf(WebApplication app) =>
        app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

    private static HttpClient CreateClient(WebApplication app) => new() { BaseAddress = new Uri(AddressOf(app)) };

    private static async Task<WebApplication> StartServerAsync(string description, Func<HttpContext, Task> image)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.MapGet(Description, () => Results.Text(description, "application/json", Encoding.UTF8));
        app.MapGet(Description + "/image", image);
        await app.StartAsync();
        return app;
    }

    private async Task<WebApplication> StartBridgeAsync(string serverAddress)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        builder.Services.AddRateLimiter(o => o.AddPolicy("per-visitor", _ => RateLimitPartition.GetNoLimiter("test")));
        var app = builder.Build();
        app.UseRateLimiter();
        Website.Map(app, new PortalOptions { ApiBaseUrl = serverAddress, SettingsFilePath = this.SettingsPath }, app.Services.GetRequiredService<IHttpClientFactory>());
        await app.StartAsync();
        return app;
    }
}
