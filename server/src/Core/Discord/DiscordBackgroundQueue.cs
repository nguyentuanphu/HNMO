// <copyright file="DiscordBackgroundQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Threading;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

/// <summary>Bounded capacity-100 background work queue for DMs and scheduled events (§4.4, <c>OQ-8</c>).</summary>
public sealed class DiscordBackgroundQueue : IAsyncDisposable
{
    /// <summary>Hardcoded capacity (§4.4).</summary>
    public const int Capacity = 100;

    private readonly Channel<Func<CancellationToken, Task>> _channel = Channel.CreateBounded<Func<CancellationToken, Task>>(new BoundedChannelOptions(Capacity)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
    });

    private readonly ILogger? _logger;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Task _worker;
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="DiscordBackgroundQueue"/> class.</summary>
    /// <param name="logger">Optional logger.</param>
    public DiscordBackgroundQueue(ILogger? logger = null)
    {
        this._logger = logger;
        this._worker = Task.Run(() => this.ProcessAsync(this._disposeCts.Token));
    }

    /// <summary>Non-blocking enqueue; rejects and logs warning when full or disposed (§4.4).</summary>
    /// <param name="workItem">The background work item.</param>
    /// <returns><c>true</c> if accepted.</returns>
    public bool TryEnqueue(Func<CancellationToken, Task> workItem)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return false;
        }

        if (this._channel.Writer.TryWrite(workItem))
        {
            return true;
        }

        this._logger?.LogWarning("Discord background queue is full or stopped; rejected work item.");
        return false;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._channel.Writer.TryComplete();
        await this._disposeCts.CancelAsync().ConfigureAwait(false);
        try
        {
            await this._worker.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
        }

        this._disposeCts.Dispose();
    }

    private async Task ProcessAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var item in this._channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await item(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    this._logger?.LogWarning(ex, "Discord background task failed.");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
