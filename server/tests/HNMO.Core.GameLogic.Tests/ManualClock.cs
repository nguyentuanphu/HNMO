// <copyright file="ManualClock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;

/// <summary>
/// A clock which only moves when a test says so.
/// </summary>
internal sealed class ManualClock : IClock
{
    public DateTime UtcNow { get; private set; } = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public void Advance(double milliseconds) => this.UtcNow = this.UtcNow.AddMilliseconds(milliseconds);

    public long GetTimestamp() => throw new NotSupportedException();

    public Task Delay(TimeSpan delay, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
