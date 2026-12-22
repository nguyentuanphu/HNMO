// <copyright file="ThreadSafeClock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;

/// <summary>
/// A clock which only moves when a test tells it to. Several threads may read it while one of them moves it.
/// </summary>
internal sealed class ThreadSafeClock : IClock
{
    private static readonly DateTime Beginning = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private long _ticks;

    public DateTime UtcNow => Beginning.AddTicks(Interlocked.Read(ref this._ticks));

    public long GetTimestamp() => Interlocked.Read(ref this._ticks) * (System.Diagnostics.Stopwatch.Frequency / TimeSpan.TicksPerSecond);

    public Task Delay(TimeSpan delay, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public void Advance(TimeSpan time) => Interlocked.Add(ref this._ticks, time.Ticks);

    public void Advance(double seconds) => this.Advance(TimeSpan.FromSeconds(seconds));
}
