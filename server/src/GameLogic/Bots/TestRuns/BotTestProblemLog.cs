// <copyright file="BotTestProblemLog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Collects what went wrong in the world of a test run: every warning and every error the server would write to its log.
/// </summary>
/// <remarks>
/// The same problem is kept once, with how often and when it came. Nothing of it goes to the server's own log: a fault of a
/// fast run could come a hundred times a second.
/// </remarks>
public sealed class BotTestProblemLog : ILoggerFactory
{
    /// <summary>How many different problems are kept.</summary>
    public const int MaximumProblems = 200;

    private const int MaximumTextLength = 1000;

    private readonly ConcurrentDictionary<string, BotTestProblem> _problems = new(StringComparer.Ordinal);
    private readonly long _start = Stopwatch.GetTimestamp();
    private int _dropped;

    /// <summary>Gets the problems so far, errors first, then by the time they first came.</summary>
    public IReadOnlyList<BotTestProblem> Problems
        => [.. this._problems.Values.OrderByDescending(problem => problem.IsError).ThenBy(problem => problem.FirstAfter)];

    /// <summary>Gets how many further problems didn't fit into the list.</summary>
    public int Dropped => Volatile.Read(ref this._dropped);

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new ProblemLogger(this, categoryName);

    /// <inheritdoc />
    public void AddProvider(ILoggerProvider provider)
    {
        // This log only feeds the report of the run.
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Nothing to give back.
    }

    /// <summary>
    /// Adds a problem.
    /// </summary>
    /// <param name="isError">Whether it is an error, not a warning.</param>
    /// <param name="source">Where it came from.</param>
    /// <param name="template">The text without its values, by which the same problem is recognized.</param>
    /// <param name="text">The text.</param>
    /// <param name="exception">The exception.</param>
    internal void Add(bool isError, string source, string template, string text, Exception? exception)
    {
        var place = exception?.StackTrace?.Split('\n', 2)[0].Trim();
        var key = $"{isError}|{source}|{template}|{exception?.GetType().Name}|{place}";
        var after = Stopwatch.GetElapsedTime(this._start);
        if (this._problems.TryGetValue(key, out var known))
        {
            known.CountAgain(after);
            return;
        }

        if (this._problems.Count >= MaximumProblems)
        {
            Interlocked.Increment(ref this._dropped);
            return;
        }

        var details = exception is null ? text : $"{text} | {exception.GetType().Name}: {exception.Message} {place}";
        var problem = new BotTestProblem(isError, source, details.Length > MaximumTextLength ? details[..MaximumTextLength] : details, after);
        var kept = this._problems.GetOrAdd(key, problem);
        if (!ReferenceEquals(kept, problem))
        {
            kept.CountAgain(after);
        }
    }

    private sealed class ProblemLogger(BotTestProblemLog owner, string category) : ILogger
    {
        private readonly string _source = category[(category.LastIndexOf('.') + 1)..];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Warning and < LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!this.IsEnabled(logLevel))
            {
                return;
            }

            var text = formatter(state, exception);
            var template = (state as IReadOnlyList<KeyValuePair<string, object?>>)?.LastOrDefault(pair => pair.Key == "{OriginalFormat}").Value as string;
            owner.Add(logLevel >= LogLevel.Error, this._source, template ?? text, text, exception);
        }
    }
}
