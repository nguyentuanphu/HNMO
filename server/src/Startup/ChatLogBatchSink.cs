// <copyright file="ChatLogBatchSink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.GameLogic.PlugIns.Chat;

/// <summary>
/// Bounded asynchronous queue and worker for persisting <see cref="ChatLogEntry"/> records without spawning
/// unbounded thread-pool tasks or blocking the game thread under chat spikes.
/// </summary>
internal sealed class ChatLogBatchSink : IAsyncDisposable
{
    private readonly Lock _sync = new();
    private readonly Queue<ChatLogEntry> _queue;
    private readonly SemaphoreSlim _signal = new(0);
    private readonly int _capacity;
    private readonly Action<ChatLogEntry> _writeEntry;
    private readonly Task _worker;
    private int _droppedCount;
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatLogBatchSink"/> class.
    /// </summary>
    /// <param name="writeEntry">Callback invoked by the background worker to persist each entry.</param>
    /// <param name="capacity">Maximum buffered chat log entries before evicting oldest with <see cref="DroppedCount"/>.</param>
    public ChatLogBatchSink(Action<ChatLogEntry> writeEntry, int capacity = 2048)
    {
        ArgumentNullException.ThrowIfNull(writeEntry);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);

        this._writeEntry = writeEntry;
        this._capacity = capacity;
        this._queue = new Queue<ChatLogEntry>(Math.Min(capacity, 256));
        this._worker = Task.Run(this.ProcessLoopAsync);
    }

    /// <summary>
    /// Gets the number of buffered entries dropped when capacity was exceeded (for tests/diagnostics).
    /// </summary>
    public int DroppedCount => Volatile.Read(ref this._droppedCount);

    /// <summary>
    /// Queues a chat log entry for background persistence without blocking the caller.
    /// When the buffer is full, the oldest queued entry is evicted and <see cref="DroppedCount"/> is incremented.
    /// </summary>
    /// <param name="entry">The chat log entry.</param>
    /// <returns><see langword="true"/> if queued; <see langword="false"/> if disposed.</returns>
    public bool Enqueue(ChatLogEntry entry)
    {
        bool shouldRelease = false;
        lock (this._sync)
        {
            if (Volatile.Read(ref this._disposed) != 0)
            {
                return false;
            }

            if (this._queue.Count >= this._capacity)
            {
                this._queue.Dequeue();
                Interlocked.Increment(ref this._droppedCount);
            }
            else
            {
                shouldRelease = true;
            }

            this._queue.Enqueue(entry);
        }

        if (shouldRelease)
        {
            this._signal.Release();
        }

        return true;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        bool shouldRelease = false;
        lock (this._sync)
        {
            if (Interlocked.Exchange(ref this._disposed, 1) != 0)
            {
                return;
            }

            shouldRelease = true;
        }

        if (shouldRelease)
        {
            this._signal.Release();
        }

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
            while (true)
            {
                await this._signal.WaitAsync().ConfigureAwait(false);
                ChatLogEntry? next = null;
                var done = false;
                lock (this._sync)
                {
                    if (this._queue.Count > 0)
                    {
                        next = this._queue.Dequeue();
                    }
                    else if (Volatile.Read(ref this._disposed) != 0)
                    {
                        done = true;
                    }
                }

                if (done)
                {
                    break;
                }

                if (next is not { } entry)
                {
                    continue;
                }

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
            // Worker stopped cleanly.
        }
    }
}
