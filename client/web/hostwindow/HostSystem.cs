// <copyright file="HostSystem.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.ComponentModel;
using System.Diagnostics;
using HNMO.Tray;

/// <summary>What the window does with this computer: HNMO's own scripts and process, the browser, folders and desktop alerts.</summary>
internal static class HostSystem
{
    /// <summary>Starts HNMO in the background with its own start script, which writes save/hnmo.pid.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>The script's process. Its exit code 75 or 77 says why HNMO doesn't start.</returns>
    public static Process? RunStartScript(string root) => RunScript(root, "start-hnmo.sh");

    /// <summary>Lets HNMO's own stop script stop what is left. It never ends a program which still saves.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>Whether HNMO is stopped.</returns>
    public static async Task<bool> RunStopScriptAsync(string root)
    {
        using var stop = RunScript(root, "stop-hnmo.sh");
        if (stop is null)
        {
            return false;
        }

        await stop.WaitForExitAsync().ConfigureAwait(true);
        return stop.ExitCode == 0;
    }

    /// <summary>This folder's HNMO, however it was started: by the start script, in a terminal, at login or as a service.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>Its id and start, or <c>null</c> when it doesn't run.</returns>
    public static (int Id, DateTimeOffset Started)? Running(string root) => ProgramIn(root, "web");

    /// <summary>Whether an update of this folder is being installed, for which HNMO stops for some minutes.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>Whether the installer runs.</returns>
    public static bool Installing(string root) => ProgramIn(root, Path.Combine("save", "updates")) is not null;

    /// <summary>Opens a web page or a folder with the desktop's own program.</summary>
    /// <param name="target">The address or folder.</param>
    /// <returns>A task which fails when nothing could open it.</returns>
    public static async Task OpenAsync(string target)
    {
        var opener = Environment.GetEnvironmentVariable("HNMO_XDG_OPEN") is { Length: > 0 } own ? own : OperatingSystem.IsMacOS() ? "open" : "xdg-open";
        var start = new ProcessStartInfo(opener) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(target);

        // What it writes may name the address with the host's key: it is read and thrown away. Some openers stay as long as
        // the browser, so only an early failure counts.
        var process = Process.Start(start) ?? throw new InvalidOperationException(opener);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        var ended = process.WaitForExitAsync();
        if (await Task.WhenAny(ended, Task.Delay(TimeSpan.FromSeconds(4))).ConfigureAwait(true) == ended && process.ExitCode != 0)
        {
            throw new InvalidOperationException(target.Split('#')[0]);
        }
    }

    /// <summary>Shows a desktop alert where the computer has them; never fails.</summary>
    /// <param name="text">The text.</param>
    public static void Alert(string text)
    {
        try
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("HNMO_NOTIFY_SEND") is { Length: > 0 } own ? own : "notify-send") { UseShellExecute = false };
            start.ArgumentList.Add("--app-name=HNMO");
            start.ArgumentList.Add("HNMO");
            start.ArgumentList.Add(TrayState.TruncateNotice(text, 200));
            using var process = Process.Start(start);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // A computer without desktop alerts.
        }
    }

    /// <summary>Gets the place of a folder without any link in its path, as the system names the file of a program.</summary>
    /// <param name="folder">An existing folder.</param>
    /// <returns>The place.</returns>
    internal static string RealPath(string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var real = Path.GetPathRoot(full)!;
        foreach (var name in full[real.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(real, name);

            // The target of a link can lie behind another link.
            real = Directory.ResolveLinkTarget(next, returnFinalTarget: true) is { } target ? RealPath(target.FullName) : next;
        }

        return real;
    }

    // The id file alone doesn't tell: a service and a terminal don't write it, and after a restart of the computer its
    // number may be another program's. The file a process was started from does.
    private static (int Id, DateTimeOffset Started)? ProgramIn(string root, string folder)
    {
        if (!Directory.Exists("/proc"))
        {
            return null;
        }

        var place = Path.Combine(RealPath(root), folder) + "/";
        foreach (var entry in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(entry), out var id))
            {
                continue;
            }

            try
            {
                var program = new FileInfo(Path.Combine(entry, "exe")).LinkTarget;
                if (program?.StartsWith(place, StringComparison.Ordinal) != true
                    && (program?.EndsWith("/dotnet", StringComparison.Ordinal) != true || !File.ReadAllText(Path.Combine(entry, "cmdline")).Split('\0').Any(a => a.StartsWith(place, StringComparison.Ordinal))))
                {
                    continue;
                }

                using var process = Process.GetProcessById(id);
                return (id, new DateTimeOffset(process.StartTime));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or Win32Exception)
            {
                // Ended meanwhile, or another user's.
            }
        }

        return null;
    }

    private static Process? RunScript(string root, string name)
    {
        var start = new ProcessStartInfo("bash")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(Path.Combine(root, name));
        foreach (var own in new[] { "HNMO_GUI", "HNMO_FOREGROUND", "HNMO_WINDOW", "DOTNET_ROOT", "DOTNET_BUNDLE_EXTRACT_BASE_DIR" })
        {
            start.Environment.Remove(own);
        }

        var process = Process.Start(start);

        // The output names the sign-up address with its key, so it is read and thrown away.
        process?.BeginOutputReadLine();
        process?.BeginErrorReadLine();
        return process;
    }
}
