// <copyright file="DiscordChatQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Per-channel outbound chat relay pump backed by a fixed 100-slot circular ring and pulse coordinator (OQ-8).
/// </summary>
public sealed class DiscordChatQueue : IAsyncDisposable
{
    /// <summary>Hardcoded ring slot count per spec OQ-8.</summary>
    public const int Capacity = 100;

    /// <summary>Maximum plain-text Discord message payload length.</summary>
    public const int MaxMessageLength = 2000;

    private readonly object _stateGate = new();
    private readonly FixedTextRing _outboundRing = new(Capacity);
    private readonly Func<string, CancellationToken, ValueTask> _deliverPayloadAsync;
    private readonly ILogger? _diagnosticLog;
    private readonly CancellationTokenSource _abortSignal = new();
    private TaskCompletionSource<bool>? _wakePulse;
    private Task? _pumpExecution;
    private RelayPumpPhase _phase = RelayPumpPhase.Dormant;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordChatQueue"/> class.
    /// </summary>
    /// <param name="sendAsync">Asynchronous plain-text channel transmitter.</param>
    /// <param name="logger">Optional diagnostic logger.</param>
    public DiscordChatQueue(Func<string, CancellationToken, ValueTask> sendAsync, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(sendAsync);
        this._deliverPayloadAsync = sendAsync;
        this._diagnosticLog = logger;
    }

    private enum RelayPumpPhase : byte
    {
        Dormant = 0,
        Active = 1,
        Halted = 2,
    }

    /// <summary>
    /// Buffers a formatted chat line (clipped at 2000 UTF-16 chars without ellipsis) and wakes the pump lazily.
    /// </summary>
    /// <param name="line">Formatted outbound chat line.</param>
    public void Enqueue(string line)
    {
        if (line is not { Length: > 0 })
        {
            return;
        }

        var clippedSegment = line.Length > MaxMessageLength ? line[..MaxMessageLength] : line;
        TaskCompletionSource<bool>? signalToFire;

        lock (this._stateGate)
        {
            if (this._phase == RelayPumpPhase.Halted)
            {
                return;
            }

            this._outboundRing.PushOverwritingOldest(clippedSegment);
            if (this._phase == RelayPumpPhase.Dormant)
            {
                this._phase = RelayPumpPhase.Active;
                var token = this._abortSignal.Token;
                this._pumpExecution = Task.Run(() => this.ExecuteRelayCycleAsync(token), CancellationToken.None);
            }

            signalToFire = this._wakePulse;
            this._wakePulse = null;
        }

        signalToFire?.TrySetResult(true);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => this.HaltImmediateAsync();

    private async ValueTask HaltImmediateAsync()
    {
        Task? activeRun;
        TaskCompletionSource<bool>? pendingSignal;

        lock (this._stateGate)
        {
            if (this._phase == RelayPumpPhase.Halted)
            {
                return;
            }

            this._phase = RelayPumpPhase.Halted;
            this._outboundRing.ResetSlots();
            activeRun = this._pumpExecution;
            pendingSignal = this._wakePulse;
            this._wakePulse = null;
        }

        pendingSignal?.TrySetResult(false);
        await this._abortSignal.CancelAsync().ConfigureAwait(false);
        if (activeRun is not null)
        {
            await activeRun.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        this._abortSignal.Dispose();
    }

    private async Task ExecuteRelayCycleAsync(CancellationToken abortToken)
    {
        while (!abortToken.IsCancellationRequested)
        {
            try
            {
                if (!this.ClaimFrameOrRegisterPulse(out var combinedFrame, out var waitHandle))
                {
                    return;
                }

                if (waitHandle is not null)
                {
                    _ = await waitHandle.WaitAsync(abortToken).ConfigureAwait(false);
                    continue;
                }

                if (combinedFrame is not null)
                {
                    await this._deliverPayloadAsync(combinedFrame, abortToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException haltNotice) when (abortToken.IsCancellationRequested)
            {
                _ = haltNotice;
                return;
            }
            catch (Exception sendFailure)
            {
                this._diagnosticLog?.LogWarning(
                    "Outbound chat relay dispatch failed: {Reason}",
                    DiscordSecretRedactor.Redact(sendFailure));
            }
        }
    }

    private bool ClaimFrameOrRegisterPulse(out string? combinedFrame, out Task<bool>? waitHandle)
    {
        lock (this._stateGate)
        {
            if (this._phase == RelayPumpPhase.Halted)
            {
                combinedFrame = null;
                waitHandle = null;
                return false;
            }

            if (this._outboundRing.Count == 0)
            {
                this._wakePulse ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                combinedFrame = null;
                waitHandle = this._wakePulse.Task;
                return true;
            }

            var leadLine = this._outboundRing.TakeOldest();
            if (!this._outboundRing.TryInspectOldest(out var follower)
                || leadLine.Length + 1 + follower.Length > MaxMessageLength)
            {
                combinedFrame = leadLine;
                waitHandle = null;
                return true;
            }

            var coalescedLines = new List<string>(4) { leadLine };
            var charBudget = leadLine.Length;
            while (this._outboundRing.TryInspectOldest(out var candidate)
                && charBudget + 1 + candidate.Length <= MaxMessageLength)
            {
                coalescedLines.Add(this._outboundRing.TakeOldest());
                charBudget += 1 + candidate.Length;
            }

            combinedFrame = string.Join('\n', coalescedLines);
            waitHandle = null;
            return true;
        }
    }

    private sealed class FixedTextRing(int slotCapacity)
    {
        private readonly string?[] _ringBuffer = new string?[slotCapacity];
        private int _headOffset;

        public int Count { get; private set; }

        public void PushOverwritingOldest(string entry)
        {
            if (this.Count == this._ringBuffer.Length)
            {
                this._ringBuffer[this._headOffset] = entry;
                this._headOffset = (this._headOffset + 1) % this._ringBuffer.Length;
                return;
            }

            var writeSlot = (this._headOffset + this.Count) % this._ringBuffer.Length;
            this._ringBuffer[writeSlot] = entry;
            this.Count++;
        }

        public bool TryInspectOldest(out string oldest)
        {
            if (this.Count == 0)
            {
                oldest = string.Empty;
                return false;
            }

            oldest = this._ringBuffer[this._headOffset]!;
            return true;
        }

        public string TakeOldest()
        {
            var value = this._ringBuffer[this._headOffset]!;
            this._ringBuffer[this._headOffset] = null;
            this._headOffset = (this._headOffset + 1) % this._ringBuffer.Length;
            this.Count--;
            return value;
        }

        public void ResetSlots()
        {
            Array.Clear(this._ringBuffer);
            this._headOffset = 0;
            this.Count = 0;
        }
    }
}
