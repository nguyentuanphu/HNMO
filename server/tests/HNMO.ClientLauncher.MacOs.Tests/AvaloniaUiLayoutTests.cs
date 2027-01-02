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
    private static readonly Lock AvaloniaInitLock = new();
    private static bool _avaloniaInitialized;
    private static bool _avaloniaSetupAttempted;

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
        if (ShouldSkipAvaloniaUi())
        {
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

            win.MacGpuProbeForTests = () => true;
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

    /// <summary>What was typed for one server is gone from the boxes once a link selects another one.</summary>
    [Test]
    public void HandleIncomingJoinUri_OfAnotherServer_EmptiesTheLoginBoxes()
    {
        if (ShouldSkipAvaloniaUi())
        {
            return;
        }

        EnsureAvaloniaInitialized();
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-mac-join-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var win = new MainWindow(
                initialJoinUri: null,
                overrideClientRoot: tempRoot,
                overrideUserDataDir: Path.Combine(tempRoot, "user"),
                processStarter: _ => null,
                autoRefreshOnOpen: false);
            Assert.That(win.HandleIncomingJoinUri("hnmo://join?host=one.invalid&port=44406&name=One&url=https%3A%2F%2Fone.invalid"), Is.True);
            var nameBox = win.FindControl<TextBox>("PasswordUsernameBox")!;
            var secretBox = win.FindControl<TextBox>("PasswordSecretBox")!;
            nameBox.Text = "hero";
            secretBox.Text = "typed";

            Assert.That(win.HandleIncomingJoinUri("hnmo://join?host=two.invalid&port=44406&name=One&url=https%3A%2F%2Ftwo.invalid"), Is.True);

            Assert.Multiple(() =>
            {
                Assert.That(win.GetSelectedServer()?.WebsiteUrl, Is.EqualTo("https://two.invalid"));
                Assert.That(nameBox.Text, Is.Null.Or.Empty);
                Assert.That(secretBox.Text, Is.Null.Or.Empty);
            });
            win.Close();
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>A saved server without a website only gets one of its own host from a link.</summary>
    /// <param name="website">The website of the link.</param>
    /// <param name="cards">The expected number of saved servers.</param>
    /// <param name="saved">The expected website of the first one.</param>
    [TestCase("https://one.invalid", 1, "https://one.invalid")]
    [TestCase("https://two.invalid", 2, null)]
    public void UpsertServer_WithoutWebsite_OnlyGetsOneOfItsOwnHost(string website, int cards, string? saved)
    {
        var servers = new List<SavedServerEntry>();
        ServerCatalog.UpsertServer(servers, "one.invalid", 44406, "One", "s6", null, null);

        ServerCatalog.UpsertServer(servers, "one.invalid", 44406, "One", "s6", website, null);

        Assert.Multiple(() =>
        {
            Assert.That(servers, Has.Count.EqualTo(cards));
            Assert.That(servers[0].WebsiteUrl, Is.EqualTo(saved));
        });
    }

    [Test]
    public void TryLaunchSelectedServer_SeedsClientLanguageFromLauncher_UnlessAlreadySaved()
    {
        if (ShouldSkipAvaloniaUi())
        {
            return;
        }

        EnsureAvaloniaInitialized();

        var tempRoot = Path.Combine(Path.GetTempPath(), $"hnmo-launch-lang-{Guid.NewGuid():N}");
        var clientDir = Path.Combine(tempRoot, "client");
        var userDir = Path.Combine(tempRoot, "user");
        var configDir = Path.Combine(tempRoot, "cfg");
        Directory.CreateDirectory(Path.Combine(clientDir, "HNMO-game.app", "Contents", "MacOS"));
        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));
        Directory.CreateDirectory(userDir);
        Directory.CreateDirectory(configDir);
        File.WriteAllBytes(Path.Combine(clientDir, "HNMO-game.app", "Contents", "MacOS", "Main"), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(clientDir, "Data", "hnmo.pak"), new byte[] { 1 });
        File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.8\n");

        try
        {
            var win = new MainWindow(
                initialJoinUri: null,
                overrideClientRoot: clientDir,
                overrideUserDataDir: userDir,
                processStarter: _ => null,
                autoRefreshOnOpen: false)
            {
                UserConfigRootForTests = configDir,
                MacGpuProbeForTests = () => true,
            };

            win.SwitchLanguage(LauncherLanguage.Vietnamese);
            Assert.That(win.HandleIncomingJoinUri("hnmo://join?host=realm.hnmo.vn&port=44406&name=Alpha&season=classic"), Is.True);
            Assert.That(win.TryLaunchSelectedServer(), Is.True);

            var iniPath = Path.Combine(configDir, ConfigIniSettingsStore.UserConfigFileName);
            Assert.That(ConfigIniSettingsStore.Load(iniPath).Locale, Is.EqualTo("vi"));

            const string savedEnContent = "[UI]\nLocale=en\n# player-saved\n";
            File.WriteAllText(iniPath, savedEnContent);
            Assert.That(win.TryLaunchSelectedServer(), Is.True);
            Assert.That(File.ReadAllText(iniPath), Is.EqualTo(savedEnContent));
            Assert.That(ConfigIniSettingsStore.Load(iniPath).Locale, Is.EqualTo("en"));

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
    public void TryLaunchSelectedServer_WhenMacGpuTooOld_DoesNotStartAndShowsExactTextEnVi()
    {
        if (ShouldSkipAvaloniaUi())
        {
            return;
        }

        EnsureAvaloniaInitialized();

        var tempRoot = Path.Combine(Path.GetTempPath(), $"hnmo-mac-gpu-{Guid.NewGuid():N}");
        var clientDir = Path.Combine(tempRoot, "client");
        var userDir = Path.Combine(tempRoot, "user");
        Directory.CreateDirectory(Path.Combine(clientDir, "HNMO-game.app", "Contents", "MacOS"));
        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));
        Directory.CreateDirectory(userDir);
        File.WriteAllBytes(Path.Combine(clientDir, "HNMO-game.app", "Contents", "MacOS", "Main"), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(clientDir, "Data", "hnmo.pak"), new byte[] { 1 });
        File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.9\n");
        try
        {
            var startCalls = 0;
            var win = new MainWindow(
                initialJoinUri: null,
                overrideClientRoot: clientDir,
                overrideUserDataDir: userDir,
                processStarter: _ =>
                {
                    startCalls++;
                    return null;
                },
                autoRefreshOnOpen: false)
            {
                MacGpuProbeForTests = () => false,
            };

            Assert.That(win.HandleIncomingJoinUri("hnmo://join?host=realm.hnmo.vn&port=44406&name=Alpha&season=classic"), Is.True);

            win.SwitchLanguage(LauncherLanguage.English);
            Assert.That(win.TryLaunchSelectedServer(), Is.False);
            Assert.That(startCalls, Is.EqualTo(0));
            var statusText = win.FindControl<Avalonia.Controls.TextBlock>("StatusFeedbackText")?.Text;
            Assert.That(statusText, Is.EqualTo("This Mac's graphics chip is too old for the installed game. You can play in the browser."));

            win.SwitchLanguage(LauncherLanguage.Vietnamese);
            Assert.That(win.TryLaunchSelectedServer(), Is.False);
            Assert.That(startCalls, Is.EqualTo(0));
            statusText = win.FindControl<Avalonia.Controls.TextBlock>("StatusFeedbackText")?.Text;
            Assert.That(statusText, Is.EqualTo("Chip đồ họa của máy Mac này quá cũ để chạy bản cài đặt. Bạn có thể chơi trên trình duyệt."));

            win.Close();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch (IOException) { }
            }
        }
    }

    [Test]
    public void TryLaunchSelectedServer_WhenMacGpuCheckFails_StartsGameAsToday()
    {
        if (ShouldSkipAvaloniaUi())
        {
            return;
        }

        EnsureAvaloniaInitialized();

        var tempRoot = Path.Combine(Path.GetTempPath(), $"hnmo-mac-gpu-{Guid.NewGuid():N}");
        var clientDir = Path.Combine(tempRoot, "client");
        var userDir = Path.Combine(tempRoot, "user");
        Directory.CreateDirectory(Path.Combine(clientDir, "HNMO-game.app", "Contents", "MacOS"));
        Directory.CreateDirectory(Path.Combine(clientDir, "Data"));
        Directory.CreateDirectory(userDir);
        File.WriteAllBytes(Path.Combine(clientDir, "HNMO-game.app", "Contents", "MacOS", "Main"), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(clientDir, "Data", "hnmo.pak"), new byte[] { 1 });
        File.WriteAllText(Path.Combine(clientDir, "version.txt"), "1.0.9\n");
        try
        {
            System.Diagnostics.ProcessStartInfo? captured = null;
            var win = new MainWindow(
                initialJoinUri: null,
                overrideClientRoot: clientDir,
                overrideUserDataDir: userDir,
                processStarter: psi =>
                {
                    captured = psi;
                    return null;
                },
                autoRefreshOnOpen: false)
            {
                MacGpuProbeForTests = () => null,
            };

            Assert.That(win.HandleIncomingJoinUri("hnmo://join?host=realm.hnmo.vn&port=44406&name=Alpha&season=classic"), Is.True);
            Assert.That(win.TryLaunchSelectedServer(), Is.True);
            Assert.That(captured, Is.Not.Null);
            win.Close();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch (IOException) { }
            }
        }
    }

    [Test]
    public void SettingsWindow_SavesToThePlayersStore_AndKeepsWhatWasNotChanged()
    {
        if (ShouldSkipAvaloniaUi())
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
            var window = new SettingsWindow(clientDir, LauncherLanguage.Vietnamese, new ClientSettings(), iniPath: iniPath, settingsPath: settingsPath);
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
        if (ShouldSkipAvaloniaUi())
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
        if (ShouldSkipAvaloniaUi())
        {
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

        if (ShouldSkipAvaloniaUi())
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

    private static bool ShouldSkipAvaloniaUi()
    {
        if (OperatingSystem.IsLinux() &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            // Linux CI headless jobs without an X11/Wayland server run Core + viewmodel tests cleanly.
            return true;
        }

        if (OperatingSystem.IsMacOS())
        {
            // Program.BuildAvaloniaApp() uses Avalonia.Native on macOS, whose SetupWithoutStarting() throws
            // "IDispatcherImpl belongs to a different thread" on NUnit's non-main worker thread.
            Assert.Ignore("Avalonia.Native requires the macOS main thread (unavailable on NUnit worker threads without Avalonia.Headless).");
            return true;
        }

        return false;
    }

    /// <summary>Read-only files of the player don't end the launcher: it goes on and says so in the player's language.</summary>
    [Test]
    public void MainWindow_GoesOnWhenServersAndSettingsAreReadOnly()
    {
        if (ShouldSkipAvaloniaUi())
        {
            return;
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
                Assert.That(feedback!.Text, Does.Contain(LauncherLocalization.Get("ErrorSaveFailed", win.CurrentLanguage)));
                win.SelectSeason("arena");
                win.SwitchLanguage(LauncherLanguage.Vietnamese);
                Assert.Multiple(() =>
                {
                    Assert.That(win.GetSelectedServer()!.SelectedSeason, Is.EqualTo("arena"));
                    Assert.That(feedback.Text, Does.Contain(LauncherLocalization.Get("ErrorSaveFailed", LauncherLanguage.Vietnamese)));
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
        lock (AvaloniaInitLock)
        {
            if (_avaloniaInitialized || Application.Current is not null)
            {
                _avaloniaInitialized = true;
                return;
            }

            if (_avaloniaSetupAttempted)
            {
                throw new InvalidOperationException("Avalonia AppBuilder.SetupWithoutStarting() already ran and did not complete.");
            }

            _avaloniaSetupAttempted = true;
            Program.BuildAvaloniaApp().SetupWithoutStarting();
            _avaloniaInitialized = true;
        }
    }

    [Test]
    public void MainWindow_BrandPalette_AppliesLightDarkBadAndSwitchesServers()
    {
        if (ShouldSkipAvaloniaUi())
        {
            return;
        }

        EnsureAvaloniaInitialized();

        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-mac-brand-" + Guid.NewGuid().ToString("N"));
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
                var light = new SavedServerEntry
                {
                    Name = "Light MU",
                    Host = "light.example.com",
                    Port = 44406,
                    AccentColor = "#1E56A0",
                    BackgroundColor = "#F3F6FA",
                    PanelColor = "#FFFFFF",
                    TextColor = "#1A202C",
                };
                var dark = new SavedServerEntry
                {
                    Name = "Dark MU",
                    Host = "dark.example.com",
                    Port = 44406,
                    AccentColor = "#C084FC",
                    BackgroundColor = "#12101A",
                    PanelColor = "#1C1829",
                    TextColor = "#F3EFFA",
                };

                win.SetTestServers([light, dark], light.GetStableKey());
                Assert.That(win.ActiveBrandPalette.BgWindow, Is.EqualTo(new HNMO.ClientLauncher.Core.BrandRgb(0xF3, 0xF6, 0xFA)));
                Assert.That(win.DeveloperCreditText, Does.Contain("Powered by HNMO"));

                win.SetTestServers([light, dark], dark.GetStableKey());
                Assert.That(win.ActiveBrandPalette.BgWindow, Is.EqualTo(new HNMO.ClientLauncher.Core.BrandRgb(0x12, 0x10, 0x1A)));
                Assert.That(win.DeveloperCreditText, Does.Contain("Powered by HNMO"));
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
                Directory.Delete(tempRoot, recursive: true);
            }
        }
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

    [Test]
    public void MacOsUiFixes_LocalizationCopyMarkupAndPaletteHelpers()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LauncherLocalization.Get("SettingsWindowed", LauncherLanguage.Vietnamese), Is.EqualTo("Cửa sổ"));
            Assert.That(LauncherLocalization.Get("NoNewsSummaryNotReady", LauncherLanguage.English), Does.Not.Contain("Select Play"));
            Assert.That(LauncherLocalization.Get("NoNewsSummaryNotReady", LauncherLanguage.Vietnamese), Does.Not.Contain("Chơi ngay"));
            Assert.That(LauncherLocalization.Get("SupportCopyCommand", LauncherLanguage.Vietnamese), Is.EqualTo("Sao chép lệnh"));
            Assert.That(LauncherLocalization.Get("SupportCommandCopied", LauncherLanguage.English), Does.Contain(SupportWindow.GatekeeperCommand));
            Assert.That(SupportWindow.GatekeeperCommand, Is.EqualTo("xattr -cr /Applications/HNMO.app"));
            Assert.That(LauncherLocalization.Get("SupportMacGatekeeperTip", LauncherLanguage.English), Does.Contain("Open Anyway"));
            Assert.That(LauncherLocalization.Get("SupportMacGatekeeperTip", LauncherLanguage.Vietnamese), Does.Contain("Vẫn mở"));
            Assert.That(LauncherThemeColors.IsLight(new BrandRgb(0xF5, 0xF7, 0xFA)), Is.True);
            Assert.That(LauncherThemeColors.IsLight(new BrandRgb(0x11, 0x16, 0x13)), Is.False);
        });

        var macOsDir = FindMacOsLauncherProjectDir();
        var appAxaml = File.ReadAllText(Path.Combine(macOsDir, "App.axaml"));
        var mainAxaml = File.ReadAllText(Path.Combine(macOsDir, "MainWindow.axaml"));
        var mainCs = File.ReadAllText(Path.Combine(macOsDir, "MainWindow.axaml.cs"));
        var settingsAxaml = File.ReadAllText(Path.Combine(macOsDir, "SettingsWindow.axaml"));
        var supportAxaml = File.ReadAllText(Path.Combine(macOsDir, "SupportWindow.axaml"));
        var phoneCs = File.ReadAllText(Path.Combine(macOsDir, "PhoneWindow.cs"));
        var themeCs = File.ReadAllText(Path.Combine(macOsDir, "LauncherThemeColors.cs"));

        Assert.Multiple(() =>
        {
            Assert.That(appAxaml, Does.Contain("VerticalContentAlignment\" Value=\"Center\""));
            Assert.That(appAxaml, Does.Contain("Padding\" Value=\"12,7\""));
            Assert.That(appAxaml, Does.Contain("DynamicResource HnmoBtnHoverBack"));
            Assert.That(appAxaml, Does.Contain("DynamicResource HnmoBtnDisabledBack"));
            Assert.That(appAxaml, Does.Contain("DynamicResource HnmoBtnDisabledFore"));
            Assert.That(appAxaml, Does.Contain("DynamicResource HnmoAccentHover"));
            Assert.That(mainAxaml, Does.Contain("Padding=\"0,3,0,1\""));
            Assert.That(mainAxaml, Does.Contain("LineHeight=\"17\""));
            Assert.That(mainAxaml, Does.Contain("RowDefinitions=\"54,8\""));
            Assert.That(mainAxaml, Does.Contain("TextWrapping=\"Wrap\" MaxLines=\"3\""));
            Assert.That(settingsAxaml, Does.Contain("Margin=\"0,0,14,0\""));
            Assert.That(supportAxaml, Does.Contain("Margin=\"0,0,14,0\""));
            Assert.That(supportAxaml, Does.Contain("CopyGatekeeperCommandButton"));
            Assert.That(File.ReadAllText(Path.Combine(macOsDir, "SupportWindow.axaml.cs")), Does.Contain("SupportSaveLogin"));
            Assert.That(themeCs, Does.Contain("ExpanderHeaderBackground"));
            Assert.That(mainCs, Does.Contain("NoNewsSummaryNotReady"));
            Assert.That(mainCs, Does.Contain("this.GetPrimaryCtaAction() == PrimaryCtaAction.DownloadClient ? \"NoNewsSummaryNotReady\" : \"NoNewsSummary\""));
            Assert.That(mainCs, Does.Contain("3 => 3,"));
            Assert.That(mainCs, Does.Contain("new UpdateConfirmWindow(plan.TargetVersion, sizeMb, this._language, this._palette)"));
            Assert.That(mainCs, Does.Contain("new SettingsWindow(this.ResolveActiveClientRoot(), this._language, this._settings, this._userDataDir, this._palette)"));
            Assert.That(mainCs, Does.Contain("new NewsModalWindow(this._selectedServer, this._language, this._palette)"));
            Assert.That(mainCs, Does.Contain("new PhoneWindow(server, this._language, this._palette)"));
            Assert.That(mainCs, Does.Contain("new ServerInputWindow(this._language, this._palette)"));
            Assert.That(phoneCs, Does.Contain("Tag = \"QrFrame\""));
            Assert.That(themeCs, Does.Contain("CheckBoxCheckBackgroundFillChecked"));
            Assert.That(themeCs, Does.Contain("SliderTrackValueFill"));
            Assert.That(themeCs, Does.Contain("ApplyVietnameseTypography"));
            Assert.That(File.ReadAllText(Path.Combine(macOsDir, "App.axaml.cs")), Does.Contain("LauncherThemeColors.ApplyVietnameseTypography();"));
            Assert.That(File.ReadAllText(Path.Combine(macOsDir, "Program.cs")), Does.Contain("DefaultFamilyName = \".AppleSystemUIFont\""));
        });
    }

    [Test]
    public void VietnameseUppercaseMarks_DrawnHeightFitsWithinLineHeight()
    {
        const string sample = "Ấ Ở Ẫ Ổ";
        var skName = OperatingSystem.IsMacOS() ? ".AppleSystemUIFont" : null;
        foreach (var size in new[] { 11.0, 11.5, 12.0, 12.5, 13.0, 14.0, 20.0 })
        {
            var lineHeight = LauncherThemeColors.VietnameseLineHeight(size);
            foreach (var bold in new[] { false, true })
            {
                var skStyle = bold ? SkiaSharp.SKFontStyle.Bold : SkiaSharp.SKFontStyle.Normal;
                using var skTypeface = SkiaSharp.SKTypeface.FromFamilyName(skName, skStyle);
                using var skFont = new SkiaSharp.SKFont(skTypeface, (float)size);
                skFont.GetFontMetrics(out var metrics);
                skFont.MeasureText(sample, out var bounds);
                Assert.That(bounds.Height, Is.LessThanOrEqualTo(lineHeight), $"'{sample}' taller than line at {size}px bold={bold}");
                if (OperatingSystem.IsMacOS())
                {
                    var naturalLine = -metrics.Ascent + metrics.Descent + metrics.Leading;
                    var baseline = -metrics.Ascent + ((lineHeight - naturalLine) / 2.0);
                    Assert.That(baseline + bounds.Top, Is.GreaterThanOrEqualTo(0), $"'{sample}' clipped at top at {size}px bold={bold}");
                    Assert.That(baseline + bounds.Bottom, Is.LessThanOrEqualTo(lineHeight), $"'{sample}' clipped at bottom at {size}px bold={bold}");
                }
            }
        }
    }

    [Test]
    public void MainWindow_DisplaysJoinSignInHintAbovePrimaryCta_InEnglishAndVietnamese_WithoutScrolling()
    {
        if (ShouldSkipAvaloniaUi())
        {
            return;
        }

        EnsureAvaloniaInitialized();

        const string expectedEn = "Sign in on the web or with your password before you join the server.";
        const string expectedVi = "Đăng nhập web hoặc bằng mật khẩu trước khi vào server.";

        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-mac-join-hint-" + Guid.NewGuid().ToString("N"));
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
            win.Show();
            try
            {
                win.ApplyTemplate();
                var rootContent = win.Content as Control;
                Assert.That(rootContent, Is.Not.Null);
                var shotDir = Environment.GetEnvironmentVariable("HNMO_LAUNCHER_SHOT_DIR");
                var shotTag = Environment.GetEnvironmentVariable("HNMO_LAUNCHER_SHOT_TAG") ?? "mac";
                var defaultWidth = win.Width;
                var defaultHeight = win.Height;

                foreach (var (lang, expectedText, code) in new[]
                {
                    (LauncherLanguage.English, expectedEn, "en"),
                    (LauncherLanguage.Vietnamese, expectedVi, "vi"),
                })
                {
                    win.SwitchLanguage(lang);
                    foreach (var (w, h, sizeTag) in new[] { (defaultWidth, defaultHeight, "default"), (win.MinWidth, win.MinHeight, "min") })
                    {
                        win.Width = w;
                        win.Height = h;
                        win.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();
                        rootContent!.Measure(new Size(w, h));
                        rootContent.Arrange(new Rect(0, 0, w, h));
                        win.UpdateLayout();

                        if (sizeTag == "default" && !string.IsNullOrWhiteSpace(shotDir))
                        {
                            Directory.CreateDirectory(shotDir);
                            using var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(
                                new PixelSize((int)Math.Round(w), (int)Math.Round(h)),
                                new Vector(96, 96));
                            bmp.Render(win);
                            using var stream = File.Create(Path.Combine(shotDir, $"{shotTag}-{code}.png"));
#pragma warning disable CS0618
                            bmp.Save(stream);
#pragma warning restore CS0618
                        }

                        var hint = win.FindControl<TextBlock>("JoinSignInHintText");
                        var cta = win.FindControl<Button>("PrimaryCtaButton");
                        var rightCard = win.FindControl<Border>("RightColumnCardBorder");
                        var feedback = win.FindControl<TextBlock>("StatusFeedbackText");
                        var heroStatus = win.FindControl<TextBlock>("HeroStatusLabel");

                        Assert.Multiple(() =>
                        {
                            Assert.That(hint, Is.Not.Null, $"JoinSignInHintText missing ({code}, {sizeTag})");
                            Assert.That(cta, Is.Not.Null);
                            Assert.That(rightCard, Is.Not.Null);
                            Assert.That(feedback, Is.Not.Null);
                            Assert.That(heroStatus, Is.Not.Null);
                        });
                        if (hint is null || cta is null || rightCard is null || feedback is null || heroStatus is null)
                        {
                            return;
                        }

                        var hintTopLeft = hint.TranslatePoint(default, rightCard)!.Value;
                        var hintBottomRight = hint.TranslatePoint(new Point(hint.Bounds.Width, hint.Bounds.Height), rightCard)!.Value;
                        var ctaTopLeft = cta.TranslatePoint(default, rightCard)!.Value;
                        var feedbackBottomRight = feedback.TranslatePoint(new Point(feedback.Bounds.Width, feedback.Bounds.Height), rightCard)!.Value;
                        var cardInRoot = rightCard.TranslatePoint(new Point(0, rightCard.Bounds.Height), rootContent)!.Value;

                        Assert.Multiple(() =>
                        {
                            Assert.That(hint.IsVisible, Is.True, $"JoinSignInHintText must be visible ({code}, {sizeTag})");
                            Assert.That(hint.Text, Is.EqualTo(expectedText), $"Unexpected text ({code}, {sizeTag})");
                            Assert.That(hint.DesiredSize.Width, Is.GreaterThan(0));
                            Assert.That(hint.DesiredSize.Height, Is.GreaterThan(0));
                            Assert.That(hint.Bounds.Width, Is.GreaterThanOrEqualTo(hint.DesiredSize.Width), $"Hint horizontally clipped ({code}, {sizeTag})");
                            Assert.That(hint.Bounds.Height, Is.GreaterThanOrEqualTo(hint.DesiredSize.Height), $"Hint vertically clipped ({code}, {sizeTag})");
                            Assert.That(heroStatus.Bounds.Width, Is.GreaterThanOrEqualTo(heroStatus.DesiredSize.Width), $"HeroStatusLabel horizontally clipped ({code}, {sizeTag})");
                            Assert.That(hintBottomRight.Y, Is.LessThanOrEqualTo(ctaTopLeft.Y), $"Hint must be above PrimaryCtaButton ({code}, {sizeTag})");
                            Assert.That(hintTopLeft.Y, Is.GreaterThanOrEqualTo(feedbackBottomRight.Y), $"Hint must not overlap StatusFeedbackText ({code}, {sizeTag})");
                            Assert.That(hintBottomRight.X, Is.LessThanOrEqualTo(rightCard.Bounds.Width), $"Hint must fit inside RightColumnCardBorder ({code}, {sizeTag})");
                            Assert.That(cardInRoot.Y, Is.LessThanOrEqualTo(h), $"RightColumnCardBorder clipped below {w}x{h} ({code})");
                        });
                    }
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
}
