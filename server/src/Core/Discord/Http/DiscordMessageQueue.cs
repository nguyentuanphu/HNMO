// <copyright file="DiscordMessageQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Circular drop-oldest notification embed dispatcher packing up to 10 embeds or 6000 UTF-16 characters per batch.
/// </summary>
public sealed class DiscordMessageQueue : IAsyncDisposable
{
    /// <summary>Maximum drain window granted during shutdown before aborting in-flight delivery.</summary>
    public static readonly TimeSpan ShutdownFlushTimeout = TimeSpan.FromSeconds(5);

    private readonly object _syncGate = new();
    private readonly CircularEmbedWindow _embedWindow;
    private readonly Func<IReadOnlyList<DiscordEmbed>, CancellationToken, ValueTask> _transmitEnvelopeAsync;
    private readonly ILogger? _eventLog;
    private readonly CancellationTokenSource _cancelSource = new();
    private TaskCompletionSource<bool>? _arrivalPulse;
    private Task? _dispatcherRun;
    private DispatcherLifecycle _lifecycle = DispatcherLifecycle.Idle;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordMessageQueue"/> class.
    /// </summary>
    /// <param name="capacity">Maximum buffered embeds (clamped to at least 1).</param>
    /// <param name="sendBatchAsync">Asynchronous batch transmitter.</param>
    /// <param name="logger">Optional diagnostic logger.</param>
    public DiscordMessageQueue(
        int capacity,
        Func<IReadOnlyList<DiscordEmbed>, CancellationToken, ValueTask> sendBatchAsync,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sendBatchAsync);
        this._transmitEnvelopeAsync = sendBatchAsync;
        this._eventLog = logger;
        this._embedWindow = new CircularEmbedWindow(Math.Max(capacity, 1));
    }

    private enum DispatcherLifecycle : byte
    {
        Idle = 0,
        Running = 1,
        Draining = 2,
        Stopped = 3,
    }

    /// <summary>
    /// Clamps <paramref name="embed"/> to Discord field limits, appends it to the ring, and starts the pump if idle.
    /// </summary>
    /// <param name="embed">Notification embed to buffer.</param>
    /// <returns><see langword="true"/> when buffered; <see langword="false"/> after shutdown begins.</returns>
    public bool Enqueue(DiscordEmbed embed)
    {
        var clampedItem = embed.Limit();
        DiscordEmbed? evictedItem;
        TaskCompletionSource<bool>? pulseToTrigger;

        lock (this._syncGate)
        {
            if (this._lifecycle is DispatcherLifecycle.Draining or DispatcherLifecycle.Stopped)
            {
                return false;
            }

            this._embedWindow.AppendEvictingOldest(clampedItem, out evictedItem);
            if (this._lifecycle == DispatcherLifecycle.Idle)
            {
                this._lifecycle = DispatcherLifecycle.Running;
                var token = this._cancelSource.Token;
                this._dispatcherRun = Task.Run(() => this.PumpEnvelopesAsync(token), CancellationToken.None);
            }

            pulseToTrigger = this._arrivalPulse;
            this._arrivalPulse = null;
        }

        if (evictedItem is not null)
        {
            this._eventLog?.LogWarning(
                "Notification embed buffer reached limit; evicted oldest entry '{Title}'.",
                evictedItem.Title);
        }

        pulseToTrigger?.TrySetResult(true);
        return true;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => this.FlushAndTerminateAsync();

    private async ValueTask FlushAndTerminateAsync()
    {
        Task? activePump;
        TaskCompletionSource<bool>? waitingSignal;

        lock (this._syncGate)
        {
            if (this._lifecycle is DispatcherLifecycle.Draining or DispatcherLifecycle.Stopped)
            {
                return;
            }

            activePump = this._dispatcherRun;
            this._lifecycle = activePump is null ? DispatcherLifecycle.Stopped : DispatcherLifecycle.Draining;
            waitingSignal = this._arrivalPulse;
            this._arrivalPulse = null;
        }

        waitingSignal?.TrySetResult(true);
        if (activePump is not null)
        {
            using var graceTimerSource = new CancellationTokenSource();
            var delayGuard = Task.Delay(ShutdownFlushTimeout, graceTimerSource.Token);
            var finishedWithinWindow = await Task.WhenAny(activePump, delayGuard).ConfigureAwait(false) == activePump;
            await graceTimerSource.CancelAsync().ConfigureAwait(false);

            if (!finishedWithinWindow)
            {
                await this._cancelSource.CancelAsync().ConfigureAwait(false);
            }

            await activePump.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        this._cancelSource.Dispose();
    }

    private async Task PumpEnvelopesAsync(CancellationToken abortToken)
    {
        while (!abortToken.IsCancellationRequested)
        {
            try
            {
                if (!this.TakeEnvelopeOrAwaitSignal(out var nextEnvelope, out var pulseTask))
                {
                    return;
                }

                if (pulseTask is not null)
                {
                    _ = await pulseTask.WaitAsync(abortToken).ConfigureAwait(false);
                    continue;
                }

                if (nextEnvelope is not null)
                {
                    await this._transmitEnvelopeAsync(nextEnvelope, abortToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException abortNotice) when (abortToken.IsCancellationRequested)
            {
                _ = abortNotice;
                return;
            }
            catch (Exception deliveryFailure)
            {
                this._eventLog?.LogError(
                    "Notification embed batch transmission failed: {Reason}",
                    DiscordSecretRedactor.Redact(deliveryFailure));
            }
        }
    }

    private bool TakeEnvelopeOrAwaitSignal(out List<DiscordEmbed>? nextEnvelope, out Task<bool>? pulseTask)
    {
        lock (this._syncGate)
        {
            if (this._lifecycle == DispatcherLifecycle.Stopped)
            {
                nextEnvelope = null;
                pulseTask = null;
                return false;
            }

            if (this._embedWindow.StoredItems == 0)
            {
                if (this._lifecycle == DispatcherLifecycle.Draining)
                {
                    this._lifecycle = DispatcherLifecycle.Stopped;
                    nextEnvelope = null;
                    pulseTask = null;
                    return false;
                }

                this._arrivalPulse ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                nextEnvelope = null;
                pulseTask = this._arrivalPulse.Task;
                return true;
            }

            var anchorEmbed = this._embedWindow.PopOldest();
            var packedBatch = new List<DiscordEmbed>(DiscordEmbed.MaxEmbedsPerMessage) { anchorEmbed };
            var combinedChars = anchorEmbed.TextLength;

            while (packedBatch.Count < DiscordEmbed.MaxEmbedsPerMessage
                && this._embedWindow.TryPeekOldest(out var candidateEmbed)
                && combinedChars + candidateEmbed.TextLength <= DiscordEmbed.MaxTotalTextLength)
            {
                packedBatch.Add(this._embedWindow.PopOldest());
                combinedChars += candidateEmbed.TextLength;
            }

            nextEnvelope = packedBatch;
            pulseTask = null;
            return true;
        }
    }

    private sealed class CircularEmbedWindow(int slotCount)
    {
        private readonly DiscordEmbed?[] _slots = new DiscordEmbed?[slotCount];
        private int _oldestCursor;

        public int StoredItems { get; private set; }

        public void AppendEvictingOldest(DiscordEmbed item, out DiscordEmbed? evicted)
        {
            if (this.StoredItems == this._slots.Length)
            {
                evicted = this._slots[this._oldestCursor];
                this._slots[this._oldestCursor] = item;
                this._oldestCursor = (this._oldestCursor + 1) % this._slots.Length;
                return;
            }

            evicted = null;
            var targetIndex = (this._oldestCursor + this.StoredItems) % this._slots.Length;
            this._slots[targetIndex] = item;
            this.StoredItems++;
        }

        public bool TryPeekOldest(out DiscordEmbed oldest)
        {
            if (this.StoredItems == 0)
            {
                oldest = default!;
                return false;
            }

            oldest = this._slots[this._oldestCursor]!;
            return true;
        }

        public DiscordEmbed PopOldest()
        {
            var entry = this._slots[this._oldestCursor]!;
            this._slots[this._oldestCursor] = null;
            this._oldestCursor = (this._oldestCursor + 1) % this._slots.Length;
            this.StoredItems--;
            return entry;
        }
    }
}
