// <copyright file="SystemClock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>
/// The clock of the operating system.
/// </summary>
public sealed class SystemClock : IClock
{
    /// <summary>Gets the shared instance.</summary>
    public static SystemClock Instance { get; } = new();

    /// <inheritdoc />
    public DateTime UtcNow => DateTime.UtcNow;

    /// <inheritdoc />
    public long GetTimestamp() => System.Diagnostics.Stopwatch.GetTimestamp();

    /// <inheritdoc />
    public Task Delay(TimeSpan delay, CancellationToken cancellationToken = default) => Task.Delay(delay, cancellationToken);
}
