// <copyright file="GameClock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>
/// Ambient clock seam backed by <see cref="AsyncLocal{T}"/> so parallel tests can override time
/// without leaking global mutable state across execution flows.
/// Defaults to <see cref="SystemClock.Instance"/> with zero production behavior change.
/// </summary>
public static class GameClock
{
    private static readonly AsyncLocal<IClock?> AmbientClock = new();

    /// <summary>
    /// Gets the active <see cref="IClock"/> for the current asynchronous execution flow.
    /// </summary>
    public static IClock Current => AmbientClock.Value ?? SystemClock.Instance;

    /// <summary>
    /// Gets the current UTC date and time from <see cref="Current"/>.
    /// </summary>
    public static DateTime UtcNow => Current.UtcNow;

    /// <summary>
    /// Gets the current UTC timestamp as a <see cref="DateTimeOffset"/> from <see cref="Current"/>.
    /// </summary>
    public static DateTimeOffset UtcNowOffset => Current.UtcNowOffset;

    /// <summary>
    /// Gets the active time zone from <see cref="Current"/>.
    /// </summary>
    public static TimeZoneInfo TimeZone => Current.TimeZone;

    /// <summary>
    /// Gets the current local wall-clock date and time from <see cref="Current"/>.
    /// </summary>
    public static DateTime LocalNow => Current.LocalNow;

    /// <summary>
    /// Temporarily replaces <see cref="Current"/> for the current asynchronous execution flow
    /// until the returned scope is disposed.
    /// </summary>
    /// <param name="clock">The clock to activate.</param>
    /// <returns>An <see cref="IDisposable"/> that restores the previous clock when disposed.</returns>
    public static IDisposable UseScope(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var previous = AmbientClock.Value;
        AmbientClock.Value = clock;
        return new ScopeGuard(previous);
    }

    private sealed class ScopeGuard(IClock? previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) == 0)
            {
                AmbientClock.Value = previous;
            }
        }
    }
}
