// <copyright file="Debouncer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.Threading;

/// <summary>Debounces async callbacks by cancelling prior pending invocations.</summary>
public sealed class Debouncer : IDisposable
{
    private CancellationTokenSource? _cts;

    /// <summary>Cancels any pending invocation and runs <paramref name="action"/> after <paramref name="delayMs"/>.</summary>
    /// <param name="delayMs">Delay in milliseconds.</param>
    /// <param name="action">The callback to execute if not cancelled.</param>
    /// <returns>The task.</returns>
    public async Task DebounceAsync(int delayMs, Func<CancellationToken, Task> action)
    {
        this.CancelPending();
        var cts = new CancellationTokenSource();
        this._cts = cts;

        try
        {
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, cts.Token).ConfigureAwait(false);
            }

            if (!cts.IsCancellationRequested)
            {
                await action(cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer call or disposed.
        }
    }

    /// <inheritdoc />
    public void Dispose() => this.CancelPending();

    private void CancelPending()
    {
        var previous = Interlocked.Exchange(ref this._cts, null);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }
    }
}
