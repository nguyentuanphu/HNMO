// <copyright file="DiscordChatQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Text;
using System.Threading;
using System.Threading.Channels;

/// <summary>Bounded <c>DropOldest</c> capacity-100 chat bridge outbound queue with 2000-char batching (§4.4, §5.3).</summary>
public sealed class DiscordChatQueue : IAsyncDisposable
{
    /// <summary>Hardcoded capacity (§4.4, <c>OQ-8</c>).</summary>
    public const int Capacity = 100;

    /// <summary>Maximum Discord message length (§5.3).</summary>
    public const int MaxMessageLength = 2000;

    private readonly Channel<string> _channel = Channel.CreateBounded<string>(new BoundedChannelOptions(Capacity)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
    });

    private readonly Func<string, CancellationToken, Task> _sendAsync;
    private readonly Lock _sync = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private Task? _worker;
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="DiscordChatQueue"/> class.</summary>
    /// <param name="sendAsync">The channel send callback.</param>
    public DiscordChatQueue(Func<string, CancellationToken, Task> sendAsync)
    {
        this._sendAsync = sendAsync ?? throw new ArgumentNullException(nameof(sendAsync));
    }

    /// <summary>Enqueues a single chat line (silently ignored after disposal).</summary>
    /// <param name="line">The line to send.</param>
    public void Enqueue(string line)
    {
        if (string.IsNullOrEmpty(line) || Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        var clamped = line.Length <= MaxMessageLength ? line : line[..MaxMessageLength];
        if (this._channel.Writer.TryWrite(clamped))
        {
            this.EnsureWorkerStarted();
        }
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
        var worker = Volatile.Read(ref this._worker);
        if (worker is not null)
        {
            try
            {
                await worker.ConfigureAwait(false);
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
        var sb = new StringBuilder();
        string? pending = null;

        while (pending is not null || await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sb.Clear();
            if (pending is not null)
            {
                sb.Append(pending);
                pending = null;
            }

            while (reader.TryRead(out var next))
            {
                if (sb.Length == 0)
                {
                    sb.Append(next);
                    continue;
                }

                if (sb.Length + 1 + next.Length <= MaxMessageLength)
                {
                    sb.Append('\n').Append(next);
                }
                else
                {
                    pending = next;
                    break;
                }
            }

            if (sb.Length > 0)
            {
                await this._sendAsync(sb.ToString(), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
