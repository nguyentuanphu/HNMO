// <copyright file="Program.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using HNMO.Tray;

/// <summary>The host window for Linux: <c>HNMO.HostWindow &lt;HNMO folder&gt;</c>. One window per folder.</summary>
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
            return AppBuilder.Configure(() => new HostWindowApp(root, single, again)).UsePlatformDetect().StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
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
    public static bool Opened { get; private set; }

    public override void Initialize()
    {
        this.RequestedThemeVariant = ThemeVariant.Dark;
        this.Styles.Add(new FluentTheme { Palettes = { [ThemeVariant.Dark] = new ColorPaletteResources { Accent = Color.Parse("#4f8a68") } } });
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
            desktop.Exit += (_, _) => session.Dispose();
            window.Opened += (_, _) => Opened = true;
            session.Follow(window);
            if (!again)
            {
                _ = session.StartAsync();
            }

            if (single is not null)
            {
                var asked = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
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
