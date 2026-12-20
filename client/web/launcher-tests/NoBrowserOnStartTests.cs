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
        string hostSetupToken = "secret-token",
        bool createCorruptDbDir = false)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-nobrowser-{Guid.NewGuid():N}");
        var saveDir = Path.Combine(tempDir, "save");
        Directory.CreateDirectory(saveDir);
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

    [TestCase(new[] { "--no-browser" }, null, true)]
    [TestCase(new[] { "--No-Browser" }, null, true)]
    [TestCase(new[] { "--service" }, null, true)]
    [TestCase(new[] { "--contentRoot", "/srv/hnmo", "--SERVICE" }, null, true)]
    [TestCase(new string[0], "1", true)]
    [TestCase(new string[0], " 1 ", true)]
    [TestCase(new string[0], "true", true)]
    [TestCase(new string[0], "TRUE", true)]
    [TestCase(new string[0], "yes", true)]
    [TestCase(new string[0], " Yes ", true)]
    [TestCase(new string[0], null, false)]
    [TestCase(new string[0], "", false)]
    [TestCase(new string[0], "0", false)]
    [TestCase(new string[0], "false", false)]
    [TestCase(new string[0], "no", false)]
    [TestCase(new[] { "--urls", "http://localhost:8080" }, null, false)]
    public void ShouldSuppressBrowser_MatchesFlagsAndEnv(string[] args, string? env, bool expected)
    {
        Assert.That(GameLauncher.ShouldSuppressBrowser(args, env), Is.EqualTo(expected));
    }

    [TestCase(false, "http://localhost:8080/", true)]
    [TestCase(false, null, false)]
    [TestCase(false, "", false)]
    [TestCase(true, "http://localhost:8080/", false)]
    public void ShouldOpenBrowserOnStart_HonorsNoBrowserAndUrl(bool noBrowser, string? url, bool expected)
    {
        var (launcher, _, _, tempDir) = CreateLauncher(noBrowser, url);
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
    public async Task OpenStartingPageOnce_WithNullUrl_DoesNotOpenBrowser()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(noBrowser: false, openBrowserUrl: null);
        try
        {
            launcher.OpenStartingPageOnce();
            Assert.That(await launcher.EarlyOpenSucceededAsync().ConfigureAwait(false), Is.False);
            Assert.That(opened, Is.Empty);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public async Task OpenStartingPageOnce_WithNoBrowserTrue_DoesNotOpenBrowserEvenWithUrl()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(noBrowser: true, openBrowserUrl: "http://localhost:18080/");
        try
        {
            launcher.OpenStartingPageOnce();
            Assert.That(await launcher.EarlyOpenSucceededAsync().ConfigureAwait(false), Is.False);
            Assert.That(opened, Is.Empty);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public async Task OpenStartingPageOnce_WhenEnabled_OpensStartingPageExactlyOnce()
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

    [TestCase(true, "http://localhost:18080/", false, 0)]
    [TestCase(false, null, false, 0)]
    [TestCase(false, "http://localhost:18080/", true, 1)]
    public async Task OpenReadyBrowserIfNeededAsync_FirstRun_HonorsSuppression(
        bool noBrowser,
        string? openBrowserUrl,
        bool expectedOpened,
        int expectedCount)
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(noBrowser, openBrowserUrl);
        try
        {
            var openedResult = await launcher.OpenReadyBrowserIfNeededAsync(
                openControlOnFailure: true,
                firstRun: true,
                target: "http://localhost:18080/control").ConfigureAwait(false);

            Assert.That(openedResult, Is.EqualTo(expectedOpened));
            Assert.That(opened, Has.Count.EqualTo(expectedCount));
            if (expectedCount == 1)
            {
                Assert.That(opened[0], Is.EqualTo("http://localhost:18080/control#host=secret-token"));
            }
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [TestCase(true, "http://localhost:18080/", 0)]
    [TestCase(false, null, 0)]
    [TestCase(false, "http://localhost:18080/", 1)]
    public async Task LaunchDetailedUnlockedAsync_OnFailure_HonorsSuppression(
        bool noBrowser,
        string? openBrowserUrl,
        int expectedCount)
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(noBrowser, openBrowserUrl, createCorruptDbDir: true);
        try
        {
            var outcome = await launcher.LaunchDetailedUnlockedAsync(CancellationToken.None, openControlOnFailure: true).ConfigureAwait(false);

            Assert.That(outcome.Ok, Is.False);
            Assert.That(opened, Has.Count.EqualTo(expectedCount));
            if (expectedCount == 1)
            {
                Assert.That(opened[0], Is.EqualTo("http://localhost:18080/control#host=secret-token"));
            }
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }
}
