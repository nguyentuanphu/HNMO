using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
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

    [TestCase(false, false, false, "http://localhost:8080/", true)]
    [TestCase(false, false, false, null, false)]
    [TestCase(false, false, false, "", false)]
    [TestCase(true, false, false, null, true)]
    [TestCase(true, false, false, "http://localhost:8080/", true)]
    [TestCase(true, false, true, "http://localhost:8080/", false)]
    [TestCase(true, false, true, null, false)]
    [TestCase(false, true, false, "http://localhost:8080/", false)]
    [TestCase(true, true, false, "http://localhost:8080/", false)]
    public void ShouldOpenBrowserOnStart_HonorsTrayFirstRunAndHeadlessFlags(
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
    public async Task TrayFirstRun_WithoutHostAccountReady_OpensStartingPageWithHostSecretOnce()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(
            noBrowser: true,
            openBrowserUrl: null,
            headlessNoBrowser: false,
            hostAccountReady: false,
            setupComplete: true);
        try
        {
            Assert.That(launcher.ShouldOpenBrowserOnStart, Is.True);
            launcher.OpenStartingPageOnce();
            launcher.OpenStartingPageOnce();
            Assert.That(await launcher.EarlyOpenSucceededAsync().ConfigureAwait(false), Is.True);
            Assert.That(opened, Is.EqualTo(new[] { "http://localhost:18080/starting#host=secret-token" }));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public async Task TrayFirstRun_ReadyPath_OpensControlWithHostSecretEvenWithoutOpenBrowserUrlOrWhenSetupCompleteExists()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(
            noBrowser: true,
            openBrowserUrl: null,
            headlessNoBrowser: false,
            hostAccountReady: false,
            setupComplete: true);
        try
        {
            var openedResult = await launcher.OpenReadyBrowserIfNeededAsync(
                openControlOnFailure: true,
                firstRun: false,
                target: null).ConfigureAwait(false);

            Assert.That(openedResult, Is.True);
            Assert.That(opened, Is.EqualTo(new[] { "http://localhost:18080/control#host=secret-token" }));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public async Task TrayFirstRun_OnFailure_OpensControlWithHostSecretOnce()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(
            noBrowser: true,
            openBrowserUrl: null,
            headlessNoBrowser: false,
            hostAccountReady: false,
            createCorruptDbDir: true);
        try
        {
            var outcome = await launcher.LaunchDetailedUnlockedAsync(CancellationToken.None, openControlOnFailure: true).ConfigureAwait(false);

            Assert.That(outcome.Ok, Is.False);
            Assert.That(opened, Is.EqualTo(new[] { "http://localhost:18080/control#host=secret-token" }));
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
            // Simulate runtime mutation of OpenBrowserUrl (e.g., ControlEndpoints.cs).
            options.OpenBrowserUrl = "http://localhost:18080/";

            Assert.That(launcher.ShouldOpenBrowserOnStart, Is.False);
            launcher.OpenStartingPageOnce();
            Assert.That(await launcher.EarlyOpenSucceededAsync().ConfigureAwait(false), Is.False);

            var readyOpened = await launcher.OpenReadyBrowserIfNeededAsync(
                openControlOnFailure: true,
                firstRun: true,
                target: "http://localhost:18080/control").ConfigureAwait(false);
            Assert.That(readyOpened, Is.False);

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
    public async Task HeadlessFirstRun_WithoutHostAccountReady_OpensNothingOnStartReadyOrFailure()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(
            noBrowser: false,
            openBrowserUrl: "http://localhost:18080/",
            headlessNoBrowser: true,
            hostAccountReady: false,
            createCorruptDbDir: true);
        try
        {
            Assert.That(launcher.ShouldOpenBrowserOnStart, Is.False);
            launcher.OpenStartingPageOnce();
            Assert.That(await launcher.EarlyOpenSucceededAsync().ConfigureAwait(false), Is.False);

            var readyOpened = await launcher.OpenReadyBrowserIfNeededAsync(
                openControlOnFailure: true,
                firstRun: true,
                target: "http://localhost:18080/control").ConfigureAwait(false);
            Assert.That(readyOpened, Is.False);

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
    public async Task PlainWindowOrUnix_WithNullUrl_DoesNotOpenBrowser()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(noBrowser: false, openBrowserUrl: null);
        try
        {
            launcher.OpenStartingPageOnce();
            Assert.That(await launcher.EarlyOpenSucceededAsync().ConfigureAwait(false), Is.False);

            var readyOpened = await launcher.OpenReadyBrowserIfNeededAsync(
                openControlOnFailure: true,
                firstRun: true,
                target: "http://localhost:18080/control").ConfigureAwait(false);
            Assert.That(readyOpened, Is.False);
            Assert.That(opened, Is.Empty);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public async Task PlainWindowOrUnix_WhenEnabled_OpensStartingPageExactlyOnce()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(noBrowser: false, openBrowserUrl: "http://localhost:18080/");
        try
        {
            launcher.OpenStartingPageOnce();
            launcher.OpenStartingPageOnce();
            Assert.That(await launcher.EarlyOpenSucceededAsync().ConfigureAwait(false), Is.True);
            Assert.That(opened, Has.Count.EqualTo(1));
            Assert.That(opened[0], Is.EqualTo("http://localhost:18080/starting#host=secret-token"));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public async Task PlainWindowOrUnix_OnFailure_OpensControlWithHostSecret()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(
            noBrowser: false,
            openBrowserUrl: "http://localhost:18080/",
            createCorruptDbDir: true);
        try
        {
            var outcome = await launcher.LaunchDetailedUnlockedAsync(CancellationToken.None, openControlOnFailure: true).ConfigureAwait(false);

            Assert.That(outcome.Ok, Is.False);
            Assert.That(opened, Is.EqualTo(new[] { "http://localhost:18080/control#host=secret-token" }));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }
}
