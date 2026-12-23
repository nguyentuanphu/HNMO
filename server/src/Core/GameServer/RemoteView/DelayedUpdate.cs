// <copyright file="DelayedUpdate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.Threading;
using HNMO.GameLogic;
using Microsoft.Extensions.Logging;

/// <summary>Does something soon after it's asked for. Whoever asks meanwhile gets the same update.</summary>
/// <param name="clock">The clock.</param>
/// <param name="delay">How long it waits.</param>
/// <param name="action">What it does.</param>
/// <param name="logger">The logger.</param>
internal sealed class DelayedUpdate(IClock clock, TimeSpan delay, Func<ValueTask> action, ILogger logger) : IDisposable
{
    private readonly CancellationTokenSource _end = new();
    private int _isWaiting;

    /// <summary>Asks for an update.</summary>
    public void Request()
    {
        if (Interlocked.Exchange(ref this._isWaiting, 1) == 0)
        {
            _ = this.UpdateAsync();
        }
    }

    /// <inheritdoc />
    public void Dispose() => this._end.Cancel();

    private async Task UpdateAsync()
    {
        try
        {
            await clock.Delay(delay, this._end.Token).ConfigureAwait(false);
            Volatile.Write(ref this._isWaiting, 0);
            await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (this._end.IsCancellationRequested)
        {
            // Nobody sees it any more.
        }
#pragma warning disable CA1031 // The next update must not suffer from it.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger.LogError(exception, "An update of the client failed.");
        }
    }
}
