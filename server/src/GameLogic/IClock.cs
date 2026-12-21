// <copyright file="IClock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// HNMO-owned clock abstraction for deterministic time control in tests and replay harnesses.
/// </summary>
public interface IClock
{
    /// <summary>
    /// Gets the current UTC date and time (<see cref="DateTimeKind.Utc"/>).
    /// </summary>
    DateTime UtcNow { get; }

    /// <summary>
    /// Gets the current UTC timestamp as a <see cref="DateTimeOffset"/> with zero offset.
    /// </summary>
    DateTimeOffset UtcNowOffset { get; }

    /// <summary>
    /// Gets the time zone associated with this clock.
    /// </summary>
    TimeZoneInfo TimeZone { get; }

    /// <summary>
    /// Gets the current wall-clock date and time converted to <see cref="TimeZone"/>.
    /// </summary>
    DateTime LocalNow { get; }
}
