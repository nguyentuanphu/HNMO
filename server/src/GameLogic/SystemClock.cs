// <copyright file="SystemClock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Default <see cref="IClock"/> backed by the operating system clock.
/// </summary>
public sealed class SystemClock : IClock
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SystemClock"/> class.
    /// </summary>
    /// <param name="timeZone">Optional time zone; defaults to <see cref="TimeZoneInfo.Local"/>.</param>
    public SystemClock(TimeZoneInfo? timeZone = null)
    {
        this.TimeZone = timeZone ?? TimeZoneInfo.Local;
    }

    /// <summary>
    /// Gets the default singleton instance using <see cref="TimeZoneInfo.Local"/>.
    /// </summary>
    public static SystemClock Instance { get; } = new(timeZone: null);

    /// <summary>
    /// Gets a singleton instance pinned to <see cref="TimeZoneInfo.Utc"/>.
    /// </summary>
    public static SystemClock Utc { get; } = new(TimeZoneInfo.Utc);

    /// <inheritdoc />
    public DateTime UtcNow => DateTime.UtcNow;

    /// <inheritdoc />
    public DateTimeOffset UtcNowOffset => DateTimeOffset.UtcNow;

    /// <inheritdoc />
    public TimeZoneInfo TimeZone { get; }

    /// <inheritdoc />
    public DateTime LocalNow => TimeZoneInfo.ConvertTimeFromUtc(this.UtcNow, this.TimeZone);
}
