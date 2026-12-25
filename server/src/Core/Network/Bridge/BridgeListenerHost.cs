// <copyright file="BridgeListenerHost.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Manages a single loopback-only bridge <see cref="Listener"/> at <c>primaryPort + offset</c> with exponential retry
/// and explicit configuration error reporting (spec Q9).
/// </summary>
public sealed class BridgeListenerHost : IDisposable
{
    private static readonly int[] RetryDelayScheduleMs = [250, 500, 1000, 2000, 4000, 5000];

    private readonly object gate = new();
    private readonly Func<int, Listener> listenerFactory;
    private readonly ILogger logger;
    private readonly CancellationTokenSource stopCts = new();
    private readonly int offset;
    private readonly string? offsetError;
    private readonly int backlog;

    private Listener? listener;
    private Task? watchTask;
    private EndpointBindState state;
    private string? error;
    private int attempts;
    private DateTime? boundUtc;
    private bool stopped;
    private bool started;

    /// <summary>Initializes a new instance of the <see cref="BridgeListenerHost"/> class using process bridge settings.</summary>
    /// <param name="primaryPort">Primary public listening port.</param>
    /// <param name="listenerFactory">Factory creating a loopback bridge listener for the computed bridge port.</param>
    /// <param name="logger">Logger instance.</param>
    /// <param name="backlog">TCP listen backlog.</param>
    public BridgeListenerHost(int primaryPort, Func<int, Listener> listenerFactory, ILogger logger, int backlog = Listener.DefaultBacklog)
        : this(primaryPort, ProxyHeader.BridgePortOffset, ProxyHeader.BridgePortOffsetError, listenerFactory, logger, backlog)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="BridgeListenerHost"/> class with explicit offset settings.</summary>
    /// <param name="primaryPort">Primary public listening port.</param>
    /// <param name="offset">Bridge port offset.</param>
    /// <param name="offsetError">Optional pre-existing configuration error.</param>
    /// <param name="listenerFactory">Factory creating a loopback bridge listener for the computed bridge port.</param>
    /// <param name="logger">Logger instance.</param>
    /// <param name="backlog">TCP listen backlog.</param>
    public BridgeListenerHost(
        int primaryPort,
        int offset,
        string? offsetError,
        Func<int, Listener> listenerFactory,
        ILogger logger,
        int backlog = Listener.DefaultBacklog)
    {
        ArgumentNullException.ThrowIfNull(listenerFactory);
        ArgumentNullException.ThrowIfNull(logger);

        this.PrimaryPort = primaryPort;
        this.offset = offset;
        this.offsetError = offsetError;
        this.listenerFactory = listenerFactory;
        this.logger = logger;
        this.backlog = backlog;

        if (!string.IsNullOrEmpty(offsetError))
        {
            this.state = EndpointBindState.ConfigError;
            this.error = offsetError;
            this.BridgePort = null;
        }
        else if (offset <= 0)
        {
            this.state = EndpointBindState.Off;
            this.BridgePort = null;
        }
        else
        {
            var computed = ProxyHeader.BridgePortFor(primaryPort, offset);
            if (computed is null)
            {
                this.state = EndpointBindState.ConfigError;
                this.error = $"Bridge port {primaryPort} + {offset} exceeds 65535.";
                this.BridgePort = null;
            }
            else
            {
                this.BridgePort = computed;
                this.state = EndpointBindState.Retrying;
            }
        }
    }

    /// <summary>Gets or sets the cap applied to exponential retry delays.</summary>
    public static TimeSpan MaximumRetryDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets the healthy-state check interval.</summary>
    public static TimeSpan CheckInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets the primary listening port.</summary>
    public int PrimaryPort { get; }

    /// <summary>Gets the computed loopback bridge port, or <see langword="null"/> when disabled or invalid.</summary>
    public int? BridgePort { get; }

    /// <summary>Gets the current lifecycle state.</summary>
    public EndpointBindState State
    {
        get
        {
            lock (this.gate)
            {
                return this.state;
            }
        }
    }

    /// <summary>Gets the latest error description, if any.</summary>
    public string? Error
    {
        get
        {
            lock (this.gate)
            {
                return this.error;
            }
        }
    }

    /// <summary>Gets the cumulative bind failure count.</summary>
    public int Attempts
    {
        get
        {
            lock (this.gate)
            {
                return this.attempts;
            }
        }
    }

    /// <summary>Gets the UTC timestamp when the bridge listener last bound successfully.</summary>
    public DateTime? BoundUtc
    {
        get
        {
            lock (this.gate)
            {
                return this.boundUtc;
            }
        }
    }

    /// <summary>Gets a value indicating whether the underlying bridge listener is currently bound.</summary>
    public bool IsBound
    {
        get
        {
            lock (this.gate)
            {
                return this.listener is { IsBound: true };
            }
        }
    }

    /// <summary>Computes the retry delay for a given failure count (250ms, 500ms, 1s, 2s, 4s, 5s capped).</summary>
    /// <param name="failures">Positive failure attempt count.</param>
    /// <returns>Clamped delay.</returns>
    public static TimeSpan RetryDelay(int failures)
    {
        if (failures <= 0)
        {
            return TimeSpan.FromMilliseconds(RetryDelayScheduleMs[0]);
        }

        var index = Math.Min(failures - 1, RetryDelayScheduleMs.Length - 1);
        var delay = TimeSpan.FromMilliseconds(RetryDelayScheduleMs[index]);
        return delay > MaximumRetryDelay ? MaximumRetryDelay : delay;
    }

    /// <summary>Attempts immediate bind and starts the background supervision loop.</summary>
    public void Start()
    {
        lock (this.gate)
        {
            if (this.stopped || this.started)
            {
                return;
            }

            if (this.state is EndpointBindState.Off or EndpointBindState.ConfigError || this.BridgePort is null)
            {
                return;
            }

            this.started = true;
            this.listener = this.listenerFactory(this.BridgePort.Value);
            this.TryBindLocked();
            this.watchTask = this.WatchLoopAsync();
        }
    }

    /// <summary>Permanently stops the bridge host and its listener.</summary>
    public void Stop()
    {
        Listener? toStop;
        lock (this.gate)
        {
            if (this.stopped)
            {
                return;
            }

            this.stopped = true;
            this.state = EndpointBindState.Stopped;
            toStop = this.listener;
            this.listener = null;
        }

        try
        {
            this.stopCts.Cancel();
        }
        catch
        {
            // Ignore cancellation errors.
        }

        toStop?.Stop();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Stop();
        this.stopCts.Dispose();
    }

    private void TryBindLocked()
    {
        if (this.stopped || this.listener is null)
        {
            return;
        }

        try
        {
            this.listener.Start(this.backlog);
            this.state = EndpointBindState.Bound;
            this.error = null;
            this.attempts = 0;
            this.boundUtc = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            this.attempts++;
            this.state = EndpointBindState.Retrying;
            this.error = ex.Message;
            if (this.attempts == 1 || this.attempts % 60 == 0)
            {
                this.logger.LogError(ex, "Bridge listener bind failed for port {BridgePort} (primary {PrimaryPort}, attempt {Attempt}).", this.BridgePort, this.PrimaryPort, this.attempts);
            }
        }
    }

    private async Task WatchLoopAsync()
    {
        var token = this.stopCts.Token;
        while (!token.IsCancellationRequested)
        {
            TimeSpan delay;
            lock (this.gate)
            {
                if (this.stopped)
                {
                    break;
                }

                delay = this.attempts == 0 ? CheckInterval : RetryDelay(this.attempts);
            }

            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            lock (this.gate)
            {
                if (this.stopped || this.listener is null)
                {
                    break;
                }

                if (!this.listener.IsBound)
                {
                    if (this.state == EndpointBindState.Bound)
                    {
                        this.logger.LogError("Bridge listener on port {BridgePort} unexpectedly unbound; rebinding.", this.BridgePort);
                    }

                    this.TryBindLocked();
                }
            }
        }
    }
}
