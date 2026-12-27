// <copyright file="LaunchArgumentsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using System.Runtime.Versioning;

/// <summary>
/// Tests for the arguments main.exe gets and for finding main.exe.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
internal class LaunchArgumentsTest
{
    /// <summary>
    /// Host and port are separate arguments in the form the client reads (<c>/u</c>, <c>/p</c>).
    /// </summary>
    [Test]
    public void BuildsSeparateArguments()
    {
        Assert.That(Launcher.BuildArguments("203.0.113.7", 44406), Is.EqualTo(new[] { "connect", "/u203.0.113.7", "/p44406" }));
    }

    /// <summary>
    /// Bad values are refused instead of producing a command line the client would misread.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <param name="port">The port.</param>
    [TestCase("", 44406)]
    [TestCase("1.2.3.4 /u5.6.7.8", 44406)]
    [TestCase("1.2.3.4", 0)]
    [TestCase("1.2.3.4", 65536)]
    public void RefusesBadValues(string address, int port)
    {
        Assert.That(() => Launcher.BuildArguments(address, port), Throws.InstanceOf<ArgumentException>());
    }

    /// <summary>
    /// A host name goes to the client as written (the client resolves it again on each connect), as does an IP literal.
    /// </summary>
    /// <param name="profileHost">The profile's host.</param>
    /// <param name="expected">What /u carries.</param>
    [TestCase("play.example.com", "play.example.com")]
    [TestCase("  play.example.com ", "play.example.com")]
    [TestCase("localhost", "localhost")]
    [TestCase("203.0.113.7", "203.0.113.7")]
    [TestCase("127.0.0.1", "127.0.0.1")]
    public void PassesTheProfileHostNotAResolvedAddress(string profileHost, string expected)
    {
        Assert.That(Launcher.ClientHost(profileHost), Is.EqualTo(expected));
        Assert.That(
            Launcher.CreateStartInfo(@"C:\games\Main.exe", Launcher.ClientHost(profileHost)!, 44406).ArgumentList,
            Is.EqualTo(new[] { "connect", $"/u{expected}", "/p44406" }));
    }

    /// <summary>
    /// A host the client could not take (empty, spaces, longer than its 255-character buffer) is not passed.
    /// </summary>
    [Test]
    public void RefusesHostsTheClientCannotTake()
    {
        Assert.That(Launcher.ClientHost(null), Is.Null);
        Assert.That(Launcher.ClientHost("   "), Is.Null);
        Assert.That(Launcher.ClientHost("a b"), Is.Null);
        Assert.That(Launcher.ClientHost(new string('a', Launcher.MaxClientHostLength)), Is.Not.Null);
        Assert.That(Launcher.ClientHost(new string('a', Launcher.MaxClientHostLength + 1)), Is.Null);
        Assert.That(() => Launcher.BuildArguments(new string('a', Launcher.MaxClientHostLength + 1), 44406), Throws.InstanceOf<ArgumentException>());
    }

    /// <summary>
    /// The start info uses the argument list, a full path and the game folder as working directory.
    /// </summary>
    [Test]
    public void StartInfo()
    {
        var exe = Path.Combine(Path.GetTempPath(), "some game", "Main.exe");
        var info = Launcher.CreateStartInfo(exe, "10.0.0.5", 44416);
        Assert.That(info.FileName, Is.EqualTo(Path.GetFullPath(exe)));
        Assert.That(info.ArgumentList, Is.EqualTo(new[] { "connect", "/u10.0.0.5", "/p44416" }));
        Assert.That(info.WorkingDirectory, Is.EqualTo(Path.GetDirectoryName(Path.GetFullPath(exe))));
    }

    /// <summary>The realm goes to the game only when it is a valid key; an inherited one never does.</summary>
    [Test]
    public void StartInfoPassesOptionalRealm()
    {
        var exe = Path.Combine(Path.GetTempPath(), "some game", "Main.exe");
        Assert.That(Launcher.CreateStartInfo(exe, "10.0.0.5", 44416).UseShellExecute, Is.True);
        Assert.That(Launcher.CreateStartInfo(exe, "10.0.0.5", 44506, realm: "  S9 ").Environment["HNMO_REALM"], Is.EqualTo("s9"));

        var previousRealm = Environment.GetEnvironmentVariable("HNMO_REALM");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_REALM", "s9");
            foreach (var realm in new[] { null, "../s9;bad" })
            {
                var info = Launcher.CreateStartInfo(exe, "10.0.0.5", 44506, realm: realm);
                Assert.That(info.UseShellExecute, Is.False);
                Assert.That(info.Environment.ContainsKey("HNMO_REALM"), Is.False);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_REALM", previousRealm);
        }
    }

    /// <summary>
    /// A path written with forward slashes becomes backslashes, so the client's "/u" search can't hit the path.
    /// </summary>
    [Test]
    public void StartInfoNormalizesSlashes()
    {
        var info = Launcher.CreateStartInfo("C:/games/user/Main.exe", "10.0.0.5", 1);
        Assert.That(info.FileName, Does.Not.Contain("/"));
    }

    /// <summary>
    /// main.exe is found next to the launcher (empty or relative remembered path), at an absolute remembered path,
    /// and not at all when missing.
    /// </summary>
    [Test]
    public void LocatesMainExe()
    {
        var launcherDirectory = Path.Combine(Path.GetTempPath(), "hnmo-locator-" + Guid.NewGuid().ToString("N"));
        var gameDirectory = Path.Combine(launcherDirectory, "game");
        var otherDirectory = Path.Combine(launcherDirectory, "client");
        Directory.CreateDirectory(gameDirectory);
        Directory.CreateDirectory(otherDirectory);
        try
        {
            Assert.That(GameExeLocator.Resolve(null, launcherDirectory), Is.Null);

            var defaultExe = Path.Combine(gameDirectory, "HNMO-game.exe");
            File.WriteAllText(defaultExe, string.Empty);
            var elsewhere = Path.Combine(otherDirectory, "HNMO-game.exe");
            File.WriteAllText(elsewhere, string.Empty);

            Assert.That(GameExeLocator.Resolve(null, launcherDirectory), Is.EqualTo(defaultExe));
            Assert.That(GameExeLocator.Resolve("  ", launcherDirectory), Is.EqualTo(defaultExe));
            Assert.That(GameExeLocator.Resolve(@"game\HNMO-game.exe", launcherDirectory), Is.EqualTo(defaultExe));
            Assert.That(GameExeLocator.Resolve(@"client\HNMO-game.exe", launcherDirectory), Is.EqualTo(elsewhere));
            Assert.That(GameExeLocator.Resolve(elsewhere, Path.GetTempPath()), Is.EqualTo(elsewhere));
            Assert.That(GameExeLocator.Resolve(Path.Combine(otherDirectory, "Missing.exe"), launcherDirectory), Is.Null);
        }
        finally
        {
            Directory.Delete(launcherDirectory, recursive: true);
        }
    }

    /// <summary>
    /// Starting an unstartable game file shows a clear error message instead of failing silently or throwing, and clears sensitive handoff fields.
    /// </summary>
    [Test]
    public void LaunchClient_UnstartableFile_ShowsClearErrorAndClearsSecrets()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-unstartable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var brokenExe = Path.Combine(tempDir, "Main.exe");
            File.WriteAllText(brokenExe, "not a valid windows executable");

            string? capturedTitle = null;
            string? capturedMessage = null;
            var launcher = new Launcher
            {
                HostAddress = "127.0.0.1",
                HostPort = 44406,
                MainExePath = brokenExe,
                IsRegistryOptional = true,
                LoginUsername = "player1",
                LoginTicket = "secret-ticket",
                HostName = "Test Server",
                Realm = "s6",
                Language = "en",
                ErrorPresenter = (title, message) =>
                {
                    capturedTitle = title;
                    capturedMessage = message;
                },
            };

            Assert.DoesNotThrow(() => launcher.LaunchClient());
            Assert.That(capturedTitle, Is.EqualTo(LauncherLocalization.Get("LaunchErrorTitle", "en")));
            Assert.That(capturedMessage, Is.Not.Null.And.Not.Empty);
            Assert.That(launcher.LoginUsername, Is.Null);
            Assert.That(launcher.LoginTicket, Is.Null);
            Assert.That(launcher.HostName, Is.Null);
            Assert.That(launcher.Realm, Is.Null);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Direct start failure messages clearly explain files marked as downloaded or requiring administrator rights in EN and VI.
    /// </summary>
    [Test]
    public void LaunchClient_BlockedDownloadedAndElevationErrors_ShowClearMessagesInEnAndVi()
    {
        var blockedEn = Launcher.FormatLaunchFailureMessage(new System.ComponentModel.Win32Exception(5, "Access is denied"), "en");
        var blockedVi = Launcher.FormatLaunchFailureMessage(new System.ComponentModel.Win32Exception(225, "Blocked"), "vi");
        var elevatedEn = Launcher.FormatLaunchFailureMessage(new System.ComponentModel.Win32Exception(740, "Requires elevation"), "en");
        var elevatedVi = Launcher.FormatLaunchFailureMessage(new System.ComponentModel.Win32Exception(740, "Requires elevation"), "vi");

        Assert.That(blockedEn, Does.Contain("downloaded").And.Contain("Unblock"));
        Assert.That(blockedVi, Does.Contain("Windows").And.Contain("Unblock"));
        Assert.That(elevatedEn, Does.Contain("administrator rights"));
        Assert.That(elevatedVi, Does.Contain("quyền quản trị"));

        string? nullTitle = null;
        string? nullMsg = null;
        var launcher = new Launcher
        {
            HostAddress = "127.0.0.1",
            HostPort = 44406,
            MainExePath = Path.Combine(Path.GetTempPath(), "Main.exe"),
            IsRegistryOptional = true,
            Realm = "s6",
            Language = "vi",
            ProcessStarter = _ => null,
            ErrorPresenter = (t, m) =>
            {
                nullTitle = t;
                nullMsg = m;
            },
        };

        launcher.LaunchClient();
        Assert.That(nullTitle, Is.EqualTo(LauncherLocalization.Get("LaunchErrorTitle", "vi")));
        Assert.That(nullMsg, Is.EqualTo(LauncherLocalization.Get("LaunchFailedNull", "vi")));
    }

    /// <summary>
    /// Error 740 (elevation required) without a login ticket retries once via the Windows shell so the player can confirm UAC.
    /// </summary>
    [Test]
    public void LaunchClient_ElevationRequiredWithoutTicket_RetriesOnceThroughShell()
    {
        var starts = new List<System.Diagnostics.ProcessStartInfo>();
        string? shownTitle = null;
        string? shownMessage = null;
        var launcher = new Launcher
        {
            HostAddress = "127.0.0.1",
            HostPort = 44406,
            MainExePath = Path.Combine(Path.GetTempPath(), "HNMO-game.exe"),
            IsRegistryOptional = true,
            Realm = "s9",
            HostName = "My Server",
            Language = "en",
            ProcessStarter = psi =>
            {
                starts.Add(psi);
                if (starts.Count == 1)
                {
                    throw new System.ComponentModel.Win32Exception(740, "The requested operation requires elevation.");
                }

                return null;
            },
            ErrorPresenter = (t, m) =>
            {
                shownTitle = t;
                shownMessage = m;
            },
        };

        launcher.LaunchClient();

        Assert.Multiple(() =>
        {
            Assert.That(starts, Has.Count.EqualTo(2));
            Assert.That(starts[0].UseShellExecute, Is.False);
            Assert.That(starts[0].Environment["HNMO_REALM"], Is.EqualTo("s9"));
            Assert.That(starts[1].UseShellExecute, Is.True);
            Assert.That(starts[1].Verb, Is.EqualTo("open"));
            // Retry succeeded up to returning null Process in the fake starter (not an elevation error).
            Assert.That(shownTitle, Is.EqualTo(LauncherLocalization.Get("LaunchErrorTitle", "en")));
            Assert.That(shownMessage, Is.EqualTo(LauncherLocalization.Get("LaunchFailedNull", "en")));
        });
    }

    /// <summary>
    /// Error 740 (elevation required) with a login ticket keeps the elevation error and does not drop the ticket via shell execution.
    /// </summary>
    [Test]
    public void LaunchClient_ElevationRequiredWithTicket_ShowsMessageWithoutShellRetry()
    {
        var starts = new List<System.Diagnostics.ProcessStartInfo>();
        string? shownTitle = null;
        string? shownMessage = null;
        var launcher = new Launcher
        {
            HostAddress = "127.0.0.1",
            HostPort = 44406,
            MainExePath = Path.Combine(Path.GetTempPath(), "HNMO-game.exe"),
            IsRegistryOptional = true,
            LoginUsername = "player1",
            LoginTicket = "secret-ticket",
            Realm = "s6",
            Language = "vi",
            ProcessStarter = psi =>
            {
                starts.Add(psi);
                throw new System.ComponentModel.Win32Exception(740, "The requested operation requires elevation.");
            },
            ErrorPresenter = (t, m) =>
            {
                shownTitle = t;
                shownMessage = m;
            },
        };

        launcher.LaunchClient();

        Assert.Multiple(() =>
        {
            Assert.That(starts, Has.Count.EqualTo(1));
            Assert.That(starts[0].UseShellExecute, Is.False);
            Assert.That(shownTitle, Is.EqualTo(LauncherLocalization.Get("LaunchErrorTitle", "vi")));
            Assert.That(shownMessage, Is.EqualTo(LauncherLocalization.Get("LaunchElevationRequired", "vi")));
            Assert.That(launcher.LoginTicket, Is.Null);
        });
    }
}
