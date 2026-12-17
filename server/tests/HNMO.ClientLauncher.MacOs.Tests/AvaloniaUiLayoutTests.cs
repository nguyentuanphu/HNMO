// <copyright file="AvaloniaUiLayoutTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System.Diagnostics;
using System.IO;
using Avalonia;
using HNMO.ClientLauncher.Core;

[TestFixture]
public sealed class AvaloniaUiLayoutTests
{
    private static bool _avaloniaInitialized;

    [Test]
    public void MockupV2PaletteAndProceduralHero_HaveNoHeroBinaryAndDistinctStops()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LauncherThemeColors.BgWindowHex, Is.EqualTo("#111613"));
            Assert.That(LauncherThemeColors.BgCardHex, Is.EqualTo("#191F1B"));
            Assert.That(LauncherThemeColors.GoldHex, Is.EqualTo("#F1C67E"));
            Assert.That(LauncherThemeColors.DarkInkHex, Is.EqualTo("#1B1710"));
        });

        var stops = HeroBannerView.DescribePaletteStops();
        Assert.That(stops.Select(c => c.ToUInt32()).Distinct().Count(), Is.GreaterThanOrEqualTo(5));

        var projectDir = FindMacOsLauncherProjectDir();
        Assert.That(File.Exists(Path.Combine(projectDir, "Resources", "hero.jpg")), Is.False);
        Assert.That(File.Exists(Path.Combine(projectDir, "Assets", "hero.jpg")), Is.False);
    }

    [Test]
    public void ServerInputWindowParse_AndProgramExtractArgs_ValidateInputsCleanly()
    {
        var fromHttps = ServerInputWindow.ParseServerInput("https://play.hnmo.vn/news");
        Assert.That(fromHttps, Is.Not.Null);
        Assert.That(fromHttps!.WebsiteUrl, Is.EqualTo("https://play.hnmo.vn"));
        Assert.That(fromHttps.Host, Is.EqualTo("play.hnmo.vn"));

        var fromHostPort = ServerInputWindow.ParseServerInput("192.168.1.50:44416");
        Assert.That(fromHostPort, Is.Not.Null);
        Assert.That(fromHostPort!.Host, Is.EqualTo("192.168.1.50"));
        Assert.That(fromHostPort.Port, Is.EqualTo(44416));

        var fromDeepLink = ServerInputWindow.ParseServerInput("hnmo://join?host=127.0.0.1&port=44706&season=classic");
        Assert.That(fromDeepLink, Is.Not.Null);
        Assert.That(fromDeepLink!.SelectedSeason, Is.EqualTo("classic"));

        Assert.That(ServerInputWindow.ParseServerInput("javascript:alert(1)"), Is.Null);
        Assert.That(ServerInputWindow.ParseServerInput("bad host:44406"), Is.Null);

        Assert.That(
            Program.ExtractJoinUriArg(new[] { "--foo", "hnmo://join?host=127.0.0.1&port=44406" }),
            Is.EqualTo("hnmo://join?host=127.0.0.1&port=44406"));
    }

    [Test]
    public void MainWindow_StateLanguageSeasonJoinAndLaunch_WorkEndToEnd()
    {
        if (OperatingSystem.IsLinux() &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            // Linux CI headless jobs without an X11/Wayland server run Core + viewmodel tests cleanly.
            return;
        }

        EnsureAvaloniaInitialized();

        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-mac-ui-" + Guid.NewGuid().ToString("N"));
        var clientDir = Path.Combine(tempRoot, "client");
        var userDir = Path.Combine(tempRoot, "user");
        Directory.CreateDirectory(Path.Combine(clientDir, "HNMO-game.app", "Contents", "MacOS"));
        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));
        File.WriteAllBytes(Path.Combine(clientDir, "HNMO-game.app", "Contents", "MacOS", "Main"), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(clientDir, "Data", "hnmo.pak"), new byte[] { 1 });
        File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.8\n");

        ProcessStartInfo? capturedStartInfo = null;
        try
        {
            var win = new MainWindow(
                initialJoinUri: null,
                overrideClientRoot: clientDir,
                overrideUserDataDir: userDir,
                processStarter: psi =>
                {
                    capturedStartInfo = psi;
                    return null;
                },
                autoRefreshOnOpen: false);

            win.SwitchLanguage(LauncherLanguage.Vietnamese);
            Assert.That(win.CurrentLanguage, Is.EqualTo(LauncherLanguage.Vietnamese));

            var handled = win.HandleIncomingJoinUri(
                "hnmo://join?host=realm.hnmo.vn&port=44406&name=Alpha&season=classic&user=knight&ticket=tok42");
            Assert.That(handled, Is.True);
            Assert.That(win.GetSelectedServer()?.SelectedSeason, Is.EqualTo("classic"));
            Assert.That(win.GetPrimaryCtaAction(), Is.EqualTo(PrimaryCtaAction.Play));

            var launched = win.TryLaunchSelectedServer();
            Assert.That(launched, Is.True);
            Assert.That(capturedStartInfo, Is.Not.Null);
            Assert.That(capturedStartInfo!.ArgumentList, Is.EqualTo(new[] { "connect", "/urealm.hnmo.vn", "/p44406" }));
            Assert.That(capturedStartInfo.Environment["HNMO_LOGIN_USER"], Is.EqualTo("knight"));
            Assert.That(capturedStartInfo.Environment["HNMO_LOGIN_TICKET"], Is.EqualTo("tok42"));

            win.Close();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                try
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private static void EnsureAvaloniaInitialized()
    {
        if (_avaloniaInitialized || Application.Current is not null)
        {
            _avaloniaInitialized = true;
            return;
        }

        Program.BuildAvaloniaApp().SetupWithoutStarting();
        _avaloniaInitialized = true;
    }

    private static string FindMacOsLauncherProjectDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "server", "src", "ClientLauncher.MacOs");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ClientLauncher.MacOs"));
    }
}
