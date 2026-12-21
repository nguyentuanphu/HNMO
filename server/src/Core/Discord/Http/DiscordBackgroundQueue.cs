// <copyright file="DiscordBackgroundQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Threading;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

/// <summary>
/// Bounded non-blocking background work queue (capacity 100 per OQ-8) for DMs and scheduled events.
/// </summary>
public sealed class DiscordBackgroundQueue : IAsyncDisposable
{
    /// <summary>Fixed capacity matching spec OQ-8 parity.</summary>
    public const int Capacity = 100;

    /// <summary>Maximum wait during shutdown cancellation.</summary>
    public static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(10);

    private readonly Channel<Func<CancellationToken, ValueTask>> _channel;
    private readonly ILogger? _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _workerTask;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordBackgroundQueue"/> class.
    /// </summary>
    /// <param name="logger">Optional logger.</param>
    public DiscordBackgroundQueue(ILogger? logger = null)
    {
        this._logger = logger;
        this._channel = Channel.CreateBounded<Func<CancellationToken, ValueTask>>(new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });

        this._workerTask = Task.Run(() => this.RunLoopAsync(this._cts.Token), CancellationToken.None);
    }

    /// <summary>
    /// Attempts to enqueue a background job without blocking.
    /// </summary>
    /// <param name="workItem">The asynchronous work item.</param>
    /// <returns><see langword="true"/> if queued; <see langword="false"/> if full or stopped.</returns>
    public bool TryEnqueue(Func<CancellationToken, ValueTask> workItem)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        if (this._disposed || !this._channel.Writer.TryWrite(workItem))
        {
            this._logger?.LogWarning("Discord background queue rejected work item because it is full or stopped.");
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        this._channel.Writer.TryComplete();
        await this._cts.CancelAsync().ConfigureAwait(false);

        try
        {
            await this._workerTask.WaitAsync(ShutdownTimeout).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            // Expected during shutdown.
        }

        this._cts.Dispose();
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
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
                    this._logger?.LogError("Discord background task failed: {Message}", DiscordSecretRedactor.Redact(ex));
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }
}
