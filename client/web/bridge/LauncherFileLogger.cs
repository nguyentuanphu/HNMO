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
    /// <summary>Default window for throttling repeated identical exceptions.</summary>
    internal static readonly TimeSpan DefaultExceptionThrottleWindow = TimeSpan.FromSeconds(60);
    private const int MaxTrackedExceptionKeys = 128;
    private static readonly Regex HostFragmentRegex = new(@"#host=[^\s""'<>]*", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    /// <summary>The times are Sydney's, as every HNMO log.</summary>
    private static readonly (TimeZoneInfo Zone, bool UsedFallback) DefaultSydney = ResolveWithStatus(null);
    private static int _loggedFallbackNotice;

    private readonly RollingLogWriter _writer;
    private readonly TimeZoneInfo _zone;
    private readonly TimeSpan _exceptionThrottleWindow;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Dictionary<string, ExceptionThrottleState> _exceptionThrottle = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <summary>Initializes a new instance of the <see cref="LauncherFileLoggerProvider"/> class.</summary>
    /// <param name="logDirectory">The logs folder (<c>save/logs</c>).</param>
    public LauncherFileLoggerProvider(string logDirectory)
        : this(logDirectory, DefaultSydney.Zone, DefaultSydney.UsedFallback && Interlocked.CompareExchange(ref _loggedFallbackNotice, 1, 0) == 0)
    {
    }

    internal LauncherFileLoggerProvider(
        string logDirectory,
        Func<string, TimeZoneInfo>? findZone,
        TimeSpan? exceptionThrottleWindow = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        var resolved = ResolveWithStatus(findZone);
        this._zone = resolved.Zone;
        this._exceptionThrottleWindow = exceptionThrottleWindow ?? DefaultExceptionThrottleWindow;
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        this._writer = new RollingLogWriter(logDirectory, "launcher.log");
        if (resolved.UsedFallback)
        {
            this.Write(FormatLine(this._zone, LogLevel.Warning, nameof(LauncherFileLoggerProvider), HnmoTime.MissingTzdataWarning, null));
        }
    }

    private LauncherFileLoggerProvider(string logDirectory, TimeZoneInfo zone, bool emitFallbackNotice)
    {
        this._zone = zone;
        this._exceptionThrottleWindow = DefaultExceptionThrottleWindow;
        this._utcNow = () => DateTimeOffset.UtcNow;
        this._writer = new RollingLogWriter(logDirectory, "launcher.log");
        if (emitFallbackNotice)
        {
            this.Write(FormatLine(this._zone, LogLevel.Warning, nameof(LauncherFileLoggerProvider), HnmoTime.MissingTzdataWarning, null));
        }
    }

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    /// <inheritdoc />
    public void Dispose()
    {
        lock (this._gate)
        {
            foreach (var entry in this._exceptionThrottle.Values)
            {
                if (entry.SuppressedCount > 0)
                {
                    this._writer.WriteLine(FormatLine(
                        this._zone,
                        entry.Level,
                        entry.Category,
                        $"Suppressed {entry.SuppressedCount} identical exception(s) in the last {(int)Math.Max(1, this._exceptionThrottleWindow.TotalSeconds)}s.",
                        null));
                }
            }

            this._exceptionThrottle.Clear();
        }

        this._writer.Dispose();
    }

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

    private void WriteLog(LogLevel logLevel, string category, string message, Exception? exception)
    {
        if (exception is null || this._exceptionThrottleWindow <= TimeSpan.Zero)
        {
            this.Write(FormatLine(this._zone, logLevel, category, message, exception));
            return;
        }

        var key = $"{(int)logLevel}|{category}|{message}|{exception}";
        var now = this._utcNow();
        lock (this._gate)
        {
            if (this._exceptionThrottle.TryGetValue(key, out var state))
            {
                if (now - state.WindowStart < this._exceptionThrottleWindow)
                {
                    state.SuppressedCount++;
                    return;
                }

                if (state.SuppressedCount > 0)
                {
                    this._writer.WriteLine(FormatLine(
                        this._zone,
                        logLevel,
                        category,
                        $"Suppressed {state.SuppressedCount} identical exception(s) in the last {(int)Math.Max(1, this._exceptionThrottleWindow.TotalSeconds)}s.",
                        null));
                }

                state.WindowStart = now;
                state.SuppressedCount = 0;
            }
            else
            {
                if (this._exceptionThrottle.Count >= MaxTrackedExceptionKeys)
                {
                    var oldestKey = this._exceptionThrottle.OrderBy(kv => kv.Value.WindowStart).First().Key;
                    this._exceptionThrottle.Remove(oldestKey);
                }

                this._exceptionThrottle[key] = new ExceptionThrottleState(now, logLevel, category);
            }

            this._writer.WriteLine(FormatLine(this._zone, logLevel, category, message, exception));
        }
    }

    private sealed class ExceptionThrottleState(DateTimeOffset windowStart, LogLevel level, string category)
    {
        public DateTimeOffset WindowStart { get; set; } = windowStart;
        public LogLevel Level { get; } = level;
        public string Category { get; } = category;
        public int SuppressedCount { get; set; }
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

            provider.WriteLog(logLevel, category, formatter(state, exception), exception);
        }
    }
}
