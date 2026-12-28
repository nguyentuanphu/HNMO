using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class NoBrowserOnStartTests
{
    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private static (GameLauncher Launcher, LauncherOptions Options, List<string?> OpenedUrls, string TempDir) CreateLauncher(
        bool noBrowser,
        string? openBrowserUrl,
        bool headlessNoBrowser = false,
        bool hostAccountReady = false,
        bool setupComplete = false,
        string hostSetupToken = "secret-token",
        bool createCorruptDbDir = false)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-nobrowser-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
        if (hostAccountReady)
        {
            File.WriteAllText(Path.Combine(saveDir, HostAccountEndpoints.HostAccountReadyFileName), "{}");
        }

        if (setupComplete)
        {
            File.WriteAllText(Path.Combine(saveDir, "setup-complete.json"), "{}");
        }

        if (createCorruptDbDir)
        {
            var dbDir = Path.Combine(saveDir, "database");
            Directory.CreateDirectory(dbDir);
            File.WriteAllText(Path.Combine(dbDir, "partial.tmp"), "incomplete");
        }

        var options = new LauncherOptions
        {
            Enabled = true,
            SavePath = saveDir,
            ServerPath = Path.Combine(tempDir, "server"),
            PostgresPath = Path.Combine(tempDir, "postgres", "bin"),
            WebPort = 18080,
            ConnectServerPort = FindUnusedLoopbackPort(),
            HostSetupToken = hostSetupToken,
            NoBrowser = noBrowser,
            HeadlessNoBrowser = headlessNoBrowser,
            OpenBrowserUrl = openBrowserUrl,
            SeasonSixEnabled = true,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
        };

        var opened = new List<string?>();
        var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance)
        {
            OpenBrowserForTest = (url, _) =>
            {
                lock (opened)
                {
                    opened.Add(url);
                }

                return true;
            },
        };

        return (launcher, options, opened, tempDir);
    }

    private static int FindUnusedLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void CleanupDir(string tempDir)
    {
        try
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [TestCase(new[] { "--service" }, null, true)]
    [TestCase(new[] { "--contentRoot", "/srv/hnmo", "--SERVICE" }, null, true)]
    [TestCase(new string[0], "1", true)]
    [TestCase(new string[0], " 1 ", true)]
    [TestCase(new string[0], "true", true)]
    [TestCase(new string[0], "TRUE", true)]
    [TestCase(new string[0], "yes", true)]
    [TestCase(new string[0], " Yes ", true)]
    [TestCase(new[] { "--no-browser" }, null, false)]
    [TestCase(new[] { "--No-Browser" }, "0", false)]
    [TestCase(new string[0], null, false)]
    [TestCase(new string[0], "", false)]
    [TestCase(new string[0], "0", false)]
    [TestCase(new string[0], "false", false)]
    [TestCase(new string[0], "no", false)]
    [TestCase(new[] { "--urls", "http://localhost:8080" }, null, false)]
    public void ShouldSuppressBrowserHeadless_MatchesServiceAndEnvOnly(string[] args, string? env, bool expected)
    {
        Assert.That(GameLauncher.ShouldSuppressBrowserHeadless(args, env), Is.EqualTo(expected));
    }

    [TestCase(false, false, false, "http://localhost:8080/", false)]
    [TestCase(false, false, false, null, false)]
    [TestCase(false, false, false, "", false)]
    [TestCase(true, false, false, null, false)]
    [TestCase(true, false, false, "http://localhost:8080/", false)]
    [TestCase(true, false, true, "http://localhost:8080/", false)]
    [TestCase(true, false, true, null, false)]
    [TestCase(false, true, false, "http://localhost:8080/", false)]
    [TestCase(true, true, false, "http://localhost:8080/", false)]
    public void ShouldOpenBrowserOnStart_IsAlwaysFalse_AcrossAllModes(
        bool noBrowser,
        bool headlessNoBrowser,
        bool hostAccountReady,
        string? url,
        bool expected)
    {
        var (launcher, _, _, tempDir) = CreateLauncher(
            noBrowser,
            url,
            headlessNoBrowser: headlessNoBrowser,
            hostAccountReady: hostAccountReady);
        try
        {
            Assert.That(launcher.ShouldOpenBrowserOnStart, Is.EqualTo(expected));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public async Task FirstRun_WithoutHostAccountReady_NeverOpensBrowserOnStartOrFailure()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(
            noBrowser: false,
            openBrowserUrl: "http://localhost:18080/",
            headlessNoBrowser: false,
            hostAccountReady: false,
            setupComplete: false,
            createCorruptDbDir: true);
        try
        {
            Assert.That(launcher.ShouldOpenBrowserOnStart, Is.False);
            var outcome = await launcher.LaunchDetailedUnlockedAsync(CancellationToken.None, openControlOnFailure: true).ConfigureAwait(false);

            Assert.That(outcome.Ok, Is.False);
            Assert.That(opened, Is.Empty);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public async Task TrayFirstRun_WithoutHostAccountReady_NeverOpensBrowserOnFailure()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(
            noBrowser: true,
            openBrowserUrl: null,
            headlessNoBrowser: false,
            hostAccountReady: false,
            createCorruptDbDir: true);
        try
        {
            Assert.That(launcher.ShouldOpenBrowserOnStart, Is.False);
            var outcome = await launcher.LaunchDetailedUnlockedAsync(CancellationToken.None, openControlOnFailure: true).ConfigureAwait(false);

            Assert.That(outcome.Ok, Is.False);
            Assert.That(opened, Is.Empty);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public async Task TraySecondStart_WithHostAccountReady_OpensNothingOnStartReadyOrFailure()
    {
        var (launcher, options, opened, tempDir) = CreateLauncher(
            noBrowser: true,
            openBrowserUrl: null,
            headlessNoBrowser: false,
            hostAccountReady: true,
            createCorruptDbDir: true);
        try
        {
            options.OpenBrowserUrl = "http://localhost:18080/";

            Assert.That(launcher.ShouldOpenBrowserOnStart, Is.False);
            var outcome = await launcher.LaunchDetailedUnlockedAsync(CancellationToken.None, openControlOnFailure: true).ConfigureAwait(false);
            Assert.That(outcome.Ok, Is.False);
            Assert.That(opened, Is.Empty);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public void ReadyLines_FirstRun_PrintsGoogleFirstSignUpUrl_WithNoHostToken()
    {
        var lines = GameLauncher.ReadyLines(
            firstRun: true,
            controlUrl: "http://127.0.0.1:8095/create-host-account",
            playUrl: "http://localhost:8080/",
            adminUrl: "http://127.0.0.1:8095",
            browserOpened: false);

        var joined = string.Join("\n", lines);
        Assert.That(joined, Does.Contain("No browser opened by itself"));
        Assert.That(joined, Does.Contain("http://127.0.0.1:8095/create-host-account"));
        Assert.That(joined, Does.Contain("Google-first"));
        Assert.That(joined, Does.Not.Contain("#host="));
    }

    [Test]
    public void StripHostToken_RemovesHostFragmentsFromFileAndConsoleLogs()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-log-hygiene-{Guid.NewGuid():N}");
        var logsDir = Path.Combine(tempDir, "save", "logs");
        Directory.CreateDirectory(logsDir);
        try
        {
            using (var fileProvider = new LauncherFileLoggerProvider(logsDir))
            {
                var fileLogger = fileProvider.CreateLogger("GameLauncher");
                fileLogger.LogInformation("Opening http://127.0.0.1:8080/control#host=top-secret-token-123 for host");
                fileLogger.LogError(
                    new InvalidOperationException("Failed on http://127.0.0.1:8095/create-host-account#host=another-secret"),
                    "Error");
            }

            var logText = File.ReadAllText(Path.Combine(logsDir, "launcher.log"));
            Assert.That(logText, Does.Not.Contain("#host="));
            Assert.That(logText, Does.Not.Contain("top-secret-token-123"));
            Assert.That(logText, Does.Not.Contain("another-secret"));
            Assert.That(logText, Does.Contain("http://127.0.0.1:8080/control"));

            using var sw = new StringWriter();
            using var consoleProvider = new LauncherConsoleLoggerProvider(() => null, interactive: false, sw);
            var consoleLogger = consoleProvider.CreateLogger("GameLauncher");
            consoleLogger.LogInformation("Console url http://127.0.0.1:8080/starting#host=console-secret");
            var consoleText = sw.ToString();
            Assert.That(consoleText, Does.Not.Contain("#host="));
            Assert.That(consoleText, Does.Not.Contain("console-secret"));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public void ConsoleWindow_FirstRunAndSecondStart_BuildsCorrectUrls_AndReadyLinesNeverContainToken()
    {
        Assert.That(
            GameLauncher.BuildConsoleAdminUrl("http://127.0.0.1:8096", firstRun: true, hostToken: " secret-tok "),
            Is.EqualTo("http://127.0.0.1:8096/create-host-account#host=secret-tok"));
        Assert.That(
            GameLauncher.BuildConsoleAdminUrl("http://127.0.0.1:8096", firstRun: false, hostToken: "secret-tok"),
            Is.EqualTo("http://127.0.0.1:8096/server-control"));

        var lines = GameLauncher.ReadyLines(
            firstRun: true,
            controlUrl: "http://127.0.0.1:8096/create-host-account",
            playUrl: "http://localhost:8080/",
            adminUrl: "http://127.0.0.1:8096",
            browserOpened: true,
            consoleShortcutAvailable: true);
        var joined = string.Join("\n", lines);
        Assert.That(joined, Does.Contain("Press O"));
        Assert.That(joined, Does.Contain("Nhấn phím O"));
        Assert.That(joined, Does.Not.Contain("#host="));
    }

    [Test]
    public void HandleConsoleOpenShortcut_OpensFirstRunWithToken_AndSecondStartWithoutToken()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-console-open-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
        try
        {
            var opened = new List<string?>();
            Program.HandleConsoleOpenShortcut(
                "http://127.0.0.1:8097",
                saveDir,
                "console-host-secret",
                (url, _) =>
                {
                    opened.Add(url);
                    return true;
                },
                NullLogger.Instance);
            Assert.That(opened, Is.EqualTo(new[] { "http://127.0.0.1:8097/create-host-account#host=console-host-secret" }));

            File.WriteAllText(Path.Combine(saveDir, HostAccountEndpoints.HostAccountReadyFileName), "{}");
            opened.Clear();
            Program.HandleConsoleOpenShortcut(
                "http://127.0.0.1:8097",
                saveDir,
                "console-host-secret",
                (url, _) =>
                {
                    opened.Add(url);
                    return true;
                },
                NullLogger.Instance);
            Assert.That(opened, Is.EqualTo(new[] { "http://127.0.0.1:8097/server-control" }));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }
}
