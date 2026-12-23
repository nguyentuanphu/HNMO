// <copyright file="PeriodicWork.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>Does something again and again, but never twice at the same time.</summary>
/// <param name="clock">The clock.</param>
/// <param name="logger">The log for errors.</param>
/// <param name="interval">Gets the time from one beginning to the next one.</param>
/// <param name="work">The work.</param>
internal sealed class PeriodicWork(IClock clock, ILogger logger, Func<TimeSpan> interval, Func<ValueTask> work)
{
    private CancellationTokenSource? _running;

    /// <summary>Gets the task which ends after <see cref="Stop"/>, when the last work is done.</summary>
    public Task End { get; private set; } = Task.CompletedTask;

    /// <summary>Begins. The first work comes after one interval. Nothing happens if it runs already. Don't call it at the same time as <see cref="Stop"/>.</summary>
    public void Start()
    {
        if (this._running is null)
        {
            this._running = new();
            var (previous, token) = (this.End, this._running.Token);
#pragma warning disable VSTHRD003 // It's the end of an earlier run of the same work, which doesn't need any thread.
            this.End = BackgroundWork.StartAsync(() => this.RunAsync(previous, token));
#pragma warning restore VSTHRD003
        }
    }

    /// <summary>Ends. Work which has begun already isn't interrupted.</summary>
    public void Stop()
    {
        this._running?.Cancel();
        this._running = null;
    }

    private async Task RunAsync(Task previous, CancellationToken cancellationToken)
    {
#pragma warning disable VSTHRD003 // It's the end of an earlier run of the same work, which doesn't need any thread.
        await previous.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        var used = TimeSpan.Zero;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var wait = interval() - used;
                await clock.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var begin = clock.GetTimestamp();
            try
            {
                await work().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "A periodic task of the game failed.");
            }

            used = Stopwatch.GetElapsedTime(begin, clock.GetTimestamp());
        }
    }
}
