// <copyright file="BridgeListenerHost.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Keeps the web bridge listener of one game port (<see cref="ProxyHeader.BridgePortFor"/>) bound: a failed bind (the
/// port is taken by another program, a listener of an older process which hasn't let go yet) is not only a log line,
/// it is tried again with a backoff until it succeeds or the listener is stopped, and its state is readable
/// (<see cref="State"/>, <see cref="Error"/>) for the endpoint snapshot and the readiness of the Realm.
/// </summary>
/// <remarks>
/// <para>
/// Why a rebind of the one listener and not a restart of the Realm: the players' listener and every connected desktop
/// player stay untouched, and the game state isn't lost; only web players can't connect while the bridge port is taken.
/// </para>
/// <para>
/// There is always exactly one <see cref="Listener"/> per host: a rebind starts that same listener again, whose
/// <see cref="Listener.Start"/> does nothing while it runs, so there is never a second accept worker; the handlers are
/// subscribed once, when it is created. A stop is final: no bind happens after it (a lock orders both).
/// </para>
/// <para>
/// The delays between tries are 250 ms, 500 ms, 1 s, 2 s, 4 s and then <see cref="MaximumRetryDelay"/> (5 s): a port which
/// is let go is bound again within <see cref="MaximumRetryDelay"/> plus <see cref="CheckInterval"/>. A bound listener is
/// checked every <see cref="CheckInterval"/>; a listener which closed itself (an accept error it couldn't recover from)
/// is bound again the same way.
/// </para>
/// </remarks>
public sealed class BridgeListenerHost : IDisposable
{
    private readonly Listener? _listener;
    private readonly ILogger _logger;
    private readonly int _backlog;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private Task? _watch;
    private volatile string? _error;
    private int _state = (int)EndpointBindState.Off;
    private int _attempts;
    private long _boundTicks;
    private bool _stopped;

    /// <summary>
    /// Initializes a new instance of the <see cref="BridgeListenerHost"/> class.
    /// </summary>
    /// <param name="primaryPort">The players' port.</param>
    /// <param name="createListener">Creates the bridge listener for its port, with its handlers.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="backlog">The backlog of the listener.</param>
    /// <param name="offset">The offset; <see cref="ProxyHeader.BridgePortOffset"/> when omitted.</param>
    public BridgeListenerHost(int primaryPort, Func<int, Listener> createListener, ILogger logger, int backlog = (int)System.Net.Sockets.SocketOptionName.MaxConnections, int? offset = null)
    {
        this.PrimaryPort = primaryPort;
        this._logger = logger;
        this._backlog = backlog;
        var distance = offset ?? ProxyHeader.BridgePortOffset;
        this.BridgePort = ProxyHeader.BridgePortFor(primaryPort, distance);
        if (this.BridgePort is { } bridgePort)
        {
            this._listener = createListener(bridgePort);
        }
        else if (offset is null && ProxyHeader.BridgePortOffsetError is { } offsetError)
        {
            this.SetState(EndpointBindState.ConfigError, offsetError);
        }
        else if (distance > 0)
        {
            this.SetState(EndpointBindState.ConfigError, $"The bridge port of port {primaryPort} would be {(long)primaryPort + distance}, above 65535 ({ProxyHeader.BridgePortOffsetVariable}={distance}).");
        }
    }

    /// <summary>Gets or sets the longest wait between two binds.</summary>
    public static TimeSpan MaximumRetryDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets how often a bound listener is checked.</summary>
    public static TimeSpan CheckInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets the players' port.</summary>
    public int PrimaryPort { get; }

    /// <summary>Gets the bridge port; <c>null</c> when there is no bridge listener.</summary>
    public int? BridgePort { get; }

    /// <summary>Gets the state of the bind.</summary>
    public EndpointBindState State => (EndpointBindState)Volatile.Read(ref this._state);

    /// <summary>Gets why the listener isn't bound; <c>null</c> while it is (or when there is none on purpose).</summary>
    public string? Error => this._error;

    /// <summary>Gets the failed binds since the last successful one.</summary>
    public int Attempts => Volatile.Read(ref this._attempts);

    /// <summary>Gets when the listener was bound the last time.</summary>
    public DateTime? BoundUtc => Interlocked.Read(ref this._boundTicks) is var ticks and > 0 ? new DateTime(ticks, DateTimeKind.Utc) : null;

    /// <summary>Gets a value indicating whether the listener is bound now.</summary>
    public bool IsBound => this._listener?.IsBound ?? false;

    /// <summary>
    /// Gets the delay before the next bind after <paramref name="failures"/> failed binds in a row.
    /// </summary>
    /// <param name="failures">The failed binds in a row (at least one).</param>
    /// <returns>250 ms doubled per failure, at most <see cref="MaximumRetryDelay"/>.</returns>
    public static TimeSpan RetryDelay(int failures)
    {
        var exponent = Math.Clamp(failures - 1, 0, 10);
        var delay = TimeSpan.FromMilliseconds(250 * (1L << exponent));
        return delay < MaximumRetryDelay ? delay : MaximumRetryDelay;
    }

    /// <summary>
    /// Binds the listener now; when that fails, it is tried again in the background. Never throws for a taken port.
    /// </summary>
    public void Start()
    {
        if (this._listener is null)
        {
            if (this.State == EndpointBindState.ConfigError)
            {
                this._logger.LogError("No web bridge listener for port {Port}: {Reason}", this.PrimaryPort, this._error);
            }

            return;
        }

        lock (this._gate)
        {
            if (this._stopped || this._watch is not null)
            {
                return;
            }

            this.TryBind();
            var token = this._stop.Token;
            this._watch = Task.Run(() => this.WatchAsync(token));
        }
    }

    /// <summary>
    /// Stops the listener and its retries; the port is closed before this method returns.
    /// </summary>
    public void Stop()
    {
        lock (this._gate)
        {
            if (this._stopped)
            {
                return;
            }

            this._stopped = true;
            this._stop.Cancel();
            this._listener?.Stop();
            if (this._listener is not null)
            {
                this.SetState(EndpointBindState.Stopped, null);
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.Stop();
        this._stop.Dispose();
    }

    /// <summary>
    /// Tries one bind (under the lock).
    /// </summary>
    /// <returns><c>true</c> when the listener is bound.</returns>
    private bool TryBind()
    {
        try
        {
            this._listener!.Start(this._backlog);
            var recovered = Volatile.Read(ref this._attempts) > 0;
            Volatile.Write(ref this._attempts, 0);
            Interlocked.Exchange(ref this._boundTicks, DateTime.UtcNow.Ticks);
            this.SetState(EndpointBindState.Bound, null);
            if (recovered)
            {
                this._logger.LogWarning("Web bridge listener bound again, port {Port} (127.0.0.1 only); web players can connect to port {PrimaryPort} again.", this.BridgePort, this.PrimaryPort);
            }
            else
            {
                this._logger.LogInformation("Web bridge listener started, port {Port} (127.0.0.1 only)", this.BridgePort);
            }

            return true;
        }
        catch (Exception ex)
        {
            var attempts = Interlocked.Increment(ref this._attempts);
            this.SetState(EndpointBindState.Retrying, $"bind 127.0.0.1:{this.BridgePort} failed: {ex.Message}");
            if (attempts == 1)
            {
                this._logger.LogError(ex, "The web bridge listener on port {Port} could not start; web players can't connect to port {PrimaryPort} until it is bound. Retrying every {Delay} s at most.", this.BridgePort, this.PrimaryPort, MaximumRetryDelay.TotalSeconds);
            }
            else if (attempts % 60 == 0)
            {
                this._logger.LogError("The web bridge listener on port {Port} still can't bind after {Attempts} tries: {Reason}", this.BridgePort, attempts, ex.Message);
            }

            return false;
        }
    }

    private async Task WatchAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var failures = Volatile.Read(ref this._attempts);
                await Task.Delay(failures > 0 ? RetryDelay(failures) : CheckInterval, token).ConfigureAwait(false);
                lock (this._gate)
                {
                    if (this._stopped)
                    {
                        return;
                    }

                    if (this._listener!.IsBound)
                    {
                        continue;
                    }

                    if (this.State == EndpointBindState.Bound)
                    {
                        this._logger.LogError("The web bridge listener on port {Port} closed by itself; binding it again.", this.BridgePort);
                    }

                    this.TryBind();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // stopped.
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "The watch of the web bridge listener on port {Port} ended unexpectedly.", this.BridgePort);
        }
    }

    private void SetState(EndpointBindState state, string? error)
    {
        this._error = error;
        Volatile.Write(ref this._state, (int)state);
    }
}
