// <copyright file="LauncherFileLogger.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Text.RegularExpressions;
using HNMO.Interfaces;

/// <summary>
/// Writes what the launcher says (what the console window used to show) to <c>save/logs/launcher.log</c>, so it can be
/// read in the admin panel's "Server log" page and in the control page once there is no console window (owner's
/// choice, 2026-11-21).
/// </summary>
internal sealed class LauncherFileLoggerProvider : ILoggerProvider
{
    private static readonly Regex HostFragmentRegex = new(@"#host=[^\s""'<>]*", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    /// <summary>The times are Sydney's, as every HNMO log.</summary>
    private static readonly (TimeZoneInfo Zone, bool UsedFallback) DefaultSydney = ResolveWithStatus(null);
    private static int _loggedFallbackNotice;

    private readonly RollingLogWriter _writer;
    private readonly TimeZoneInfo _zone;
    private readonly object _gate = new();

    /// <summary>Initializes a new instance of the <see cref="LauncherFileLoggerProvider"/> class.</summary>
    /// <param name="logDirectory">The logs folder (<c>save/logs</c>).</param>
    public LauncherFileLoggerProvider(string logDirectory)
        : this(logDirectory, DefaultSydney.Zone, DefaultSydney.UsedFallback && Interlocked.CompareExchange(ref _loggedFallbackNotice, 1, 0) == 0)
    {
    }

    internal LauncherFileLoggerProvider(string logDirectory, Func<string, TimeZoneInfo>? findZone)
    {
        var resolved = ResolveWithStatus(findZone);
        this._zone = resolved.Zone;
        this._writer = new RollingLogWriter(logDirectory, "launcher.log");
        if (resolved.UsedFallback)
        {
            this.Write(FormatLine(this._zone, LogLevel.Warning, nameof(LauncherFileLoggerProvider), HnmoTime.MissingTzdataWarning, null));
        }
    }

    private LauncherFileLoggerProvider(string logDirectory, TimeZoneInfo zone, bool emitFallbackNotice)
    {
        this._zone = zone;
        this._writer = new RollingLogWriter(logDirectory, "launcher.log");
        if (emitFallbackNotice)
        {
            this.Write(FormatLine(this._zone, LogLevel.Warning, nameof(LauncherFileLoggerProvider), HnmoTime.MissingTzdataWarning, null));
        }
    }

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    /// <inheritdoc />
    public void Dispose() => this._writer.Dispose();

    private static (TimeZoneInfo Zone, bool UsedFallback) ResolveWithStatus(Func<string, TimeZoneInfo>? findZone)
    {
        var zone = HnmoTime.ResolveZoneCore(null, findZone, out var usedFallback);
        return (zone, usedFallback);
    }

    internal static string StripHostToken(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : HostFragmentRegex.Replace(text, string.Empty);

    private static string FormatLine(TimeZoneInfo zone, LogLevel logLevel, string category, string message, Exception? exception)
    {
        var cleanMessage = StripHostToken(message);
        var line = $"{TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone):yyyy-MM-dd HH:mm:ss} [{logLevel}] {category}: {cleanMessage}";
        return exception is null ? line : $"{line}{Environment.NewLine}{StripHostToken(exception.ToString())}";
    }

    private void Write(string line)
    {
        lock (this._gate)
        {
            this._writer.WriteLine(line);
        }
    }

    private sealed class FileLogger(LauncherFileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information
            || (logLevel >= LogLevel.Warning && category.StartsWith("Microsoft", StringComparison.Ordinal));

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!this.IsEnabled(logLevel) || (category.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) && logLevel < LogLevel.Warning)
                || (category.StartsWith("System.Net.Http", StringComparison.Ordinal) && logLevel < LogLevel.Warning))
            {
                return;
            }

            provider.Write(FormatLine(provider._zone, logLevel, category, formatter(state, exception), exception));
        }
    }
}
