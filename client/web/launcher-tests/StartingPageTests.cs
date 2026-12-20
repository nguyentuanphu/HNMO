using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class StartingPageTests
{
    private static StartupSnapshot Snap(StartupStage stage, int percent = 40, LaunchPhase phase = LaunchPhase.StartingServer, bool firstRun = false, string? error = null) =>
        new(stage, percent, phase, "Setting up the game server", TimeSpan.FromSeconds(75.9), firstRun, error);

    [Test]
    public void StartingShowsPercentPhaseAndElapsedSeconds()
    {
        var info = StartingPage.Describe(Snap(StartupStage.Starting), isHost: false);
        Assert.That(info.Percent, Is.EqualTo(40));
        Assert.That(info.Phase, Is.EqualTo("startingServer"));
        Assert.That(info.Ready, Is.False);
        Assert.That(info.Failed, Is.False);
        Assert.That(info.ElapsedSeconds, Is.EqualTo(75));
        Assert.That(info.NextUrl, Is.EqualTo("/"));
    }

    [Test]
    public void StartingNeverShowsOneHundredPercent()
    {
        Assert.That(StartingPage.Describe(Snap(StartupStage.Starting, percent: 100), true).Percent, Is.EqualTo(99));
        Assert.That(StartingPage.Describe(Snap(StartupStage.Starting, percent: -5), true).Percent, Is.EqualTo(0));
    }

    [TestCase((int)StartupStage.Ready)]
    [TestCase((int)StartupStage.Idle)]
    public void ReadyAndIdleAnswerReadyAtOnce(int stageId)
    {
        var stage = (StartupStage)stageId;
        var info = StartingPage.Describe(Snap(stage, percent: 3, phase: LaunchPhase.Preparing), isHost: false);
        Assert.That(info.Ready, Is.True);
        Assert.That(info.Percent, Is.EqualTo(100));
        Assert.That(info.Phase, Is.EqualTo("ready"));
        Assert.That(info.NextUrl, Is.EqualTo("/"));
    }

    [Test]
    public void FirstRunGoesToTheControlPageForTheHostOnly()
    {
        var host = StartingPage.Describe(Snap(StartupStage.Ready, firstRun: true), isHost: true);
        Assert.That(host.NextUrl, Is.EqualTo("/control"));
        Assert.That(host.FirstRun, Is.True);
        var visitor = StartingPage.Describe(Snap(StartupStage.Ready, firstRun: true), isHost: false);
        Assert.That(visitor.NextUrl, Is.EqualTo("/"));
        Assert.That(visitor.FirstRun, Is.False);
    }

    [Test]
    public void FailureShowsTheErrorAndLogFolderToTheHostOnly()
    {
        var snapshot = Snap(StartupStage.Failed, error: @"Could not find C:\secret\initdb.exe");
        var host = StartingPage.Describe(snapshot, isHost: true);
        Assert.That(host.Failed, Is.True);
        Assert.That(host.Ready, Is.False);
        Assert.That(host.Error, Does.Contain("initdb"));
        Assert.That(host.LogHint, Is.EqualTo("save/logs"));
        Assert.That(host.NextUrl, Is.EqualTo("/control"));

        var visitor = StartingPage.Describe(snapshot, isHost: false);
        Assert.That(visitor.Failed, Is.True);
        Assert.That(visitor.Error, Is.Null);
        Assert.That(visitor.LogHint, Is.Null);
        Assert.That(visitor.NextUrl, Is.EqualTo("/"));
    }

    [Test]
    public void TheAnswerHasOnlyTheDocumentedFields()
    {
        var names = typeof(StartingInfo).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).OrderBy(n => n).ToArray();
        Assert.That(names, Is.EqualTo(new[] { "ElapsedSeconds", "Error", "Failed", "FirstRun", "LogHint", "NextUrl", "Percent", "Phase", "Ready", "Text" }));
        var json = System.Text.Json.JsonSerializer.Serialize(StartingPage.Describe(Snap(StartupStage.Starting), false), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.That(json, Does.Contain("\"percent\":40").And.Contain("\"nextUrl\":\"/\"").And.Contain("\"phase\":\"startingServer\""));
    }

    [Test]
    public void EveryPhaseHasAKeyAndTheEntryPagesAreRedirectedOnlyWhileStarting()
    {
        foreach (var phase in Enum.GetValues<LaunchPhase>())
        {
            Assert.That(StartingPage.PhaseKey(phase), Does.Match("^[a-z][A-Za-z]+$"));
        }

        Assert.That(StartingPage.ShouldRedirect(StartupStage.Starting), Is.True);
        foreach (var stage in new[] { StartupStage.Idle, StartupStage.Ready, StartupStage.Failed })
        {
            Assert.That(StartingPage.ShouldRedirect(stage), Is.False);
        }

        foreach (var path in new[] { "/", "/index.html", "/home.html" })
        {
            Assert.That(StartingPage.IsEntryPage(path), Is.True);
        }

        foreach (var path in new[] { "/control", "/starting", "/api/control/status", "/js/main.js", "/health", null })
        {
            Assert.That(StartingPage.IsEntryPage(path), Is.False, path);
        }
    }

    [Test]
    public void TheReporterSnapshotFollowsThePhase()
    {
        var now = new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc);
        using var reporter = new LaunchProgressReporter(new StringWriter(), false, () => now, timer: false);
        reporter.Begin(true);
        reporter.SetPhase(LaunchPhase.CreatingDatabase, "Creating the save game database");
        var (percent, phase, text) = reporter.Snapshot();
        Assert.That(phase, Is.EqualTo(LaunchPhase.CreatingDatabase));
        Assert.That(percent, Is.EqualTo(5));
        Assert.That(text, Is.EqualTo("Creating the save game database"));
        reporter.Complete("HNMO is ready");
        Assert.That(reporter.Snapshot().Percent, Is.EqualTo(100));
    }

    [Test]
    public async Task U4_StartingPage_UsesConfiguredHostNameWithHnmoPrefix_AndKeepsCredits_Async()
    {
        var work = Path.Combine(Path.GetTempPath(), $"hnmo-u4-{Guid.NewGuid():N}");
        var webDir = Path.Combine(work, "web");
        var saveDir = Path.Combine(work, "save");
        var serverDir = Path.Combine(work, "server");
        var pgBin = Path.Combine(work, "postgres", "bin");
        Directory.CreateDirectory(webDir);
        Directory.CreateDirectory(saveDir);
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(pgBin);
        try
        {
            var repoWebPublic = FindRepoFile("client", "web", "public", "starting.html");
            var repoControl = FindRepoFile("client", "web", "public", "control.html");
            var repoControlTs = FindRepoFile("client", "web", "src", "controlPage.ts");
            File.Copy(repoWebPublic, Path.Combine(webDir, "starting.html"));

            // Control page must always keep "Powered by HNMO" + developer disclaimer in footer outside setup card.
            var controlHtml = await File.ReadAllTextAsync(repoControl);
            var footerIdx = controlHtml.IndexOf("<footer", StringComparison.Ordinal);
            Assert.That(footerIdx, Is.GreaterThan(0));
            var footer = controlHtml[footerIdx..];
            Assert.That(footer, Does.Contain("Powered by HNMO, developed by HenryN"));
            Assert.That(footer, Does.Contain("controlFooterDisclaimer"), "control.html must keep developer disclaimer in visible footer outside #hostAccountCard");
            var controlTs = await File.ReadAllTextAsync(repoControlTs);
            Assert.That(controlTs, Does.Contain("haDisclaimerShort").Or.Contain("haDisclaimer"));

            var launcher = new GameLauncher(
                new LauncherOptions { Enabled = false, SavePath = saveDir, ServerPath = serverDir, PostgresPath = pgBin },
                webDir,
                new StubLifetime(),
                NullLogger<GameLauncher>.Instance);

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            await using var app = builder.Build();
            StartingPage.Map(app, launcher, webDir, () => string.Empty);
            await app.StartAsync();

            var baseAddress = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(baseAddress) };

            // Before configured host name: renders generic HNMO is starting + Powered by HNMO, developed by HenryN credit.
            var unconfiguredHtml = await client.GetStringAsync("/starting");
            Assert.That(unconfiguredHtml, Does.Contain("HNMO is starting"));
            Assert.That(unconfiguredHtml, Does.Contain("Powered by HNMO, developed by HenryN"));

            // With configured host realm name in setup-complete.json: renders "HNMO — {realm} is starting" + credit.
            await File.WriteAllTextAsync(Path.Combine(saveDir, "setup-complete.json"), "{\"gameName\":\"StarMU\"}");
            var configuredHtml = await client.GetStringAsync("/starting");
            Assert.That(configuredHtml, Does.Contain("HNMO \u2014 StarMU is starting"));
            Assert.That(configuredHtml, Does.Contain("Powered by HNMO, developed by HenryN"));

            await app.StopAsync();
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Test]
    public void AdminAppRazorStripsHostFragmentInHeadBeforeBlazorLoads()
    {
        var appRazor = File.ReadAllText(FindRepoFile("server", "src", "Web", "AdminPanel", "Components", "App.razor"));
        var headStart = appRazor.IndexOf("<head>", StringComparison.Ordinal);
        var headEnd = appRazor.IndexOf("</head>", StringComparison.Ordinal);
        var blazorScript = appRazor.IndexOf("blazor.web.js", StringComparison.Ordinal);
        Assert.That(headStart, Is.GreaterThanOrEqualTo(0));
        Assert.That(headEnd, Is.GreaterThan(headStart));
        Assert.That(blazorScript, Is.GreaterThan(headEnd));

        var head = appRazor[headStart..headEnd];
        Assert.That(head, Does.Contain("location.hash.startsWith('#host=')"));
        Assert.That(head, Does.Contain("history.replaceState(null, '', location.pathname + location.search)"));
    }

    private static string FindRepoFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(Path.Combine(parts));
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }
}
