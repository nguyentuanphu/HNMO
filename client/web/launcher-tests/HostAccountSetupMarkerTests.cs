using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// K1: once the host account exists, the bridge notes it in <c>host-account-ready.json</c>, so /control shows the Control
/// tools even while the admin panel is down. It must never write <c>setup-complete.json</c>: with the launcher on, that file
/// makes /control serve the small recovery page, and a packaged install would lose its full Control page.
/// </summary>
[TestFixture]
public class HostAccountSetupMarkerTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [TestCase(true, false, true, TestName = "AnExistingAccountIsNotedAsReady")]
    [TestCase(true, true, false, TestName = "AFreshInstallStaysOnTheFirstRunSteps")]
    [TestCase(false, false, false, TestName = "ADatabaseThatIsNotReadyNotesNothing")]
    public async Task TheStatusNotesTheAccountOnlyWhenItExistsAsync(bool databaseReady, bool needsFirstAccount, bool expectReady)
    {
        var root = NewRoot();
        var save = Path.Combine(root, "save");
        await using var admin = await StartAsync(app => app.MapGet("/api/host-setup/first-account", () => Results.Json(new { databaseReady, needsFirstAccount })));
        await using var bridge = await StartAsync(app => HostAccountEndpoints.Map(
            app,
            new LauncherOptions { HostSetupToken = Secret, AdminUrl = Address(admin) },
            new HttpClient(),
            Path.Combine(root, "website.key"),
            save));
        try
        {
            using var client = HostClient(bridge);

            var state = await client.GetFromJsonAsync<JsonElement>("/api/control/host-account");

            Assert.That(state.GetProperty("hostAccountReady").GetBoolean(), Is.EqualTo(expectReady));
            Assert.That(state.GetProperty("setupComplete").GetBoolean(), Is.False);
            Assert.That(File.Exists(Path.Combine(save, HostAccountEndpoints.HostAccountReadyFileName)), Is.EqualTo(expectReady));
            Assert.That(File.Exists(Path.Combine(save, "setup-complete.json")), Is.False);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Test]
    public async Task MakingTheHostAccountNotesItAsReadyAsync()
    {
        var root = NewRoot();
        var save = Path.Combine(root, "save");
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
            save));
        try
        {
            using var client = HostClient(bridge);

            var before = await client.GetFromJsonAsync<JsonElement>("/api/control/host-account");
            Assert.That(before.GetProperty("hostAccountReady").GetBoolean(), Is.False);

            using var created = await client.PostAsJsonAsync("/api/control/host-account", new { name = "fictional-host" });
            Assert.That(created.IsSuccessStatusCode, Is.True);
            Assert.That(File.Exists(Path.Combine(save, HostAccountEndpoints.HostAccountReadyFileName)), Is.True);
            Assert.That(File.Exists(Path.Combine(save, "setup-complete.json")), Is.False);
        }
        finally
        {
            TryDelete(root);
        }
    }

    /// <summary>
    /// The review case: launcher on, host account exists (seen by the status and made through the bridge). /control must
    /// still serve the full control.html, not control-recovery.html.
    /// </summary>
    [Test]
    public async Task WithTheLauncherOnControlStaysTheFullPageOnceTheAccountExistsAsync()
    {
        var root = NewRoot();
        var webRoot = Path.Combine(root, "public");
        Directory.CreateDirectory(webRoot);
        await File.WriteAllTextAsync(Path.Combine(webRoot, "control.html"), "<!doctype html><title>full-control</title>");
        await File.WriteAllTextAsync(Path.Combine(webRoot, "control-recovery.html"), "<!doctype html><title>recovery</title>");
        await using var admin = await StartAsync(app =>
        {
            app.MapGet("/api/host-setup/first-account", () => Results.Json(new { databaseReady = true, needsFirstAccount = false }));
            app.MapPost("/api/host-setup/first-account", () => Results.Json(new { created = true }));
        });
        var options = new LauncherOptions { Enabled = true, HostSetupToken = Secret, AdminUrl = Address(admin), SavePath = "save" };
        await using var bridge = await StartAsync(app =>
        {
            ControlEndpoints.Map(app, null, null, options, root, webRoot, new HttpClient(), NullLogger.Instance);

            // The same save folder as Program.cs passes.
            HostAccountEndpoints.Map(app, options, new HttpClient(), Path.Combine(root, "website.key"), Path.GetFullPath(Path.Combine(root, options.SavePath)));
        });
        try
        {
            using var client = HostClient(bridge);

            var state = await client.GetFromJsonAsync<JsonElement>("/api/control/host-account");
            Assert.That(state.GetProperty("hostAccountReady").GetBoolean(), Is.True);
            using (var created = await client.PostAsJsonAsync("/api/control/host-account", new { name = "fictional-host" }))
            {
                Assert.That(created.IsSuccessStatusCode, Is.True);
            }

            var page = await client.GetStringAsync("/control");
            Assert.That(page, Does.Contain("full-control"));
            Assert.That(page, Does.Not.Contain("recovery"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Test]
    public async Task SetupEndpointSavesOptionalGameAddressAndRejectsInvalidValuesAsync()
    {
        var root = NewRoot();
        var webRoot = Path.Combine(root, "public");
        Directory.CreateDirectory(webRoot);
        var options = new LauncherOptions { Enabled = true, HostSetupToken = Secret, SavePath = "save" };
        await using var bridge = await StartAsync(app =>
            ControlEndpoints.Map(app, null, null, options, root, webRoot, new HttpClient(), NullLogger.Instance));
        try
        {
            using var client = HostClient(bridge);

            using var bad = await client.PostAsJsonAsync("/api/control/setup", new
            {
                gameName = "HNMO",
                publicAddress = "localhost",
                webPort = 8080,
                adminPort = 8095,
                connectServerPort = 44406,
                databasePort = 5432,
                language = "en",
                gameAddress = "http://bad.example",
                gameAddressRefreshSeconds = 300,
            });
            Assert.That((int)bad.StatusCode, Is.EqualTo(400));

            using var ok = await client.PostAsJsonAsync("/api/control/setup", new
            {
                gameName = "HNMO",
                publicAddress = "play.example.com",
                webPort = 8080,
                adminPort = 8095,
                connectServerPort = 44406,
                databasePort = 5432,
                language = "en",
                gameAddress = " play.example.com ",
                gameAddressRefreshSeconds = 60,
            });
            Assert.That(ok.IsSuccessStatusCode, Is.True);
            Assert.That(options.GameAddress, Is.EqualTo("play.example.com"));
            Assert.That(options.GameAddressRefreshSeconds, Is.EqualTo(60));

            var settingsPath = Path.Combine(root, "save", "hnmo-settings.json");
            using var settingsDoc = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath));
            Assert.That(settingsDoc.RootElement.GetProperty("GameAddress").GetString(), Is.EqualTo("play.example.com"));
            Assert.That(settingsDoc.RootElement.GetProperty("GameAddressRefreshSeconds").GetInt32(), Is.EqualTo(60));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static string NewRoot() => Path.Combine(Path.GetTempPath(), "hnmo-k1-ready-" + Guid.NewGuid().ToString("N"));

    private static void TryDelete(string root)
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }

    private static HttpClient HostClient(WebApplication bridge)
    {
        var client = new HttpClient { BaseAddress = new Uri(Address(bridge)) };
        client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);
        return client;
    }

    private static string Address(WebApplication app)
        => app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

    private static async Task<WebApplication> StartAsync(Action<WebApplication> map)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        var app = builder.Build();
        map(app);
        await app.StartAsync();
        return app;
    }
}
