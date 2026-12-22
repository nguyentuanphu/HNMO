// <copyright file="IClock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>
/// The injectable clock of the game rules.
/// </summary>
public interface IClock
{
    /// <summary>Gets the current time in UTC.</summary>
    DateTime UtcNow { get; }

    /// <summary>Gets a monotonic timestamp in units of <see cref="System.Diagnostics.Stopwatch.Frequency"/>.</summary>
    /// <returns>The timestamp.</returns>
    long GetTimestamp();

    /// <summary>Waits.</summary>
    /// <param name="delay">The time to wait.</param>
    /// <param name="cancellationToken">Ends the wait early.</param>
    /// <returns>A task which completes after the delay.</returns>
#pragma warning disable VSTHRD200 // The name is part of the contract.
    Task Delay(TimeSpan delay, CancellationToken cancellationToken = default);
#pragma warning restore VSTHRD200
}
