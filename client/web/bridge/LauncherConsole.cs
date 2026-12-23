// What the launcher says in its console window. While the progress bar is on (an interactive console), the launcher's
// information lines go to the log file only and its warnings and errors are written around the bar, so the bar stays
// one clean line; when the output is redirected every line is written plainly, as before.

// Interactive: this provider also takes over every other category's console lines (the default console logger is off), so
// nothing is written into the middle of the bar.
internal sealed class LauncherConsoleLoggerProvider(Func<LaunchProgressReporter?> reporter, bool interactive, TextWriter output) : ILoggerProvider
{
    /// <summary>The event id of the bar's own lines: they reach the log file but are not written to the console twice.</summary>
    public static readonly EventId ProgressEvent = new(4001, "Progress");

    private readonly object _gate = new();

    public ILogger CreateLogger(string categoryName) => new ConsoleLogger(this, categoryName);

    public void Dispose()
    {
    }

    private void Write(LogLevel level, string text)
    {
        lock (this._gate)
        {
            if (interactive && reporter() is { } bar)
            {
                bar.Note(text);
            }
            else
            {
                output.WriteLine(text);
                output.Flush();
            }
        }
    }

    private sealed class ConsoleLogger(LauncherConsoleLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && (provider.Interactive || category == "GameLauncher");

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!this.IsEnabled(logLevel) || (eventId.Id == ProgressEvent.Id && category == "GameLauncher"))
            {
                return;
            }

            // While the bar is drawn on a console, only what needs the owner's eye is written around it.
            if (provider.BarActive && logLevel < LogLevel.Warning)
            {
                return;
            }

            var prefix = logLevel >= LogLevel.Warning ? $"[{logLevel}] " : string.Empty;
            var origin = category == "GameLauncher" ? string.Empty : $"{category}: ";
            var text = LauncherFileLoggerProvider.StripHostToken($"{prefix}{origin}{formatter(state, exception)}");
            provider.Write(logLevel, exception is null ? text : $"{text}{Environment.NewLine}{LauncherFileLoggerProvider.StripHostToken(exception.Message)}");
        }
    }

    private bool Interactive => interactive;

    private bool BarActive => interactive && reporter() is not null;
}
