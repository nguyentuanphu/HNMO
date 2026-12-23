// <copyright file="TeePipeWriter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Diagnostics.Metrics;
using System.IO.Pipelines;
using System.Threading;

/// <summary>
/// <see cref="PipeWriter"/> decorator counting written bytes, zeroing rented spans, and teeing bytes to an optional
/// capture writer switched only at packet boundaries (<see cref="UnflushedBytes"/> == 0 or after flush).
/// </summary>
public sealed class ExtendedPipeWriter : PipeWriter
{
    private readonly PipeWriter inner;
    private readonly Counter<long>? byteCounter;
    private PipeWriter? activeCapture;
    private PipeWriter? pendingCapture;
    private Memory<byte> pendingSpanForCapture;
    private bool captureSwapPending;
    private int unflushedBytes;

    /// <summary>Initializes a new instance of the <see cref="ExtendedPipeWriter"/> class.</summary>
    /// <param name="inner">Underlying target writer.</param>
    /// <param name="byteCounter">Optional outgoing byte counter.</param>
    public ExtendedPipeWriter(PipeWriter inner, Counter<long>? byteCounter = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        this.inner = inner;
        this.byteCounter = byteCounter;
    }

    /// <summary>
    /// Gets or sets the next capture writer, applied safely at the next packet boundary.
    /// </summary>
    public PipeWriter? PendingCaptureWriter
    {
        get => Volatile.Read(ref this.pendingCapture);
        set
        {
            Volatile.Write(ref this.pendingCapture, value);
            Volatile.Write(ref this.captureSwapPending, true);
        }
    }

    /// <inheritdoc />
    public override bool CanGetUnflushedBytes => true;

    /// <inheritdoc />
    public override long UnflushedBytes => this.unflushedBytes;

    /// <inheritdoc />
    public override void Advance(int bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes == 0)
        {
            return;
        }

        if (this.activeCapture is { } capture && this.pendingSpanForCapture.Length >= bytes)
        {
            try
            {
                var dest = capture.GetSpan(bytes);
                this.pendingSpanForCapture.Span[..bytes].CopyTo(dest);
                capture.Advance(bytes);
            }
            catch
            {
                // Capture failures must never break the live connection.
            }

            this.pendingSpanForCapture = this.pendingSpanForCapture[bytes..];
        }

        this.inner.Advance(bytes);
        this.unflushedBytes += bytes;
        this.byteCounter?.Add(bytes);
    }

    /// <inheritdoc />
    public override Memory<byte> GetMemory(int sizeHint = 0)
    {
        this.ApplyPendingCaptureAtBoundary();
        var innerMemory = this.inner.GetMemory(sizeHint);
        innerMemory.Span.Clear();
        this.pendingSpanForCapture = this.activeCapture is not null ? innerMemory : Memory<byte>.Empty;
        return innerMemory;
    }

    /// <inheritdoc />
    public override Span<byte> GetSpan(int sizeHint = 0)
    {
        this.ApplyPendingCaptureAtBoundary();
        if (this.activeCapture is not null)
        {
            var innerMemory = this.inner.GetMemory(sizeHint);
            innerMemory.Span.Clear();
            this.pendingSpanForCapture = innerMemory;
            return innerMemory.Span;
        }

        this.pendingSpanForCapture = Memory<byte>.Empty;
        var innerSpan = this.inner.GetSpan(sizeHint);
        innerSpan.Clear();
        return innerSpan;
    }

    /// <inheritdoc />
    public override async ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default)
    {
        var pendingLength = this.unflushedBytes;
        this.unflushedBytes = 0;
        this.pendingSpanForCapture = Memory<byte>.Empty;

        if (this.activeCapture is { } capture && pendingLength > 0)
        {
            try
            {
                await capture.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Capture must never break the live connection.
            }
        }

        var result = await this.inner.FlushAsync(cancellationToken).ConfigureAwait(false);
        this.ApplyPendingCaptureIfRequested();
        return result;
    }

    /// <inheritdoc />
    public override void CancelPendingFlush() => this.inner.CancelPendingFlush();

    /// <inheritdoc />
    public override void Complete(Exception? exception = null)
    {
        this.pendingSpanForCapture = Memory<byte>.Empty;
        this.inner.Complete(exception);
        this.CompleteCapture(this.activeCapture);
        this.activeCapture = null;
        this.CompleteCapture(Interlocked.Exchange(ref this.pendingCapture, null));
    }

    private void ApplyPendingCaptureAtBoundary()
    {
        if (this.unflushedBytes == 0)
        {
            this.ApplyPendingCaptureIfRequested();
        }
    }

    private void ApplyPendingCaptureIfRequested()
    {
        if (!Volatile.Read(ref this.captureSwapPending))
        {
            return;
        }

        Volatile.Write(ref this.captureSwapPending, false);
        var next = Volatile.Read(ref this.pendingCapture);
        if (!ReferenceEquals(this.activeCapture, next))
        {
            this.activeCapture = next;
        }
    }

    private void CompleteCapture(PipeWriter? capture)
    {
        if (capture is null)
        {
            return;
        }

        try
        {
            capture.Complete();
        }
        catch
        {
            // Ignore double-completion on teardown.
        }
    }
}
