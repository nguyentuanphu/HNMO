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
    public async Task TrayFirstRun_WithoutHostAccountReady_AndSetupComplete_OpensStartingPageWithHostSecretOnce()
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
    public async Task TrayFirstRun_WhenEarlyOpenFails_ReadyPathStillOpensHostAccountSetup()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(
            noBrowser: true,
            openBrowserUrl: null,
            headlessNoBrowser: false,
            hostAccountReady: false,
            setupComplete: true);
        var attempts = 0;
        launcher.OpenBrowserForTest = (url, _) =>
        {
            attempts++;
            if (attempts == 1)
            {
                return false;
            }

            opened.Add(url);
            return true;
        };
        try
        {
            launcher.OpenStartingPageOnce();
            Assert.That(await launcher.EarlyOpenSucceededAsync().ConfigureAwait(false), Is.False);

            var readyOpened = await launcher.OpenReadyBrowserIfNeededAsync(
                openControlOnFailure: true,
                firstRun: true,
                target: null).ConfigureAwait(false);
            Assert.That(readyOpened, Is.True);
            Assert.That(opened, Is.EqualTo(new[] { "http://127.0.0.1:8095/create-host-account#host=secret-token" }));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public async Task TrayFirstRun_WithoutHostAccountReady_AndNoSetupComplete_OpensStartingPageWithHostSecretOnce()
    {
        var (launcher, _, opened, tempDir) = CreateLauncher(
            noBrowser: true,
            openBrowserUrl: null,
            headlessNoBrowser: false,
            hostAccountReady: false,
            setupComplete: false);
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
            Assert.That(opened, Is.EqualTo(new[] { "http://127.0.0.1:8095/create-host-account#host=secret-token" }));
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
                target: "http://127.0.0.1:8095/server-control").ConfigureAwait(false);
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
                target: "http://127.0.0.1:8095/create-host-account").ConfigureAwait(false);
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
                target: "http://127.0.0.1:8095/create-host-account").ConfigureAwait(false);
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

    [TestCase(false, false, true, null, null, null, ":0", null, true)]
    [TestCase(false, false, true, null, null, null, null, "wayland-0", true)]
    [TestCase(false, false, true, null, null, null, null, null, false)]
    [TestCase(false, false, true, null, null, null, "   ", "", false)]
    [TestCase(false, false, true, "/dev/pts/0", null, null, ":0", null, false)]
    [TestCase(false, false, true, null, "10.0.0.1 22 10.0.0.2 5000", null, null, "wayland-0", false)]
    [TestCase(false, false, true, null, null, "10.0.0.1 5000 22", ":0", null, false)]
    [TestCase(false, true, false, null, null, null, null, null, true)]
    [TestCase(false, true, false, "/dev/ttys001", null, null, null, null, false)]
    [TestCase(true, false, false, null, null, null, null, null, true)]
    [TestCase(true, false, false, null, "10.0.0.1 22 10.0.0.2 5000", null, null, null, false)]
    public void HasGraphicalDesktop_ChecksSshAndLinuxDisplay(
        bool isWindows,
        bool isMacOS,
        bool isLinux,
        string? sshTty,
        string? sshConnection,
        string? sshClient,
        string? display,
        string? waylandDisplay,
        bool expected)
    {
        string? GetEnv(string name) => name switch
        {
            "SSH_TTY" => sshTty,
            "SSH_CONNECTION" => sshConnection,
            "SSH_CLIENT" => sshClient,
            "DISPLAY" => display,
            "WAYLAND_DISPLAY" => waylandDisplay,
            _ => null,
        };

        Assert.That(GameLauncher.HasGraphicalDesktop(isWindows, isMacOS, isLinux, GetEnv), Is.EqualTo(expected));
    }

    [TestCase(new string[0], null, null, false, false, true, true, false, true, false)]
    [TestCase(new string[0], null, null, false, false, true, false, true, true, false)]
    [TestCase(new string[0], null, null, false, true, false, true, false, true, false)]
    [TestCase(new string[0], null, null, false, true, false, false, true, true, false)]
    [TestCase(new[] { "--open-browser" }, null, null, false, false, true, true, false, false, true)]
    [TestCase(new[] { "--open-browser" }, null, null, false, true, false, true, false, false, true)]
    [TestCase(new[] { "--open-browser" }, null, null, false, false, true, false, true, false, true)]
    [TestCase(new string[0], null, "1", false, false, true, true, false, false, true)]
    [TestCase(new string[0], null, "true", false, true, false, true, false, false, true)]
    [TestCase(new string[0], null, " YES ", false, false, true, true, false, false, true)]
    [TestCase(new[] { "--service", "--open-browser" }, null, "1", false, false, true, true, true, false, false)]
    [TestCase(new[] { "--open-browser" }, "1", "1", false, true, false, true, true, false, false)]
    [TestCase(new[] { "--service" }, null, null, true, false, false, true, true, false, false)]
    [TestCase(new[] { "--no-browser" }, null, null, true, false, false, true, false, true, false)]
    [TestCase(new[] { "--no-browser" }, null, null, true, false, false, false, true, true, false)]
    [TestCase(new[] { "--no-browser", "--open-browser" }, null, null, false, false, true, true, false, false, true)]
    [TestCase(new string[0], null, null, true, false, false, true, false, false, false)]
    [TestCase(new string[0], null, null, true, false, false, false, false, false, false)]
    public void ResolveBrowserPolicy_MatchesMatrix(
        string[] args,
        string? noBrowserEnv,
        string? openBrowserEnv,
        bool isWindows,
        bool isMacOS,
        bool isLinux,
        bool hasDesktop,
        bool expectedHeadless,
        bool expectedNoBrowser,
        bool expectedOpenExplicit)
    {
        var policy = GameLauncher.ResolveBrowserPolicy(args, noBrowserEnv, openBrowserEnv, isWindows, isMacOS, isLinux, hasDesktop);
        Assert.That(policy, Is.EqualTo((expectedHeadless, expectedNoBrowser, expectedOpenExplicit)));
    }

    [Test]
    public async Task UnixDefaultPolicy_FirstRunOpensHostAccountOnce_SecondRunOpensNothing()
    {
        var (headlessFirst, noBrowserFirst, _) = GameLauncher.ResolveBrowserPolicy(
            [], noBrowserEnv: null, openBrowserEnv: null, isWindows: false, isMacOS: false, isLinux: true, hasDesktop: true);
        var (firstLauncher, _, firstOpened, firstDir) = CreateLauncher(
            noBrowser: noBrowserFirst,
            openBrowserUrl: "http://localhost:18080/",
            headlessNoBrowser: headlessFirst,
            hostAccountReady: false,
            setupComplete: true);
        var (secondLauncher, _, secondOpened, secondDir) = CreateLauncher(
            noBrowser: noBrowserFirst,
            openBrowserUrl: "http://localhost:18080/",
            headlessNoBrowser: headlessFirst,
            hostAccountReady: true,
            setupComplete: true);
        try
        {
            firstLauncher.OpenStartingPageOnce();
            firstLauncher.OpenStartingPageOnce();
            Assert.That(await firstLauncher.EarlyOpenSucceededAsync().ConfigureAwait(false), Is.True);
            Assert.That(firstOpened, Is.EqualTo(new[] { "http://localhost:18080/starting#host=secret-token" }));

            secondLauncher.OpenStartingPageOnce();
            Assert.That(await secondLauncher.EarlyOpenSucceededAsync().ConfigureAwait(false), Is.False);
            Assert.That(await secondLauncher.OpenReadyBrowserIfNeededAsync(true, false, "http://localhost:18080/").ConfigureAwait(false), Is.False);
            Assert.That(secondOpened, Is.Empty);
        }
        finally
        {
            CleanupDir(firstDir);
            CleanupDir(secondDir);
        }
    }

    [Test]
    public async Task OpenBrowserExplicit_OnUnixWithDesktop_OpensOnNormalStart()
    {
        var (headless, noBrowser, explicitOpen) = GameLauncher.ResolveBrowserPolicy(
            ["--open-browser"], noBrowserEnv: null, openBrowserEnv: null, isWindows: false, isMacOS: true, isLinux: false, hasDesktop: true);
        Assert.That(explicitOpen, Is.True);
        var (launcher, _, opened, tempDir) = CreateLauncher(
            noBrowser: noBrowser,
            openBrowserUrl: "http://localhost:18080/",
            headlessNoBrowser: headless,
            hostAccountReady: true,
            setupComplete: true);
        try
        {
            Assert.That(launcher.ShouldOpenBrowserOnStart, Is.True);
            var ok = await launcher.OpenReadyBrowserIfNeededAsync(true, false, "http://localhost:18080/").ConfigureAwait(false);
            Assert.That(ok, Is.True);
            Assert.That(opened, Is.EqualTo(new[] { "http://localhost:18080/" }));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Test]
    public void ReadyLines_IncludesEnVi_NonEmptyPlayUrl_AdminUrl_LanUrl_AndNoDeadAdminRoute()
    {
        var first = GameLauncher.ReadyLines(
            firstRun: true,
            controlUrl: "http://127.0.0.1:8095/create-host-account",
            playUrl: null,
            adminUrl: "http://127.0.0.1:8095",
            browserOpened: false,
            lanUrl: "http://192.168.1.42:18080/",
            webPort: 18080);
        var firstJoined = string.Join('\n', first);
        Assert.That(firstJoined, Does.Contain("HNMO is ready"));
        Assert.That(firstJoined, Does.Contain("HNMO đã sẵn sàng"));
        Assert.That(firstJoined, Does.Contain("Open http://127.0.0.1:8095/create-host-account to finish the setup"));
        Assert.That(firstJoined, Does.Contain("--create-admin"));
        Assert.That(firstJoined, Does.Contain("Play: http://localhost:18080/"));
        Assert.That(firstJoined, Does.Not.Contain("Play: (null)"));
        Assert.That(firstJoined, Does.Not.Contain("Control: http://localhost:"));
        Assert.That(firstJoined, Does.Not.Contain("/control"));
        Assert.That(firstJoined, Does.Contain("http://127.0.0.1:8095"));
        Assert.That(firstJoined, Does.Contain("http://192.168.1.42:18080/"));
        Assert.That(firstJoined, Does.Not.Contain(":18080/admin"));

        var laterNoLan = GameLauncher.ReadyLines(
            firstRun: false,
            controlUrl: "http://127.0.0.1:8095/server-control",
            playUrl: "",
            adminUrl: "http://127.0.0.1:8095",
            browserOpened: false,
            lanUrl: null,
            webPort: 18080);
        var laterJoined = string.Join('\n', laterNoLan);
        Assert.That(laterJoined, Does.Contain("HNMO is ready"));
        Assert.That(laterJoined, Does.Contain("HNMO đã sẵn sàng"));
        Assert.That(laterJoined, Does.Contain("Play: http://localhost:18080/"));
        Assert.That(laterJoined, Does.Not.Contain("Play: (null)"));
        Assert.That(laterJoined, Does.Contain("Server control: http://127.0.0.1:8095/server-control"));
        Assert.That(laterJoined, Does.Not.Contain("Control: http://localhost:"));
        Assert.That(laterJoined, Does.Not.Contain("/control"));
        Assert.That(laterJoined, Does.Contain("http://127.0.0.1:8095"));
        Assert.That(laterJoined, Does.Not.Contain("LAN:"));
        Assert.That(laterJoined, Does.Not.Contain(":18080/admin"));
    }

    [Test]
    public void UnixAutostartAndServiceUnits_PassServiceFlagAndNoBrowserEnv()
    {
        var desktopSelf = ControlEndpoints.BuildLinuxDesktopEntry("/opt/hnmo/web", "/opt/hnmo/web/HNMO");
        Assert.That(desktopSelf, Does.Contain("Exec=\"/opt/hnmo/web/HNMO\" --service"));
        var desktopBundled = ControlEndpoints.BuildLinuxDesktopEntry("/opt/hnmo/web", "/opt/hnmo/runtime/linux-x64/dotnet");
        Assert.That(desktopBundled, Does.EndWith(" --service\nPath=/opt/hnmo/web\nTerminal=false\n"));

        var systemdSelf = ControlEndpoints.BuildLinuxSystemdUnit("/opt/hnmo/web", "/opt/hnmo/web/HNMO");
        Assert.That(systemdSelf, Does.Contain("Environment=\"HNMO_NO_BROWSER=1\""));
        Assert.That(systemdSelf, Does.Contain("--service"));
        var systemdBundled = ControlEndpoints.BuildLinuxSystemdUnit("/opt/hnmo/web", "/opt/hnmo/runtime/linux-x64/dotnet");
        Assert.That(systemdBundled, Does.Contain("Environment=\"HNMO_NO_BROWSER=1\""));
        Assert.That(systemdBundled, Does.Contain("--service"));

        var plistSelf = ControlEndpoints.BuildMacOsLaunchAgentPlist("/Applications/HNMO/web", "/Applications/HNMO/web/HNMO");
        Assert.That(plistSelf, Does.Contain("<string>--service</string>"));
        Assert.That(plistSelf, Does.Contain("<key>HNMO_NO_BROWSER</key><string>1</string>"));
        var plistBundled = ControlEndpoints.BuildMacOsLaunchAgentPlist("/Applications/HNMO/web", "/Applications/HNMO/runtime/osx-arm64/dotnet");
        Assert.That(plistBundled, Does.Contain("<string>--service</string>"));
        Assert.That(plistBundled, Does.Contain("<key>HNMO_NO_BROWSER</key><string>1</string>"));
    }

    [Test]
    public void OpenBrowser_RedactsHostSecretFragmentFromLogsAndConsole()
    {
        Assert.That(
            GameLauncher.RedactFragment("http://localhost:18080/starting#host=secret-token"),
            Is.EqualTo("http://localhost:18080/starting"));
        Assert.That(
            GameLauncher.RedactFragment("http://localhost:18080/starting"),
            Is.EqualTo("http://localhost:18080/starting"));

        var logMessages = new List<string>();
        var logger = new CapturingLogger(logMessages);
        var passedUrls = new List<string>();

        var ok = GameLauncher.OpenBrowser(
            "http://127.0.0.1:8095/create-host-account#host=secret-token",
            logger,
            url =>
            {
                passedUrls.Add(url);
                return [("stub", () => null)];
            });

        Assert.That(ok, Is.True);
        Assert.That(passedUrls, Is.EqualTo(new[] { "http://127.0.0.1:8095/create-host-account#host=secret-token" }));

        var failed = GameLauncher.OpenBrowser(
            "http://localhost:18080/starting#host=secret-token",
            logger,
            _ => []);

        Assert.That(failed, Is.False);
        Assert.That(logMessages, Is.Not.Empty);
        foreach (var message in logMessages)
        {
            Assert.That(message, Does.Not.Contain("#host="));
            Assert.That(message, Does.Not.Contain("secret-token"));
        }
    }

    private sealed class CapturingLogger(List<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => messages.Add(formatter(state, exception));
    }
}
