// <copyright file="JsInteropQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map.Map;

using System.Threading;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Microsoft.JSInterop.Infrastructure;

/// <summary>Bounded non-blocking JS interop queue with overflow/caught-up resynchronization (§4.1).</summary>
public sealed class JsInteropQueue : IJSRuntime, IAsyncDisposable
{
    /// <summary>Maximum queued void interop calls.</summary>
    public const int Capacity = 4096;

    private static readonly TimeSpan PumpStopTimeout = TimeSpan.FromSeconds(1);

    private readonly IJSRuntime _inner;
    private readonly CircuitConnectionState _connectionState;
    private readonly ILogger<JsInteropQueue>? _logger;
    private readonly Channel<(string Identifier, object?[]? Args)> _channel;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Task _pumpTask;

    // 0 = Normal, 1 = Overflowed, 2 = CaughtUp
    private int _backpressureState;
    private int _disposing;

    /// <summary>Initializes a new instance of the <see cref="JsInteropQueue"/> class.</summary>
    /// <param name="inner">The underlying JS runtime.</param>
    /// <param name="connectionState">The circuit connection state.</param>
    /// <param name="logger">Optional logger.</param>
    public JsInteropQueue(IJSRuntime inner, CircuitConnectionState connectionState, ILogger<JsInteropQueue>? logger = null)
    {
        this._inner = inner;
        this._connectionState = connectionState;
        this._logger = logger;
        this._channel = Channel.CreateBounded<(string, object?[]?)>(new BoundedChannelOptions(Capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
        this._pumpTask = Task.Run(() => this.PumpAsync(this._disposeCts.Token));
    }

    /// <summary>Occurs once when an overflowed queue drains to empty.</summary>
    public event Action? ResynchronizationRequired;

    /// <inheritdoc />
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        => this.InvokeAsync<TValue>(identifier, CancellationToken.None, args);

    /// <inheritdoc />
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
    {
        if (typeof(TValue) != typeof(IJSVoidResult))
        {
            return this._inner.InvokeAsync<TValue>(identifier, cancellationToken, args);
        }

        if (Volatile.Read(ref this._disposing) != 0
            || !this._connectionState.IsConnected
            || Volatile.Read(ref this._backpressureState) == 2)
        {
            return default;
        }

        if (!this._channel.Writer.TryWrite((identifier, args)))
        {
            if (Interlocked.CompareExchange(ref this._backpressureState, 1, 0) == 0)
            {
                this._logger?.LogDebug("JsInteropQueue overflowed at capacity {Capacity}; dropping calls until resync.", Capacity);
            }
        }

        return default;
    }

    /// <summary>Drains pending queued calls and resets backpressure state to Normal.</summary>
    public void DiscardPending()
    {
        while (this._channel.Reader.TryRead(out _))
        {
        }

        Volatile.Write(ref this._backpressureState, 0);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposing, 1) != 0)
        {
            return;
        }

        await this._disposeCts.CancelAsync().ConfigureAwait(false);
        this._channel.Writer.TryComplete();

        try
        {
            await this._pumpTask.WaitAsync(PumpStopTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Never hang circuit disposal on an unresponsive browser.
        }
        catch (OperationCanceledException)
        {
        }

        this._disposeCts.Dispose();
    }

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var (identifier, args) in this._channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!this._connectionState.IsConnected)
                {
                    continue;
                }

                try
                {
                    await this._inner.InvokeAsync<IJSVoidResult>(identifier, cancellationToken, args).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    this._logger?.LogDebug(ex, "JsInteropQueue call {Identifier} failed.", identifier);
                }

                if (Volatile.Read(ref this._backpressureState) == 1
                    && this._channel.Reader.Count == 0
                    && Interlocked.CompareExchange(ref this._backpressureState, 2, 1) == 1)
                {
                    this.ResynchronizationRequired?.Invoke();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
