using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// A3: once the host account exists, the bridge notes it in <c>host-account-ready.json</c>. With the launcher on,
/// <c>/control</c> redirects to the admin panel's <c>/server-control</c> when the admin panel is up, and serves
/// <c>control-recovery.html</c> when it is down. It never writes <c>setup-complete.json</c>.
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
    /// A3: launcher on, host account exists (noted in <c>host-account-ready.json</c>). <c>/control</c> redirects to
    /// <c>&lt;adminUrl&gt;/server-control</c> while the admin panel is up and serves <c>control-recovery.html</c> once it is down.
    /// </summary>
    [Test]
    public async Task WithTheLauncherOnControlRedirectsToAdminWhenUpAndServesRecoveryWhenDownAsync()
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
        var adminUrl = Address(admin);
        var options = new LauncherOptions { Enabled = true, HostSetupToken = Secret, AdminUrl = adminUrl, SavePath = "save" };
        await using var bridge = await StartAsync(app =>
        {
            ControlEndpoints.Map(app, null, null, options, root, webRoot, new HttpClient(), NullLogger.Instance);

            // The same save folder as Program.cs passes.
            HostAccountEndpoints.Map(app, options, new HttpClient(), Path.Combine(root, "website.key"), Path.GetFullPath(Path.Combine(root, options.SavePath)));
        });
        try
        {
            using var client = HostClient(bridge, allowAutoRedirect: false);

            var state = await client.GetFromJsonAsync<JsonElement>("/api/control/host-account");
            Assert.That(state.GetProperty("hostAccountReady").GetBoolean(), Is.True);
            using (var created = await client.PostAsJsonAsync("/api/control/host-account", new { name = "fictional-host" }))
            {
                Assert.That(created.IsSuccessStatusCode, Is.True);
            }

            using var redirect = await client.GetAsync("/control");
            Assert.That(redirect.StatusCode, Is.EqualTo(HttpStatusCode.Found));
            Assert.That(redirect.Headers.Location?.AbsoluteUri, Is.EqualTo($"{adminUrl.TrimEnd('/')}/server-control"));
            Assert.That(redirect.Headers.CacheControl?.NoStore, Is.True);

            await admin.StopAsync();

            using var recovery = await client.GetAsync("/control");
            Assert.That(recovery.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var page = await recovery.Content.ReadAsStringAsync();
            Assert.That(page, Does.Contain("recovery"));
            Assert.That(page, Does.Not.Contain("full-control"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Test]
    public async Task OnlySetupCompleteMarkerKeepsControlOnFullSetupPageAsync()
    {
        var root = NewRoot();
        var save = Path.Combine(root, "save");
        var webRoot = Path.Combine(root, "public");
        Directory.CreateDirectory(save);
        Directory.CreateDirectory(webRoot);
        await File.WriteAllTextAsync(Path.Combine(save, "setup-complete.json"), "{\"gameName\":\"Test Realm\"}");
        await File.WriteAllTextAsync(Path.Combine(webRoot, "control.html"), "<!doctype html><title>full-control</title>");
        await File.WriteAllTextAsync(Path.Combine(webRoot, "control-recovery.html"), "<!doctype html><title>recovery</title>");
        await using var admin = await StartAsync(app => app.MapGet("/", () => Results.Ok()));
        var options = new LauncherOptions { Enabled = true, HostSetupToken = Secret, AdminUrl = Address(admin), SavePath = "save" };
        await using var bridge = await StartAsync(app =>
            ControlEndpoints.Map(app, null, null, options, root, webRoot, new HttpClient(), NullLogger.Instance));
        try
        {
            using var client = HostClient(bridge, allowAutoRedirect: false);
            using var response = await client.GetAsync("/control");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var page = await response.Content.ReadAsStringAsync();
            Assert.That(page, Does.Contain("full-control"));
            Assert.That(page, Does.Not.Contain("recovery"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Test]
    public void FirstRunUsesHostAccountReadyMarker()
    {
        var root = NewRoot();
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        try
        {
            var launcher = new GameLauncher(
                new LauncherOptions { Enabled = true, SavePath = "save", ServerPath = "server", PostgresPath = "postgres/bin" },
                root,
                new StubLifetime(),
                NullLogger<GameLauncher>.Instance);

            Assert.That(launcher.GetStartupSnapshot().FirstRun, Is.True);

            File.WriteAllText(Path.Combine(save, "setup-complete.json"), "{\"gameName\":\"Test Realm\"}");
            Assert.That(launcher.GetStartupSnapshot().FirstRun, Is.True);

            File.WriteAllText(Path.Combine(save, HostAccountEndpoints.HostAccountReadyFileName), "{\"completedUtc\":\"2026-12-20T00:00:00Z\"}");
            var snapshot = launcher.GetStartupSnapshot();
            Assert.That(snapshot.FirstRun, Is.False);
            Assert.That(StartingPage.Describe(snapshot, isHost: true).NextUrl, Is.EqualTo("/"));

            var readyLines = GameLauncher.ReadyLines(false, "http://localhost:8080/control", "http://localhost:8080/", "http://127.0.0.1:8095", browserOpened: true);
            Assert.That(readyLines.Any(l => l.Contains("finish the setup", StringComparison.OrdinalIgnoreCase) || l.Contains("first run", StringComparison.OrdinalIgnoreCase)), Is.False);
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

    private static HttpClient HostClient(WebApplication bridge, bool allowAutoRedirect = true)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = allowAutoRedirect }) { BaseAddress = new Uri(Address(bridge)) };
        client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);
        return client;
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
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
