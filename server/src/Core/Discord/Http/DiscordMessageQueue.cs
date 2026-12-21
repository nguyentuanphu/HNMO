// <copyright file="DiscordMessageQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Threading;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

/// <summary>
/// Bounded drop-oldest embed queue that batches up to 10 embeds or 6000 combined UTF-16 characters per send.
/// </summary>
public sealed class DiscordMessageQueue : IAsyncDisposable
{
    /// <summary>Grace period given to flush pending notification embeds during shutdown.</summary>
    public static readonly TimeSpan ShutdownFlushTimeout = TimeSpan.FromSeconds(5);

    private readonly Channel<DiscordEmbed> _channel;
    private readonly Func<IReadOnlyList<DiscordEmbed>, CancellationToken, ValueTask> _sendBatchAsync;
    private readonly ILogger? _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _startLock = new();
    private Task? _workerTask;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordMessageQueue"/> class.
    /// </summary>
    /// <param name="capacity">Queue capacity (clamped to at least 1).</param>
    /// <param name="sendBatchAsync">Batch delivery delegate.</param>
    /// <param name="logger">Optional logger.</param>
    public DiscordMessageQueue(
        int capacity,
        Func<IReadOnlyList<DiscordEmbed>, CancellationToken, ValueTask> sendBatchAsync,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sendBatchAsync);
        this._sendBatchAsync = sendBatchAsync;
        this._logger = logger;

        var boundedOptions = new BoundedChannelOptions(Math.Max(capacity, 1))
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        };

        this._channel = Channel.CreateBounded<DiscordEmbed>(boundedOptions, itemDropped: this.OnItemDropped);
    }

    /// <summary>
    /// Enqueues a bounded copy of <paramref name="embed"/> and starts the worker lazily if needed.
    /// </summary>
    /// <param name="embed">The embed to enqueue.</param>
    /// <returns><see langword="true"/> if accepted; <see langword="false"/> if disposed.</returns>
    public bool Enqueue(DiscordEmbed embed)
    {
        lock (this._startLock)
        {
            if (this._disposed)
            {
                return false;
            }

            this._workerTask ??= Task.Run(() => this.RunLoopAsync(this._cts.Token), CancellationToken.None);
            return this._channel.Writer.TryWrite(embed.Limit());
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Task? worker;
        lock (this._startLock)
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            this._channel.Writer.TryComplete();
            worker = this._workerTask;
        }

        if (worker is not null)
        {
            try
            {
                await worker.WaitAsync(ShutdownFlushTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                await this._cts.CancelAsync().ConfigureAwait(false);
                try
                {
                    await worker.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected on timeout cancel.
                }
            }
            catch (OperationCanceledException)
            {
                // Expected.
            }
        }

        this._cts.Dispose();
    }

    private void OnItemDropped(DiscordEmbed dropped)
    {
        this._logger?.LogWarning("Discord message queue overflow; dropped oldest embed '{Title}'.", dropped.Title);
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        DiscordEmbed? pending = null;
        var reader = this._channel.Reader;

        while (true)
        {
            try
            {
                if (pending is null && !await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    break;
                }

                var batch = new List<DiscordEmbed>(DiscordEmbed.MaxEmbedsPerMessage);
                var totalLength = 0;

                if (pending is not null)
                {
                    batch.Add(pending);
                    totalLength = pending.TextLength;
                    pending = null;
                }

                while (batch.Count < DiscordEmbed.MaxEmbedsPerMessage && reader.TryRead(out var next))
                {
                    if (batch.Count > 0 && totalLength + next.TextLength > DiscordEmbed.MaxTotalTextLength)
                    {
                        pending = next;
                        break;
                    }

                    batch.Add(next);
                    totalLength += next.TextLength;
                }

                if (batch.Count > 0)
                {
                    await this._sendBatchAsync(batch, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                this._logger?.LogError("Discord message queue batch send failed: {Message}", DiscordSecretRedactor.Redact(ex));
            }
        }
    }
}
