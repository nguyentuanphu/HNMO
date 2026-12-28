// <copyright file="Program.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using HNMO.Tray;

/// <summary>The host window for Linux and macOS: <c>HNMO.HostWindow &lt;HNMO folder&gt;</c>. One window per folder.</summary>
internal static class Program
{
    /// <summary>The exit code which tells start-hnmo.sh that no window opened: it goes on with its own dialogs.</summary>
    private const int NoWindow = 3;

    [STAThread]
    private static int Main(string[] args)
    {
        var root = Path.GetFullPath(args.FirstOrDefault() ?? Path.Combine(AppContext.BaseDirectory, ".."));
        var again = args.Contains("--again");
        using var single = SingleWindow.Take(root, again ? TimeSpan.FromSeconds(15) : TimeSpan.Zero);
        if (single is null)
        {
            return 0; // the window which is open comes to the front
        }

        try
        {
            var builder = AppBuilder.Configure(() => new HostWindowApp(root, single, again))
                .UsePlatformDetect()
                .With(new MacOSPlatformOptions
                {
                    ShowInDock = true,
                    DisableDefaultApplicationMenuItems = false,
                });
            if (OperatingSystem.IsMacOS())
            {
                builder = builder.With(new FontManagerOptions { DefaultFamilyName = ".AppleSystemUIFont" });
            }

            return builder.StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
        }
        catch (Exception ex) when (!HostWindowApp.Opened)
        {
            // No screen or a missing library: HNMO itself goes on without the window.
            TrayLog.Write(root, "The host window could not open: " + ex.Message);
            Console.Error.WriteLine("The host window could not open: " + ex.Message);
            return NoWindow;
        }
    }
}

/// <summary>The application of the window.</summary>
internal sealed class HostWindowApp(string root, SingleWindow? single, bool again = false) : Application
{
    internal static readonly (string En, string Vi) HostWindowMenuItem = ("Host window", "Cửa sổ server");

    public static bool Opened { get; private set; }

    public override void Initialize()
    {
        this.Name = "HNMO";
        Ui.ApplyVietnameseTypography();

        // Follow system light/dark appearance by default; HostWindow aligns its own theme variant with the rendered palette.
        this.RequestedThemeVariant = ThemeVariant.Default;
        this.Styles.Add(new FluentTheme
        {
            Palettes =
            {
                [ThemeVariant.Dark] = new ColorPaletteResources { Accent = Color.Parse("#4f8a68") },
                [ThemeVariant.Light] = new ColorPaletteResources { Accent = Color.Parse("#4f8a68") },
            },
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (this.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var program = Environment.ProcessPath;
            var installed = StampOf(program);
            var session = new HostSession(root, TraySettings.Load(root), () => desktop.Shutdown());
            var window = new HostWindow(session);
            session.CameBack = () =>
            {
                // An update replaced this program too: open the new one in its place.
                if (program is not null && StampOf(program) is { } now && now != installed)
                {
                    var next = new ProcessStartInfo(program) { UseShellExecute = false };
                    next.ArgumentList.Add(root);
                    next.ArgumentList.Add("--again");
                    try
                    {
                        using var process = Process.Start(next);
                        session.Leave();
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                    {
                        // This one goes on: it only lacks what is new.
                        TrayLog.Write(root, "The updated host window could not open: " + ex.Message);
                    }
                }
            };
            desktop.MainWindow = window;
            DispatcherTimer? asked = null;
            TrayIcon? trayIcon = null;
            PosixSignalRegistration? sigTerm = null;
            PosixSignalRegistration? sigInt = null;

            if (!OperatingSystem.IsWindows() && !string.IsNullOrEmpty(root))
            {
                trayIcon = this.SetupTray(session, window);
            }

            window.SetTrayAvailable(trayIcon is not null);

            if (this.TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
            {
                activatable.Activated += (_, args) =>
                {
                    if (args.Kind == ActivationKind.Reopen)
                    {
                        Dispatcher.UIThread.Post(window.ShowAgain);
                    }
                };
            }

            if (!OperatingSystem.IsWindows() && !string.IsNullOrEmpty(root))
            {
                void HandleSignal(PosixSignalContext context)
                {
                    if (Opened && !session.Leaving)
                    {
                        context.Cancel = true;
                        Dispatcher.UIThread.Post(session.Leave);
                    }
                }

                sigTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, HandleSignal);
                sigInt = PosixSignalRegistration.Create(PosixSignal.SIGINT, HandleSignal);
            }

            desktop.Exit += (_, _) =>
            {
                asked?.Stop();
                sigTerm?.Dispose();
                sigInt?.Dispose();
                if (trayIcon is not null)
                {
                    trayIcon.IsVisible = false;
                    trayIcon.Dispose();
                }

                session.Dispose();
            };
            window.Opened += (_, _) => Opened = true;
            session.Follow(window);
            if (!again)
            {
                _ = session.StartAsync();
            }

            if (single is not null)
            {
                asked = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                asked.Tick += (_, _) =>
                {
                    if (single.WasAskedFor())
                    {
                        window.ShowAgain();
                    }
                };
                asked.Start();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Builds the seven tray menu entries matching the Windows tray menu.</summary>
    /// <param name="window">The host window receiving the actions.</param>
    /// <returns>The seven menu entries with separators encoded as null entries.</returns>
    internal static IReadOnlyList<(string En, string Vi, Action Click)?> BuildTrayMenuEntries(HostWindow window) =>
    [
        (HostWindowMenuItem.En, HostWindowMenuItem.Vi, window.ShowAgain),
        null,
        ("Open the game", "Mở game", () => _ = window.OpenGameFromMenuAsync()),
        ("Open the admin panel", "Mở trang quản trị", () => _ = window.OpenAdminPanelFromMenuAsync()),
        ("Show the log", "Xem nhật ký", () => _ = window.OpenLogFromMenuAsync()),
        null,
        ("Restart HNMO", "Khởi động lại HNMO", () => _ = window.RestartFromMenuAsync()),
        ("Stop HNMO", "Tắt HNMO", () => _ = window.StopFromMenuAsync()),
        ("Quit (stop HNMO and close)", "Thoát (tắt HNMO và đóng)", () => _ = window.QuitFromMenuAsync()),
    ];

    /// <summary>Parses a <c>org.freedesktop.DBus.NameHasOwner</c> reply from <c>dbus-send</c> or <c>gdbus</c>.</summary>
    /// <param name="output">Standard output from the D-Bus query tool.</param>
    /// <returns><c>true</c> when <c>org.kde.StatusNotifierWatcher</c> is owned; otherwise <c>false</c>.</returns>
    internal static bool ParseStatusNotifierHasOwner(string? output) =>
        !string.IsNullOrWhiteSpace(output)
        && (output.Contains("boolean true", StringComparison.OrdinalIgnoreCase)
            || output.Contains("(true,)", StringComparison.OrdinalIgnoreCase));

    /// <summary>Outcome of probing a D-Bus CLI helper for <c>org.kde.StatusNotifierWatcher</c>.</summary>
    internal enum DbusProbeOutcome
    {
        Unavailable,
        NotOwned,
        Owned,
        TimedOut,
    }

    /// <summary>Returns whether the current Unix desktop offers a tray icon area.</summary>
    /// <returns><c>true</c> on macOS or on Linux when <c>org.kde.StatusNotifierWatcher</c> is active.</returns>
    internal static bool DesktopOffersTray()
    {
        if (OperatingSystem.IsMacOS())
        {
            return true;
        }

        if (!OperatingSystem.IsLinux()
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS")))
        {
            return false;
        }

        return ProbeToolsWithTimeout(
        [
            ("dbus-send", "--session --print-reply --dest=org.freedesktop.DBus /org/freedesktop/DBus org.freedesktop.DBus.NameHasOwner string:org.kde.StatusNotifierWatcher"),
            ("gdbus", "call --session --dest org.freedesktop.DBus --object-path /org/freedesktop/DBus --method org.freedesktop.DBus.NameHasOwner org.kde.StatusNotifierWatcher"),
        ],
        TimeSpan.FromSeconds(1));
    }

    /// <summary>Runs D-Bus probe tools in order; stops immediately on <see cref="DbusProbeOutcome.Owned"/> or <see cref="DbusProbeOutcome.TimedOut"/>.</summary>
    /// <param name="tools">Ordered <c>(tool, arguments)</c> candidates.</param>
    /// <param name="timeout">Maximum duration allowed per probe tool.</param>
    /// <param name="probeFunc">Optional override probe delegate for tests.</param>
    /// <returns><c>true</c> when a tool reports the watcher is owned; otherwise <c>false</c>.</returns>
    internal static bool ProbeToolsWithTimeout(
        IReadOnlyList<(string Tool, string Arguments)> tools,
        TimeSpan timeout,
        Func<string, string, TimeSpan, DbusProbeOutcome>? probeFunc = null)
    {
        var runner = probeFunc ?? TryProbeDbus;
        foreach (var (tool, arguments) in tools)
        {
            var outcome = runner(tool, arguments, timeout);
            if (outcome == DbusProbeOutcome.Owned)
            {
                return true;
            }

            // Do not wait on a second tool when the session bus already timed out.
            if (outcome == DbusProbeOutcome.TimedOut)
            {
                return false;
            }
        }

        return false;
    }

    internal static DbusProbeOutcome TryProbeDbus(string tool, string arguments, TimeSpan timeout)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(tool, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null)
            {
                return DbusProbeOutcome.Unavailable;
            }

            using var cts = new CancellationTokenSource(timeout);
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            try
            {
                process.WaitForExitAsync(cts.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                }

                // Avoid lingering pipes after terminating the timed-out process tree.
                try
                {
                    Task.WhenAll(stdoutTask, stderrTask).Wait(TimeSpan.FromMilliseconds(200));
                }
                catch (AggregateException)
                {
                }

                return DbusProbeOutcome.TimedOut;
            }

            Task.WhenAll(stdoutTask, stderrTask).Wait(TimeSpan.FromMilliseconds(200));
            if (process.ExitCode != 0)
            {
                return DbusProbeOutcome.NotOwned;
            }

            var output = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
            return ParseStatusNotifierHasOwner(output) ? DbusProbeOutcome.Owned : DbusProbeOutcome.NotOwned;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return DbusProbeOutcome.Unavailable;
        }
    }

    private TrayIcon? SetupTray(HostSession session, HostWindow window)
    {
        if (!DesktopOffersTray())
        {
            return null;
        }

        try
        {
            var menu = new NativeMenu();
            var localized = new List<(NativeMenuItem Item, string En, string Vi)>();
            foreach (var entry in BuildTrayMenuEntries(window))
            {
                if (entry is not { } itemData)
                {
                    menu.Items.Add(new NativeMenuItemSeparator());
                    continue;
                }

                var item = new NativeMenuItem(TrayState.L(itemData.En, itemData.Vi, session.Settings.Language));
                item.Click += (_, _) => itemData.Click();
                menu.Items.Add(item);
                localized.Add((item, itemData.En, itemData.Vi));
            }

            menu.Items.Add(new NativeMenuItemSeparator());
            var credit = new NativeMenuItem(TrayState.DeveloperCreditText(session.Settings.Language)) { IsEnabled = false };
            menu.Items.Add(credit);

            window.LanguageChanged = () =>
            {
                var lang = session.Settings.Language;
                foreach (var (item, en, vi) in localized)
                {
                    item.Header = TrayState.L(en, vi, lang);
                }

                credit.Header = TrayState.DeveloperCreditText(lang);
            };

            using var picture = typeof(HostWindow).Assembly.GetManifestResourceStream("HNMO.HostWindow.HNMOIcon.png");
            var windowIcon = picture is not null ? new WindowIcon(picture) : null;
            var icon = new TrayIcon
            {
                Icon = windowIcon,
                ToolTipText = "HNMO",
                Menu = menu,
                IsVisible = true,
            };
            icon.Clicked += (_, _) => window.ShowAgain();
            TrayIcon.SetIcons(this, new TrayIcons { icon });
            return icon;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or PlatformNotSupportedException)
        {
            TrayLog.Write(root, "Could not create tray icon: " + ex.Message);
            return null;
        }
    }

    private static (long Size, DateTime Written)? StampOf(string? path) =>
        path is not null && new FileInfo(path) is { Exists: true } file ? (file.Length, file.LastWriteTimeUtc) : null;
}

/// <summary>One window per HNMO folder: a second start only brings the first to the front.</summary>
internal sealed class SingleWindow : IDisposable
{
    private readonly FileStream _lock;
    private readonly string _request;

    private SingleWindow(FileStream held, string request)
    {
        this._lock = held;
        this._request = request;
    }

    /// <summary>Takes the folder's place, or asks the window which has it to show itself.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="wait">How long to wait for a window which is closing.</param>
    /// <returns>The place, or <c>null</c> when another window has it.</returns>
    public static SingleWindow? Take(string root, TimeSpan wait)
    {
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "save", "logs")).FullName, ".window");
        var end = DateTime.UtcNow + wait;
        while (true)
        {
            try
            {
                return new SingleWindow(new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None), file + ".show");
            }
            catch (IOException) when (DateTime.UtcNow < end)
            {
                Thread.Sleep(200);
            }
            catch (IOException)
            {
                File.WriteAllText(file + ".show", string.Empty);
                return null;
            }
        }
    }

    public bool WasAskedFor()
    {
        if (!File.Exists(this._request))
        {
            return false;
        }

        File.Delete(this._request);
        return true;
    }

    public void Dispose() => this._lock.Dispose();
}
