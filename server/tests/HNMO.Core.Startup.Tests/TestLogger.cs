// <copyright file="TestLogger.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using Microsoft.Extensions.Logging;

/// <summary>A log which keeps the errors and warnings.</summary>
/// <typeparam name="T">Who logs.</typeparam>
internal sealed class TestLogger<T> : ILogger<T>
{
    /// <summary>Gets the errors.</summary>
    public List<string> Errors { get; } = [];

    /// <summary>Gets the warnings.</summary>
    public List<string> Warnings { get; } = [];

    /// <inheritdoc />
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc />
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel == LogLevel.Error)
        {
            this.Errors.Add(formatter(state, exception));
        }
        else if (logLevel == LogLevel.Warning)
        {
            this.Warnings.Add(formatter(state, exception));
        }
    }
}
