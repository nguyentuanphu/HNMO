// <copyright file="AvaloniaUiLayoutTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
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
            Assert.That(capturedStartInfo.Environment["HNMO_HOST_NAME"], Is.EqualTo("Alpha"));
            Assert.That(capturedStartInfo.Environment["HNMO_REALM"], Is.EqualTo("classic"));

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

    [Test]
    public void SettingsWindow_SavesToThePlayersStore_AndKeepsWhatWasNotChanged()
    {
        if (OperatingSystem.IsLinux() &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            return;
        }

        EnsureAvaloniaInitialized();
        var root = Path.Combine(Path.GetTempPath(), "hnmo-mac-settings-" + Guid.NewGuid().ToString("N"));
        var clientDir = Path.Combine(root, "client");
        var iniPath = Path.Combine(root, "user", "client.ini");
        var settingsPath = Path.Combine(root, "user", "launcher-settings.json");
        const string old = "[Window]\nWidth=3440\nHeight=1440\n[Render]\nEnhancedLighting=1\nDynamicLights=0\nPostProcessing=1\n";
        Directory.CreateDirectory(clientDir);
        Directory.CreateDirectory(Path.GetDirectoryName(iniPath)!);
        File.WriteAllText(iniPath, old);
        try
        {
            var window = new SettingsWindow(clientDir, LauncherLanguage.Vietnamese, new ClientSettings(), iniPath, settingsPath);
            Assert.That(window.FindControl<Border>("ReadOnlyWarningBanner")!.IsVisible, Is.False);
            window.FindControl<ComboBox>("LanguageCombo")!.SelectedIndex = 1;
            var save = window.FindControl<Button>("SaveButton")!;
            Assert.That(save.IsEnabled, Is.True);
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            var saved = ConfigIniSettingsStore.Load(iniPath);
            Assert.Multiple(() =>
            {
                Assert.That((saved.Width, saved.Height, saved.Locale), Is.EqualTo((3440, 1440, "vi")));
                Assert.That((saved.EnhancedLighting, saved.DynamicLights, saved.PostProcessing), Is.EqualTo((true, false, true)));
                Assert.That(File.Exists(settingsPath), Is.True);
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void DeveloperCredit_CoreAndMacOsMarkupParity_UsesStandardizedEnViText()
    {
        const string expectedEn = "Powered by HNMO, developed by HenryN";
        const string expectedVi = "Vận hành bởi HNMO, phát triển bởi HenryN";
        var retiredPhrase = "made " + "by HenryN";
        var retiredKey = "PoweredByHnmo" + "MadeBy";

        var macOsDir = FindMacOsLauncherProjectDir();
        var repoRoot = Path.GetFullPath(Path.Combine(macOsDir, "..", "..", ".."));
        var scanRoots = new[]
        {
            Path.Combine(repoRoot, "server", "src", "ClientLauncher.Core"),
            macOsDir,
            Path.Combine(repoRoot, "server", "tests", "HNMO.ClientLauncher.MacOs.Tests"),
        };

        var retiredHits = new List<string>();
        foreach (var root in scanRoots)
        {
            foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            {
                if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                    !file.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase) ||
                    normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                if (text.Contains(retiredPhrase, StringComparison.Ordinal) ||
                    text.Contains(retiredKey, StringComparison.Ordinal))
                {
                    retiredHits.Add(Path.GetRelativePath(repoRoot, file));
                }
            }
        }

        Assert.That(retiredHits, Is.Empty, "Found retired developer credit text or key");

        var axaml = File.ReadAllText(Path.Combine(macOsDir, "MainWindow.axaml"));
        Assert.Multiple(() =>
        {
            Assert.That(axaml, Does.Contain("DockPanel.Dock=\"Bottom\""));
            Assert.That(axaml, Does.Contain("x:Name=\"DeveloperCreditLabel\""));
            Assert.That(axaml, Does.Contain($"Text=\"{expectedEn}\""));
            Assert.That(axaml, Does.Contain("Foreground=\"#98A29A\""));
        });

        var codeBehind = File.ReadAllText(Path.Combine(macOsDir, "MainWindow.axaml.cs"));
        Assert.That(codeBehind, Does.Contain("PoweredByHnmoDevelopedBy"));

        var locSource = File.ReadAllText(Path.Combine(repoRoot, "server", "src", "ClientLauncher.Core", "LauncherLocalization.cs"));
        Assert.Multiple(() =>
        {
            Assert.That(locSource, Does.Contain(expectedEn));
            Assert.That(locSource, Does.Contain(expectedVi));
        });
    }

    [Test]
    public void MacOsLauncher_ContainsNoOriginalGameNameOrDuplicateIcon()
    {
        var macOsDir = FindMacOsLauncherProjectDir();
        var repoRoot = Path.GetFullPath(Path.Combine(macOsDir, "..", "..", ".."));
        var bannedRegex = new Regex(string.Concat(@"\b", "mu", @"\s*", "online", @"\b"), RegexOptions.IgnoreCase);
        var scanExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cs", ".axaml", ".csproj", ".sh", ".py", ".md", ".txt",
        };
        var filesToScan = new List<string>
        {
            Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "package-client-macos.sh"),
            Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "test_package_client_macos.py"),
        };
        var scanDirs = new[]
        {
            Path.Combine(repoRoot, "server", "src", "ClientLauncher.Core"),
            macOsDir,
            Path.Combine(repoRoot, "server", "tests", "HNMO.ClientLauncher.MacOs.Tests"),
        };

        foreach (var dir in scanDirs)
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            {
                if (!scanExtensions.Contains(Path.GetExtension(file)))
                {
                    continue;
                }

                var normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase) ||
                    normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                filesToScan.Add(file);
            }
        }

        var hits = filesToScan
            .Where(File.Exists)
            .Where(file => bannedRegex.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(repoRoot, file))
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(hits, Is.Empty, "Found banned original game name in macOS launcher files.");
            Assert.That(File.Exists(Path.Combine(macOsDir, "Assets", "HNMO.ico")), Is.False, "Duplicate HNMO.ico must not be committed.");
        });
    }

    [Test]
    public void MainWindow_SeasonChips_RenderAllFourRealmsAndHonorHostWorldNames()
    {
        if (OperatingSystem.IsLinux() &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            return;
        }

        EnsureAvaloniaInitialized();

        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-mac-realms-" + Guid.NewGuid().ToString("N"));
        var clientDir = Path.Combine(tempRoot, "client");
        var userDir = Path.Combine(tempRoot, "user");
        Directory.CreateDirectory(clientDir);
        Directory.CreateDirectory(userDir);
        var hostCatalog = new[]
        {
            new SavedServerEntry
            {
                Name = "Host Worlds",
                Host = "worlds.hnmo.example",
                Port = 44406,
                SelectedSeason = "s6",
                Seasons = new List<ServerSeasonOption>
                {
                    new() { Key = "s6", Label = "World 1 — Origin", Port = 44406, Status = "online" },
                    new() { Key = "s9", Label = "Valhalla", Port = 44506, Status = "online" },
                    new() { Key = "arena", Label = "Arena PvP", Port = 44606, Status = "online" },
                    new() { Key = "classic", Label = "Classic Realm", Port = 44706, Status = "online" },
                },
            },
        };
        ServerCatalog.Save(hostCatalog, ServerCatalog.GetCatalogFilePath(userDir));

        try
        {
            var win = new MainWindow(
                initialJoinUri: null,
                overrideClientRoot: clientDir,
                overrideUserDataDir: userDir,
                autoRefreshOnOpen: false);
            try
            {
                var chipsGrid = win.FindControl<UniformGrid>("SeasonChipsGrid");
                Assert.That(chipsGrid, Is.Not.Null);
                var labels = chipsGrid!.Children
                    .OfType<Button>()
                    .Select(b => b.Content?.ToString() ?? string.Empty)
                    .ToArray();

                Assert.That(labels, Is.EqualTo(new[]
                {
                    "World 1 — Origin",
                    "Valhalla",
                    "Arena PvP",
                    "Classic Realm",
                }));
            }
            finally
            {
                win.Close();
            }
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

    [Test]
    public void MainWindow_DisplaysDeveloperCreditFooter_InEnglishAndVietnamese_WithoutClipping()
    {
        if (OperatingSystem.IsLinux() &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            // Linux CI headless jobs without an X11/Wayland server run Core + parity tests cleanly.
            return;
        }

        EnsureAvaloniaInitialized();

        const string expectedEn = "Powered by HNMO, developed by HenryN";
        const string expectedVi = "Vận hành bởi HNMO, phát triển bởi HenryN";

        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-mac-credit-" + Guid.NewGuid().ToString("N"));
        var clientDir = Path.Combine(tempRoot, "client");
        var userDir = Path.Combine(tempRoot, "user");
        Directory.CreateDirectory(clientDir);
        Directory.CreateDirectory(userDir);

        try
        {
            var win = new MainWindow(
                initialJoinUri: null,
                overrideClientRoot: clientDir,
                overrideUserDataDir: userDir,
                autoRefreshOnOpen: false);
            try
            {
                win.ApplyTemplate();
                var rootContent = win.Content as Control;
                Assert.That(rootContent, Is.Not.Null, "MainWindow must have root DockPanel content");
                rootContent!.Measure(new Size(win.Width, win.Height));
                rootContent.Arrange(new Rect(0, 0, win.Width, win.Height));

                var creditText = win.FindControl<TextBlock>("DeveloperCreditLabel");
                var creditFooter = win.FindControl<Border>("DeveloperCreditFooter");
                var topBar = win.FindControl<Grid>("TopBarGrid");
                var mainContent = win.FindControl<Grid>("MainContentGrid");
                var langViBtn = win.FindControl<Button>("LangViButton");
                var langEnBtn = win.FindControl<Button>("LangEnButton");

                Assert.Multiple(() =>
                {
                    Assert.That(creditText, Is.Not.Null, "MainWindow footer must include DeveloperCreditText");
                    Assert.That(creditFooter, Is.Not.Null, "MainWindow footer must include DeveloperCreditFooter");
                    Assert.That(topBar, Is.Not.Null);
                    Assert.That(mainContent, Is.Not.Null);
                    Assert.That(langViBtn, Is.Not.Null);
                    Assert.That(langEnBtn, Is.Not.Null);
                });

                Assert.Multiple(() =>
                {
                    Assert.That(creditText!.IsVisible, Is.True);
                    Assert.That(creditFooter!.IsVisible, Is.True);
                    Assert.That(win.DeveloperCreditText, Is.EqualTo(expectedEn));
                    Assert.That(creditText.Text, Is.EqualTo(expectedEn));
                    Assert.That(creditText.DesiredSize.Width, Is.GreaterThan(0));
                    Assert.That(creditText.DesiredSize.Height, Is.GreaterThan(0));
                    Assert.That(creditText.Bounds.Width, Is.GreaterThanOrEqualTo(creditText.DesiredSize.Width));
                    Assert.That(creditText.Bounds.Height, Is.GreaterThanOrEqualTo(creditText.DesiredSize.Height));
                    Assert.That(creditFooter.Bounds.Bottom, Is.LessThanOrEqualTo(win.Height));
                    Assert.That(creditFooter.Bounds.Intersects(topBar!.Bounds), Is.False, "Footer must not overlap top bar");
                    Assert.That(creditFooter.Bounds.Intersects(mainContent!.Bounds), Is.False, "Footer must not overlap main content");
                });

                langViBtn!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                rootContent.Measure(new Size(win.MinWidth, win.MinHeight));
                rootContent.Arrange(new Rect(0, 0, win.MinWidth, win.MinHeight));

                Assert.Multiple(() =>
                {
                    Assert.That(win.CurrentLanguage, Is.EqualTo(LauncherLanguage.Vietnamese));
                    Assert.That(win.DeveloperCreditText, Is.EqualTo(expectedVi));
                    Assert.That(creditText!.Text, Is.EqualTo(expectedVi));
                    Assert.That(creditText.Bounds.Width, Is.GreaterThanOrEqualTo(creditText.DesiredSize.Width));
                    Assert.That(creditText.Bounds.Height, Is.GreaterThanOrEqualTo(creditText.DesiredSize.Height));
                    Assert.That(creditFooter!.Bounds.Bottom, Is.LessThanOrEqualTo(win.MinHeight));
                    Assert.That(creditFooter.Bounds.Intersects(topBar!.Bounds), Is.False, "VI footer must not overlap top bar");
                    Assert.That(creditFooter.Bounds.Intersects(mainContent!.Bounds), Is.False, "VI footer must not overlap main content");
                });

                langEnBtn!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(win.CurrentLanguage, Is.EqualTo(LauncherLanguage.English));
                Assert.That(win.DeveloperCreditText, Is.EqualTo(expectedEn));
                Assert.That(creditText!.Text, Is.EqualTo(expectedEn));

                // Toggle back to VI so persistence across reopen is also verified.
                win.SwitchLanguage(LauncherLanguage.Vietnamese);
                Assert.That(win.DeveloperCreditText, Is.EqualTo(expectedVi));
                Assert.That(creditText.Text, Is.EqualTo(expectedVi));
            }
            finally
            {
                win.Close();
            }

            var reopened = new MainWindow(
                initialJoinUri: null,
                overrideClientRoot: clientDir,
                overrideUserDataDir: userDir,
                autoRefreshOnOpen: false);
            try
            {
                Assert.That(reopened.CurrentLanguage, Is.EqualTo(LauncherLanguage.Vietnamese));
                Assert.That(reopened.DeveloperCreditText, Is.EqualTo(expectedVi));
                var reopenedCredit = reopened.FindControl<TextBlock>("DeveloperCreditLabel");
                Assert.That(reopenedCredit?.Text, Is.EqualTo(expectedVi));
            }
            finally
            {
                reopened.Close();
            }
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

    [Test]
    public void SeasonChipsAndSemVer_CoreAndLayout_DoNotClipOrMisrankPrereleases()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ServerCatalog.NormalizeVersionString("vv1.2.3-rc.1+build.9"), Is.EqualTo("1.2.3-rc.1+build.9"));
            Assert.That(ServerCatalog.NormalizeVersionString("  V1.0.8  "), Is.EqualTo("1.0.8"));
            Assert.That(PakRepairAndUpdater.CompareVersions("1.0.0", "1.0.0-rc.1"), Is.GreaterThan(0));
            Assert.That(PakRepairAndUpdater.CompareVersions("1.0.0-alpha.10", "1.0.0-alpha.2"), Is.GreaterThan(0));
            Assert.That(PakRepairAndUpdater.CompareVersions("1.0.0+build.1", "1.0.0+build.2"), Is.EqualTo(0));
            Assert.That(PakRepairAndUpdater.CompareVersions("vv1.0.10", "v1.0.2"), Is.GreaterThan(0));
            Assert.That(PakRepairAndUpdater.CompareVersions("1.2", "1.2.0"), Is.EqualTo(0));
        });

        var macOsDir = FindMacOsLauncherProjectDir();
        var axaml = File.ReadAllText(Path.Combine(macOsDir, "MainWindow.axaml"));
        Assert.Multiple(() =>
        {
            Assert.That(axaml, Does.Contain("ColumnDefinitions=\"*,396\""));
            Assert.That(axaml, Does.Contain("x:Name=\"SeasonChipsGrid\" Columns=\"2\" ColumnSpacing=\"6\" RowSpacing=\"6\""));
        });

        if (OperatingSystem.IsLinux() &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            return;
        }

        EnsureAvaloniaInitialized();
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-mac-chipfit-" + Guid.NewGuid().ToString("N"));
        var clientDir = Path.Combine(tempRoot, "client");
        var userDir = Path.Combine(tempRoot, "user");
        Directory.CreateDirectory(clientDir);
        Directory.CreateDirectory(userDir);
        try
        {
            var win = new MainWindow(
                initialJoinUri: null,
                overrideClientRoot: clientDir,
                overrideUserDataDir: userDir,
                autoRefreshOnOpen: false);
            try
            {
                win.ApplyTemplate();
                var rootContent = (Control)win.Content!;
                rootContent.Measure(new Size(win.MinWidth, win.MinHeight));
                rootContent.Arrange(new Rect(0, 0, win.MinWidth, win.MinHeight));

                var chipsGrid = win.FindControl<UniformGrid>("SeasonChipsGrid")!;
                Assert.That(chipsGrid.Columns, Is.EqualTo(2));
                var buttons = chipsGrid.Children.OfType<Button>().ToArray();
                Assert.That(buttons.Length, Is.EqualTo(4));
                foreach (var btn in buttons)
                {
                    Assert.That(
                        btn.Bounds.Width,
                        Is.GreaterThanOrEqualTo(btn.DesiredSize.Width - 0.5),
                        $"macOS realm chip '{btn.Content}' clipped ({btn.Bounds.Width} < {btn.DesiredSize.Width})");
                }
            }
            finally
            {
                win.Close();
            }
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

    /// <summary>Read-only files of the player don't end the launcher: it goes on and says so in the player's language.</summary>
    [Test]
    public void MainWindow_GoesOnWhenServersAndSettingsAreReadOnly()
    {
        if (OperatingSystem.IsLinux() &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            Assert.Ignore("Needs a display.");
        }

        EnsureAvaloniaInitialized();
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-mac-readonly-" + Guid.NewGuid().ToString("N"));
        var clientDir = Path.Combine(tempRoot, "client");
        var userDir = Path.Combine(tempRoot, "user");
        Directory.CreateDirectory(clientDir);
        Directory.CreateDirectory(userDir);
        var catalog = ServerCatalog.GetCatalogFilePath(userDir);
        var settings = ClientSettings.GetDefaultFilePath(userDir);
        ServerCatalog.Save([new SavedServerEntry { Name = "Old", Host = "127.0.0.1", Port = 44406 }], catalog);
        ClientSettings.Save(new ClientSettings(), settings);
        File.SetAttributes(catalog, FileAttributes.ReadOnly);
        File.SetAttributes(settings, FileAttributes.ReadOnly);

        // As in the program: what goes on in the background comes back to the window's thread, not to any other.
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext());
        try
        {
            var win = new MainWindow(
                initialJoinUri: "hnmo://join?host=127.0.0.1&port=44706&season=classic",
                overrideClientRoot: clientDir,
                overrideUserDataDir: userDir,
                autoRefreshOnOpen: false);
            try
            {
                var feedback = win.FindControl<TextBlock>("StatusFeedbackText");
                Assert.That(feedback!.Text, Is.EqualTo(LauncherLocalization.Get("ErrorSaveFailed", win.CurrentLanguage)));
                win.SelectSeason("arena");
                win.SwitchLanguage(LauncherLanguage.Vietnamese);
                Assert.Multiple(() =>
                {
                    Assert.That(win.GetSelectedServer()!.SelectedSeason, Is.EqualTo("arena"));
                    Assert.That(feedback.Text, Is.EqualTo(LauncherLocalization.Get("ErrorSaveFailed", LauncherLanguage.Vietnamese)));
                });

                // Once saving works again, the notice goes away.
                File.SetAttributes(catalog, FileAttributes.Normal);
                File.SetAttributes(settings, FileAttributes.Normal);
                win.SelectSeason("s9");
                Assert.That(feedback.Text, Does.Not.Contain(LauncherLocalization.Get("ErrorSaveFailed", LauncherLanguage.Vietnamese)));
            }
            finally
            {
                win.Close();
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
            File.SetAttributes(catalog, FileAttributes.Normal);
            File.SetAttributes(settings, FileAttributes.Normal);
            for (var i = 0; ; i++)
            {
                try
                {
                    Directory.Delete(tempRoot, recursive: true);
                    break;
                }
                catch (IOException) when (i < 20)
                {
                    Thread.Sleep(50); // a save in the background may still be finishing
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
