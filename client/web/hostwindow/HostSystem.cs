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

    /// <summary>The process of this folder's HNMO.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>Its id and start, or <c>null</c> when it doesn't run.</returns>
    public static (int Id, DateTimeOffset Started)? Running(string root)
    {
        try
        {
            if (!int.TryParse(File.ReadAllText(Path.Combine(root, "save", "hnmo.pid")).Trim(), out var id))
            {
                return null;
            }

            using var process = Process.GetProcessById(id);
            if (process.HasExited)
            {
                return null;
            }

            // The number may belong to another program by now.
            var command = $"/proc/{id}/cmdline";
            if (File.Exists(command) && File.ReadAllText(command) is { Length: > 0 } line
                && !line.Contains("start-hnmo.sh", StringComparison.Ordinal) && !line.Contains("HNMO", StringComparison.Ordinal))
            {
                return null;
            }

            return (id, new DateTimeOffset(process.StartTime));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Opens a web page or a folder with the desktop's own program.</summary>
    /// <param name="target">The address or folder.</param>
    public static void Open(string target)
    {
        var opener = Environment.GetEnvironmentVariable("HNMO_XDG_OPEN") is { Length: > 0 } own ? own : OperatingSystem.IsMacOS() ? "open" : "xdg-open";
        var start = new ProcessStartInfo(opener) { UseShellExecute = false };
        start.ArgumentList.Add(target);
        using var process = Process.Start(start);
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
