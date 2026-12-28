// <copyright file="HostSystem.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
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
        if (await Task.WhenAny(ended, Task.Delay(TimeSpan.FromSeconds(4))).ConfigureAwait(true) == ended)
        {
            var exitCode = process.ExitCode;
            process.Dispose();
            if (exitCode != 0)
            {
                throw new InvalidOperationException(target.Split('#')[0]);
            }
        }
        else
        {
            _ = ended.ContinueWith(static (_, state) => ((Process)state!).Dispose(), process, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    /// <summary>Shows a desktop alert where the computer has them; never fails.</summary>
    /// <param name="text">The text.</param>
    public static void Alert(string text)
    {
        try
        {
            var body = TrayState.TruncateNotice(text, 200);
            if (Environment.GetEnvironmentVariable("HNMO_NOTIFY_SEND") is { Length: > 0 } notifyOverride)
            {
                var start = new ProcessStartInfo(notifyOverride) { UseShellExecute = false };
                start.ArgumentList.Add("--app-name=HNMO");
                start.ArgumentList.Add("HNMO");
                start.ArgumentList.Add(body);
                using var process = Process.Start(start);
                return;
            }

            if (OperatingSystem.IsMacOS())
            {
                var osascript = Environment.GetEnvironmentVariable("HNMO_OSASCRIPT") is { Length: > 0 } own ? own : "/usr/bin/osascript";
                var start = new ProcessStartInfo(osascript) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                start.ArgumentList.Add("-e");
                start.ArgumentList.Add(BuildMacNotificationScript("HNMO", body));
                using var process = Process.Start(start);
                process?.BeginOutputReadLine();
                process?.BeginErrorReadLine();
                return;
            }

            var linuxStart = new ProcessStartInfo("notify-send") { UseShellExecute = false };
            linuxStart.ArgumentList.Add("--app-name=HNMO");
            linuxStart.ArgumentList.Add("HNMO");
            linuxStart.ArgumentList.Add(body);
            using var linuxProcess = Process.Start(linuxStart);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // A computer without desktop alerts.
        }
    }

    internal static string EscapeAppleScriptString(string value)
    {
        var sb = new StringBuilder(value.Length + 8);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\r':
                case '\n':
                case '\t':
                    sb.Append(' ');
                    break;
                default:
                    if (ch >= ' ' && ch != '\x7f')
                    {
                        sb.Append(ch);
                    }

                    break;
            }
        }

        return sb.ToString();
    }

    internal static string BuildMacNotificationScript(string title, string text) =>
        $"display notification \"{EscapeAppleScriptString(text)}\" with title \"{EscapeAppleScriptString(title)}\"";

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
        if (OperatingSystem.IsMacOS())
        {
            return ProgramInMacOs(root, folder);
        }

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

    internal static List<int> ParsePsMatchingPids(string psOutput, IReadOnlyList<string> places, int selfPid, StringComparison comparison, out Dictionary<int, string> candidateArgs)
    {
        var matched = new List<int>();
        candidateArgs = [];
        foreach (var rawLine in psOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            var sep = line.IndexOfAny([' ', '\t']);
            if (sep <= 0 || !int.TryParse(line[..sep], out var pid) || pid <= 0 || pid == selfPid)
            {
                continue;
            }

            var args = line[(sep + 1)..].TrimStart();
            if (args.Contains("HNMO.HostWindow", comparison))
            {
                continue;
            }

            if (places.Any(place => ContainsPathPrefix(args, place, comparison)))
            {
                matched.Add(pid);
                continue;
            }

            if (args.Contains("HNMO", comparison) || args.Contains("dotnet", comparison))
            {
                candidateArgs[pid] = args;
            }
        }

        return matched;
    }

    internal static bool ContainsPathPrefix(string args, string place, StringComparison comparison)
    {
        var index = 0;
        while ((index = args.IndexOf(place, index, comparison)) >= 0)
        {
            if (index == 0 || args[index - 1] is ' ' or '\t' or '"' or '\'')
            {
                return true;
            }

            index += place.Length;
        }

        return false;
    }

    internal static List<int> ParseLsofMatchingPids(string lsofOutput, IReadOnlyList<string> places, IReadOnlyDictionary<int, string> candidateArgs, StringComparison comparison)
    {
        var matched = new List<int>();
        var seen = new HashSet<int>();
        var currentPid = 0;
        var currentFd = string.Empty;
        foreach (var rawLine in lsofOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length < 2)
            {
                continue;
            }

            var tag = line[0];
            var value = line[1..];
            if (tag == 'p')
            {
                currentPid = int.TryParse(value, out var pid) ? pid : 0;
                currentFd = string.Empty;
            }
            else if (tag == 'f')
            {
                currentFd = value;
            }
            else if (tag == 'n' && currentPid > 0 && !seen.Contains(currentPid))
            {
                var isTxtMatch = string.Equals(currentFd, "txt", StringComparison.Ordinal)
                    && places.Any(place => value.StartsWith(place, comparison));
                var isDotnetCwdMatch = string.Equals(currentFd, "cwd", StringComparison.Ordinal)
                    && candidateArgs.TryGetValue(currentPid, out var args)
                    && args.Contains("dotnet", comparison)
                    && args.Contains("HNMO.dll", comparison)
                    && places.Any(place => string.Equals(Path.TrimEndingDirectorySeparator(value), Path.TrimEndingDirectorySeparator(place), comparison));
                if (isTxtMatch || isDotnetCwdMatch)
                {
                    seen.Add(currentPid);
                    matched.Add(currentPid);
                }
            }
        }

        return matched;
    }

    internal static List<string> ExpandMacOsPlaces(string root, string folder, StringComparison comparison)
    {
        var places = new List<string>(4);
        void Add(string value)
        {
            if (!places.Any(p => string.Equals(p, value, comparison)))
            {
                places.Add(value);
            }
        }

        var fullPlace = Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), folder) + "/";
        var realPlace = Path.Combine(RealPath(root), folder) + "/";
        Add(realPlace);
        Add(fullPlace);

        // macOS aliases /var, /tmp and /etc under /private; ps often reports the unprefixed path while RealPath resolves /private.
        foreach (var existing in places.ToArray())
        {
            foreach (var prefix in new[] { "/private/var/", "/private/tmp/", "/private/etc/" })
            {
                if (existing.StartsWith(prefix, comparison))
                {
                    Add(existing["/private".Length..]);
                }
            }
        }

        return places;
    }

    private static (int Id, DateTimeOffset Started)? ProgramInMacOs(string root, string folder)
    {
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        var places = ExpandMacOsPlaces(root, folder, comparison);

        // -ww prevents macOS ps from truncating long paths at 80 columns when stdout is redirected.
        var psOutput = RunToolCapture("/bin/ps", ["-axww", "-o", "pid=,args="]);
        if (string.IsNullOrEmpty(psOutput))
        {
            return null;
        }

        var matched = ParsePsMatchingPids(psOutput, places, Environment.ProcessId, comparison, out var candidates);
        if (matched.Count == 0 && candidates.Count > 0)
        {
            var pidList = string.Join(',', candidates.Keys);
            var lsofOutput = RunToolCapture("/usr/sbin/lsof", ["-nP", "-a", "-d", "txt,cwd", "-Fpfn", "-p", pidList]);
            if (!string.IsNullOrEmpty(lsofOutput))
            {
                matched = ParseLsofMatchingPids(lsofOutput, places, candidates, comparison);
            }
        }

        foreach (var id in matched)
        {
            try
            {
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

    internal static string? RunToolCapture(string tool, string[] args, TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeSpan.FromSeconds(3);
        try
        {
            var start = new ProcessStartInfo(tool)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.Environment["LC_ALL"] = "C";
            foreach (var arg in args)
            {
                start.ArgumentList.Add(arg);
            }

            using var process = Process.Start(start);
            if (process is null)
            {
                return null;
            }

            // Start draining both streams before waiting so neither pipe nor a hanging command can bypass the timeout.
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            var exitTask = process.WaitForExitAsync();
            if (!Task.WhenAll(stdoutTask, stderrTask, exitTask).Wait(limit))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                }

                try
                {
                    process.WaitForExit(1000);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                }

                _ = stdoutTask.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                _ = stderrTask.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                _ = exitTask.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                return null;
            }

            return stdoutTask.GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or AggregateException)
        {
            return null;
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
