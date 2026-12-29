// <copyright file="TestLogger.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Map;

using Microsoft.Extensions.Logging;

/// <summary>A log which keeps the errors.</summary>
internal sealed class TestLogger : ILogger
{
    /// <summary>Gets the errors.</summary>
    public List<Exception?> Errors { get; } = [];

    /// <summary>Gets the texts of the errors.</summary>
    public List<string> Messages { get; } = [];

    /// <summary>Gets the levels of the texts.</summary>
    public List<LogLevel> Levels { get; } = [];

    /// <inheritdoc />
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc />
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel >= LogLevel.Warning || exception is not null)
        {
            this.Errors.Add(exception);
        }

        this.Messages.Add(formatter(state, exception));
        this.Levels.Add(logLevel);
    }
}
