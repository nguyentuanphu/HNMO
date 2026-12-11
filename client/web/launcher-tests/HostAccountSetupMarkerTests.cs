using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

/// <summary>
/// K1: <c>setup-complete.json</c> decides whether /control shows the first-run steps or the Control tools.
/// A new install gets it when the host account is made; an install from before K1 already has its account
/// and gets it the first time the admin panel says so.
/// </summary>
[TestFixture]
public class HostAccountSetupMarkerTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [TestCase(true, false, true, TestName = "AnExistingAccountMarksSetupComplete")]
    [TestCase(true, true, false, TestName = "AFreshInstallStaysOnTheFirstRunSteps")]
    [TestCase(false, false, false, TestName = "ADatabaseThatIsNotReadyMarksNothing")]
    public async Task TheStatusMarksSetupOnlyWhenTheAccountExistsAsync(bool databaseReady, bool needsFirstAccount, bool expectMarker)
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-k1-marker-" + Guid.NewGuid().ToString("N"));
        var marker = Path.Combine(root, "save", "setup-complete.json");
        await using var admin = await StartAsync(app => app.MapGet("/api/host-setup/first-account", () => Results.Json(new { databaseReady, needsFirstAccount })));
        await using var bridge = await StartAsync(app => HostAccountEndpoints.Map(
            app,
            new LauncherOptions { HostSetupToken = Secret, AdminUrl = Address(admin) },
            new HttpClient(),
            Path.Combine(root, "website.key"),
            marker));
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Address(bridge)) };
            client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);

            var state = await client.GetFromJsonAsync<JsonElement>("/api/control/host-account");

            Assert.That(state.GetProperty("setupComplete").GetBoolean(), Is.EqualTo(expectMarker));
            Assert.That(File.Exists(marker), Is.EqualTo(expectMarker));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Test]
    public async Task MakingTheHostAccountMarksSetupCompleteAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-k1-marker-" + Guid.NewGuid().ToString("N"));
        var marker = Path.Combine(root, "save", "setup-complete.json");
        await using var admin = await StartAsync(app =>
        {
            app.MapGet("/api/host-setup/first-account", () => Results.Json(new { databaseReady = true, needsFirstAccount = true }));
            app.MapPost("/api/host-setup/first-account", () => Results.Json(new { created = true }));
        });
        await using var bridge = await StartAsync(app => HostAccountEndpoints.Map(
            app,
            new LauncherOptions { HostSetupToken = Secret, AdminUrl = Address(admin) },
            new HttpClient(),
            Path.Combine(root, "website.key"),
            marker));
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(Address(bridge)) };
            client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);

            var before = await client.GetFromJsonAsync<JsonElement>("/api/control/host-account");
            Assert.That(before.GetProperty("setupComplete").GetBoolean(), Is.False);
            Assert.That(File.Exists(marker), Is.False);

            using var created = await client.PostAsJsonAsync("/api/control/host-account", new { name = "fictional-host" });
            Assert.That(created.IsSuccessStatusCode, Is.True);
            Assert.That(File.Exists(marker), Is.True);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static string Address(WebApplication app)
        => app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

    private static async Task<WebApplication> StartAsync(Action<WebApplication> map)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        map(app);
        await app.StartAsync();
        return app;
    }
}
