// <copyright file="FixedClock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>
/// Thread-safe deterministic <see cref="IClock"/> pinned to an explicit UTC instant and <see cref="TimeZoneInfo"/>.
/// </summary>
public sealed class FixedClock : IClock
{
    private readonly object _sync = new();
    private long _utcTicks;

    /// <summary>
    /// Initializes a new instance of the <see cref="FixedClock"/> class.
    /// </summary>
    /// <param name="utcNow">The initial instant (<see cref="DateTimeKind.Utc"/> or <see cref="DateTimeKind.Local"/>).</param>
    /// <param name="timeZone">Optional time zone; defaults to <see cref="TimeZoneInfo.Utc"/> for deterministic behavior.</param>
    public FixedClock(DateTime utcNow, TimeZoneInfo? timeZone = null)
    {
        this._utcTicks = NormalizeUtc(utcNow).Ticks;
        this.TimeZone = timeZone ?? TimeZoneInfo.Utc;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="FixedClock"/> class.
    /// </summary>
    /// <param name="now">The initial instant with explicit offset.</param>
    /// <param name="timeZone">Optional time zone; defaults to <see cref="TimeZoneInfo.Utc"/> for deterministic behavior.</param>
    public FixedClock(DateTimeOffset now, TimeZoneInfo? timeZone = null)
    {
        this._utcTicks = now.UtcDateTime.Ticks;
        this.TimeZone = timeZone ?? TimeZoneInfo.Utc;
    }

    /// <inheritdoc />
    public DateTime UtcNow => new(Interlocked.Read(ref this._utcTicks), DateTimeKind.Utc);

    /// <inheritdoc />
    public DateTimeOffset UtcNowOffset => new(this.UtcNow, TimeSpan.Zero);

    /// <inheritdoc />
    public TimeZoneInfo TimeZone { get; }

    /// <inheritdoc />
    public DateTime LocalNow => TimeZoneInfo.ConvertTimeFromUtc(this.UtcNow, this.TimeZone);

    /// <summary>
    /// Advances the clock by <paramref name="delta"/>.
    /// </summary>
    /// <param name="delta">The elapsed duration (positive or negative).</param>
    public void Advance(TimeSpan delta)
    {
        lock (this._sync)
        {
            var current = new DateTime(this._utcTicks, DateTimeKind.Utc);
            var next = current + delta;
            this._utcTicks = next.Ticks;
        }
    }

    /// <summary>
    /// Sets the clock to an explicit instant.
    /// </summary>
    /// <param name="utcNow">The new instant (<see cref="DateTimeKind.Utc"/> or <see cref="DateTimeKind.Local"/>).</param>
    public void Set(DateTime utcNow)
    {
        var normalized = NormalizeUtc(utcNow);
        lock (this._sync)
        {
            this._utcTicks = normalized.Ticks;
        }
    }

    private static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => throw new ArgumentException("FixedClock requires DateTimeKind.Utc or DateTimeKind.Local.", nameof(value)),
    };
}
