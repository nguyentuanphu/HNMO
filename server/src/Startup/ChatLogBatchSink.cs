// <copyright file="ChatLogBatchSink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using System.Threading.Channels;
using HNMO.GameLogic.PlugIns.Chat;

/// <summary>
/// Bounded asynchronous queue and worker for persisting <see cref="ChatLogEntry"/> records without spawning
/// unbounded thread-pool tasks under chat spikes.
/// </summary>
internal sealed class ChatLogBatchSink : IAsyncDisposable
{
    private readonly Channel<ChatLogEntry> _channel;
    private readonly Action<ChatLogEntry> _writeEntry;
    private readonly Task _worker;
    private int _droppedCount;
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatLogBatchSink"/> class.
    /// </summary>
    /// <param name="writeEntry">Callback invoked by the background worker to persist each entry.</param>
    /// <param name="capacity">Maximum buffered chat log entries before dropping oldest.</param>
    public ChatLogBatchSink(Action<ChatLogEntry> writeEntry, int capacity = 2048)
    {
        ArgumentNullException.ThrowIfNull(writeEntry);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);

        this._writeEntry = writeEntry;
        this._channel = Channel.CreateBounded<ChatLogEntry>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            });
        this._worker = Task.Run(this.ProcessLoopAsync);
    }

    /// <summary>
    /// Gets the number of buffered entries evicted when capacity was exceeded (for tests/diagnostics).
    /// </summary>
    public int DroppedCount => Volatile.Read(ref this._droppedCount);

    /// <summary>
    /// Queues a chat log entry for background persistence without blocking the caller.
    /// </summary>
    /// <param name="entry">The chat log entry.</param>
    /// <returns><see langword="true"/> if queued; <see langword="false"/> if disposed.</returns>
    public bool Enqueue(ChatLogEntry entry)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return false;
        }

        if (this._channel.Writer.TryWrite(entry))
        {
            return true;
        }

        Interlocked.Increment(ref this._droppedCount);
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
        try
        {
            await this._worker.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch
        {
            // Shutdown must stay bounded even if the DB sink is stalled.
        }
    }

    private async Task ProcessLoopAsync()
    {
        try
        {
            await foreach (var entry in this._channel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    this._writeEntry(entry);
                }
                catch
                {
                    // Avoid disrupting game chat or crashing the worker if DB is busy or offline.
                }
            }
        }
        catch
        {
            // Channel closed/completed.
        }
    }
}
