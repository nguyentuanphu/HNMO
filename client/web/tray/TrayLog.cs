// <copyright file="TrayLog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tray;

using System.IO;
using System.Text.RegularExpressions;

/// <summary>
/// The host window's own log (<c>save/logs/tray.log</c>): every action the host takes in the window, its result, and why
/// the status could not be read. Kept small (one 1 MB file plus one older copy). Never holds the host key.
/// </summary>
internal static class TrayLog
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly TimeSpan RepeatThrottleWindow = TimeSpan.FromSeconds(60);
    private static readonly object Gate = new();
    private static string? _lastPath;
    private static string? _lastLine;
    private static DateTimeOffset _lastWindowStart;
    private static int _suppressedCount;
    private static readonly Regex HostFragmentRegex = new(@"#host=[^\s""'<>]*", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    internal static string StripHostToken(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : HostFragmentRegex.Replace(text, string.Empty);

    /// <summary>Gets the log file path for an HNMO folder.</summary>
    /// <param name="rootDir">The HNMO folder.</param>
    /// <returns>The log path.</returns>
    public static string PathFor(string rootDir) => Path.Combine(rootDir, "save", "logs", "tray.log");

    /// <summary>Appends one line; never throws.</summary>
    /// <param name="rootDir">The HNMO folder.</param>
    /// <param name="message">The line.</param>
    public static void Write(string? rootDir, string message)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        try
        {
            var path = PathFor(rootDir);
            var now = DateTimeOffset.Now;
            var line = StripHostToken(message).Replace('\r', ' ').Replace('\n', ' ');
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    File.Move(path, path + ".1", overwrite: true);
                }

                if (string.Equals(_lastPath, path, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(_lastLine, line, StringComparison.Ordinal)
                    && now - _lastWindowStart < RepeatThrottleWindow)
                {
                    _suppressedCount++;
                    return;
                }

                if (_suppressedCount > 0 && _lastPath is not null)
                {
                    try
                    {
                        if (File.Exists(_lastPath))
                        {
                            File.AppendAllText(_lastPath, $"{now:yyyy-MM-dd HH:mm:ss zzz} (suppressed {_suppressedCount} repeated message(s)){Environment.NewLine}");
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Best effort flushing prior log path; still write the new message below.
                    }

                    _suppressedCount = 0;
                }

                _lastPath = path;
                _lastLine = line;
                _lastWindowStart = now;
                File.AppendAllText(path, $"{now:yyyy-MM-dd HH:mm:ss zzz} {line}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never break the window.
        }
    }
}
