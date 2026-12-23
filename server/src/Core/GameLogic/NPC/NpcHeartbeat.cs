// <copyright file="NpcHeartbeat.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using System.Diagnostics;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Lets a monster or a trap act again and again. An error is logged and doesn't end it.
/// </summary>
/// <remarks>Unconfirmed: the shortest interval is 100 ms, the longest one a day, and an error costs a second.</remarks>
/// <param name="clock">The clock.</param>
/// <param name="logger">Gets the errors.</param>
/// <param name="act">Acts. It returns the time from its begin to the next call, or <c>null</c> to end it all.</param>
internal sealed class NpcHeartbeat(IClock clock, ILogger logger, Func<ValueTask<TimeSpan?>> act) : IDisposable
{
    // Protects the server from a monster whose configured times are 0 or below, or longer than the clock can wait.
    private static readonly TimeSpan ShortestInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan LongestInterval = TimeSpan.FromDays(1);
    private static readonly TimeSpan IntervalAfterError = TimeSpan.FromSeconds(1);

    private readonly CancellationTokenSource _disposed = new();
    private CancellationTokenSource? _running;

    /// <summary>Begins, and ends what was begun before.</summary>
    /// <param name="first">The time until it acts for the first time.</param>
    public void Start(TimeSpan first)
    {
        var running = CancellationTokenSource.CreateLinkedTokenSource(this._disposed.Token);
        Interlocked.Exchange(ref this._running, running)?.Cancel();
        _ = BackgroundWork.StartAsync(() => this.RunAsync(first, running.Token));
    }

    /// <inheritdoc />
    public void Dispose() => this._disposed.Cancel();

    private static TimeSpan Limit(TimeSpan time)
        => time < ShortestInterval ? ShortestInterval : time > LongestInterval ? LongestInterval : time;

    private async Task RunAsync(TimeSpan first, CancellationToken cancellationToken)
    {
        try
        {
            for (TimeSpan? wait = first; wait is { } time; wait = await this.ActAsync().ConfigureAwait(false))
            {
                await clock.Delay(Limit(time), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // It isn't needed anymore.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "A monster or a trap can't act anymore.");
        }
    }

    private async ValueTask<TimeSpan?> ActAsync()
    {
        var begin = clock.GetTimestamp();
        TimeSpan? interval;
        try
        {
            interval = await act().ConfigureAwait(false) is { } time ? Limit(time) : null;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "A monster or a trap couldn't act.");
            interval = IntervalAfterError;
        }

        return interval - Stopwatch.GetElapsedTime(begin, clock.GetTimestamp());
    }
}
