// <copyright file="DiscordMessageQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Threading;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

/// <summary>Bounded <c>DropOldest</c> notification embed queue with 5s flush on dispose (§4.4, §5.3).</summary>
public sealed class DiscordMessageQueue : IAsyncDisposable
{
    private readonly Channel<DiscordEmbedPayload> _channel;
    private readonly Func<IReadOnlyList<DiscordEmbedPayload>, CancellationToken, Task> _sendBatchAsync;
    private readonly ILogger? _logger;
    private readonly Lock _sync = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private Task? _worker;
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="DiscordMessageQueue"/> class.</summary>
    /// <param name="capacity">Queue capacity (clamped &gt;= 1).</param>
    /// <param name="sendBatchAsync">Batch sender callback.</param>
    /// <param name="logger">Optional logger.</param>
    public DiscordMessageQueue(
        int capacity,
        Func<IReadOnlyList<DiscordEmbedPayload>, CancellationToken, Task> sendBatchAsync,
        ILogger? logger = null)
    {
        this._sendBatchAsync = sendBatchAsync ?? throw new ArgumentNullException(nameof(sendBatchAsync));
        this._logger = logger;
        var bounded = new BoundedChannelOptions(Math.Max(capacity, 1))
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        };
        this._channel = Channel.CreateBounded<DiscordEmbedPayload>(bounded, _ => this._logger?.LogWarning("Discord notification queue overflowed; dropped oldest embed."));
    }

    /// <summary>Enqueues an embed (clamped via <see cref="DiscordEmbedPayload.Limit"/>) and starts the worker lazily.</summary>
    /// <param name="embed">The embed payload.</param>
    /// <returns><c>true</c> if accepted.</returns>
    public bool Enqueue(DiscordEmbedPayload embed)
    {
        ArgumentNullException.ThrowIfNull(embed);
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return false;
        }

        var accepted = this._channel.Writer.TryWrite(embed.Limit());
        if (accepted)
        {
            this.EnsureWorkerStarted();
        }

        return accepted;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._channel.Writer.TryComplete();
        var worker = Volatile.Read(ref this._worker);
        if (worker is not null)
        {
            try
            {
                await worker.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                await this._disposeCts.CancelAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        this._disposeCts.Dispose();
    }

    private void EnsureWorkerStarted()
    {
        if (Volatile.Read(ref this._worker) is not null)
        {
            return;
        }

        lock (this._sync)
        {
            this._worker ??= Task.Run(() => this.ProcessAsync(this._disposeCts.Token));
        }
    }

    private async Task ProcessAsync(CancellationToken cancellationToken)
    {
        var reader = this._channel.Reader;
        var batch = new List<DiscordEmbedPayload>(DiscordEmbedPayload.MaxEmbedsPerMessage);
        DiscordEmbedPayload? pending = null;

        while (pending is not null || await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            batch.Clear();
            var totalLen = 0;

            if (pending is not null)
            {
                batch.Add(pending);
                totalLen += pending.TextLength;
                pending = null;
            }

            while (batch.Count < DiscordEmbedPayload.MaxEmbedsPerMessage && reader.TryRead(out var next))
            {
                if (batch.Count > 0 && totalLen + next.TextLength > DiscordEmbedPayload.MaxTotalTextLength)
                {
                    pending = next;
                    break;
                }

                batch.Add(next);
                totalLen += next.TextLength;
            }

            if (batch.Count > 0)
            {
                await this._sendBatchAsync(batch.ToArray(), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
