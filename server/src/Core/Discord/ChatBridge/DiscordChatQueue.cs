// <copyright file="DiscordChatQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Threading;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

/// <summary>
/// Outbound per-channel chat bridge queue (hardcoded capacity 100 per OQ-8, 2000-char line batching, immediate cancel on dispose).
/// </summary>
public sealed class DiscordChatQueue : IAsyncDisposable
{
    /// <summary>Hardcoded queue capacity per spec OQ-8.</summary>
    public const int Capacity = 100;

    /// <summary>Maximum plain-text Discord message length.</summary>
    public const int MaxMessageLength = 2000;

    private readonly Channel<string> _channel;
    private readonly Func<string, CancellationToken, ValueTask> _sendAsync;
    private readonly ILogger? _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _startLock = new();
    private Task? _workerTask;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordChatQueue"/> class.
    /// </summary>
    /// <param name="sendAsync">Channel plain-text send delegate.</param>
    /// <param name="logger">Optional logger.</param>
    public DiscordChatQueue(Func<string, CancellationToken, ValueTask> sendAsync, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sendAsync);
        this._sendAsync = sendAsync;
        this._logger = logger;
        this._channel = Channel.CreateBounded<string>(new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
    }

    /// <summary>
    /// Enqueues a single formatted chat line (truncated to 2000 chars with no ellipsis).
    /// Silently ignores calls after disposal.
    /// </summary>
    /// <param name="line">Formatted chat line.</param>
    public void Enqueue(string line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return;
        }

        var bounded = line.Length <= MaxMessageLength ? line : line[..MaxMessageLength];
        lock (this._startLock)
        {
            if (this._disposed)
            {
                return;
            }

            this._workerTask ??= Task.Run(() => this.RunLoopAsync(this._cts.Token), CancellationToken.None);
            this._channel.Writer.TryWrite(bounded);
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

        await this._cts.CancelAsync().ConfigureAwait(false);
        if (worker is not null)
        {
            try
            {
                await worker.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected immediate shutdown cancellation.
            }
        }

        this._cts.Dispose();
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        string? pending = null;
        var builder = new StringBuilder(MaxMessageLength);
        var reader = this._channel.Reader;

        while (true)
        {
            try
            {
                if (pending is null && !await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    break;
                }

                builder.Clear();
                if (pending is not null)
                {
                    builder.Append(pending);
                    pending = null;
                }

                while (reader.TryRead(out var next))
                {
                    if (builder.Length > 0 && builder.Length + 1 + next.Length > MaxMessageLength)
                    {
                        pending = next;
                        break;
                    }

                    if (builder.Length > 0)
                    {
                        builder.Append('\n');
                    }

                    builder.Append(next);
                }

                if (builder.Length > 0)
                {
                    await this._sendAsync(builder.ToString(), cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                this._logger?.LogWarning("Discord chat queue send failed: {Message}", DiscordSecretRedactor.Redact(ex));
            }
        }
    }
}
