// <copyright file="RemoteConnectServerStateObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// An <see cref="IGameServerStateObserver"/> that publishes game server registrations, periodic heartbeats,
/// and unregistrations to a loopback shared host over HTTP using <c>X-HNMO-Host-Token</c>.
/// </summary>
public sealed class RemoteConnectServerStateObserver : IGameServerStateObserver, IAsyncDisposable, IDisposable
{
    /// <summary>
    /// The HTTP header used to authenticate requests to the shared host.
    /// </summary>
    public const string HostTokenHeaderName = "X-HNMO-Host-Token";

    /// <summary>
    /// The default per-request HTTP timeout.
    /// </summary>
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The maximum allowed per-request HTTP timeout.
    /// </summary>
    public static readonly TimeSpan MaxRequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The default background heartbeat interval.
    /// </summary>
    public static readonly TimeSpan DefaultHeartbeatInterval = TimeSpan.FromSeconds(10);

    private const string RegisterPath = "internal/connect-server/register";
    private const string HeartbeatPath = "internal/connect-server/heartbeat";
    private const string UnregisterPath = "internal/connect-server/unregister";

    private readonly HttpClient _httpClient;
    private readonly string _hostToken;
    private readonly string? _realm;
    private readonly string? _clientKey;
    private readonly ILogger _logger;
    private readonly TimeSpan _requestTimeout;
    private readonly TimeSpan _heartbeatInterval;
    private readonly ConcurrentDictionary<ushort, RegisteredServerState> _servers = new();
    private readonly Channel<ObserverCommand> _commands = Channel.CreateUnbounded<ObserverCommand>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _lifecycleCts = new();
    private readonly Task _commandWorker;
    private readonly Task _heartbeatWorker;
    private int _disposed;
    private long _nextGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="RemoteConnectServerStateObserver"/> class.
    /// </summary>
    /// <param name="sharedHostBaseUri">The loopback HTTP/HTTPS base URI of the shared host.</param>
    /// <param name="hostToken">The shared host setup token sent in <see cref="HostTokenHeaderName"/>.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="httpMessageHandler">Optional HTTP message handler (primarily for testing).</param>
    /// <param name="requestTimeout">Optional bounded per-request timeout (defaults to 5 seconds, capped at 30 seconds).</param>
    /// <param name="heartbeatInterval">Optional heartbeat interval (defaults to 10 seconds).</param>
    /// <param name="realm">Optional originating realm key sent with register, heartbeat, and unregister payloads.</param>
    /// <param name="clientKey">Optional normalized client definition key sent with register, heartbeat, and unregister payloads.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="sharedHostBaseUri"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="sharedHostBaseUri"/> is not a loopback HTTP(S) URI, <paramref name="hostToken"/> is empty, or intervals are out of range.</exception>
    public RemoteConnectServerStateObserver(
        Uri sharedHostBaseUri,
        string hostToken,
        ILogger<RemoteConnectServerStateObserver>? logger = null,
        HttpMessageHandler? httpMessageHandler = null,
        TimeSpan? requestTimeout = null,
        TimeSpan? heartbeatInterval = null,
        string? realm = null,
        string? clientKey = null)
    {
        ArgumentNullException.ThrowIfNull(sharedHostBaseUri);
        if (!sharedHostBaseUri.IsAbsoluteUri
            || (sharedHostBaseUri.Scheme != Uri.UriSchemeHttp && sharedHostBaseUri.Scheme != Uri.UriSchemeHttps)
            || !sharedHostBaseUri.IsLoopback)
        {
            throw new ArgumentException("Shared host URI must be an absolute loopback http:// or https:// URI.", nameof(sharedHostBaseUri));
        }

        if (string.IsNullOrWhiteSpace(hostToken))
        {
            throw new ArgumentException("Host token must not be null or whitespace.", nameof(hostToken));
        }

        var timeout = requestTimeout ?? DefaultRequestTimeout;
        if (timeout <= TimeSpan.Zero || timeout > MaxRequestTimeout)
        {
            throw new ArgumentException($"Request timeout must be between 0 and {MaxRequestTimeout.TotalSeconds} seconds.", nameof(requestTimeout));
        }

        var interval = heartbeatInterval ?? DefaultHeartbeatInterval;
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentException("Heartbeat interval must be greater than zero.", nameof(heartbeatInterval));
        }

        this._hostToken = hostToken;
        this._realm = string.IsNullOrWhiteSpace(realm) ? null : ConnectServerClientKeys.Normalize(realm);
        this._clientKey = string.IsNullOrWhiteSpace(clientKey) ? null : ConnectServerClientKeys.Normalize(clientKey);
        this._logger = logger ?? NullLogger<RemoteConnectServerStateObserver>.Instance;
        this._requestTimeout = timeout;
        this._heartbeatInterval = interval;

        var normalizedBase = sharedHostBaseUri.AbsoluteUri.EndsWith('/')
            ? sharedHostBaseUri
            : new Uri(sharedHostBaseUri.AbsoluteUri + "/");
        this._httpClient = httpMessageHandler is not null
            ? new HttpClient(httpMessageHandler, disposeHandler: false)
            : new HttpClient();
        this._httpClient.BaseAddress = normalizedBase;
        this._httpClient.Timeout = Timeout.InfiniteTimeSpan;

        this._commandWorker = Task.Run(() => this.ProcessCommandsAsync(this._lifecycleCts.Token));
        this._heartbeatWorker = Task.Run(() => this.RunHeartbeatLoopAsync(this._lifecycleCts.Token));
    }

    /// <inheritdoc />
    public void RegisterGameServer(ServerInfo gameServer, IPEndPoint publicEndPoint)
    {
        ArgumentNullException.ThrowIfNull(gameServer);
        ArgumentNullException.ThrowIfNull(publicEndPoint);

        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        var humanConnections = gameServer.HumanConnections ?? gameServer.CurrentConnections;
        var request = new ConnectServerRegisterRequest(
            gameServer.Id,
            gameServer.Description,
            gameServer.CurrentConnections,
            gameServer.MaximumConnections,
            publicEndPoint.Address.ToString(),
            publicEndPoint.Port,
            this._realm,
            this._clientKey,
            humanConnections);
        var generation = Interlocked.Increment(ref this._nextGeneration);
        this._servers[gameServer.Id] = new RegisteredServerState(
            gameServer.Id,
            gameServer.CurrentConnections,
            humanConnections,
            gameServer.MaximumConnections,
            request,
            NeedsRegistration: true,
            Generation: generation);
        this._commands.Writer.TryWrite(ObserverCommand.ForRegister(request, generation));
    }

    /// <inheritdoc />
    public void UnregisterGameServer(ushort gameServerId)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        this._servers.TryRemove(gameServerId, out _);
        this._commands.Writer.TryWrite(ObserverCommand.ForUnregister(new ConnectServerUnregisterRequest(gameServerId, this._realm, this._clientKey)));
    }

    /// <inheritdoc />
    public void CurrentConnectionsChanged(ushort serverId, int currentConnections)
        => this.CurrentConnectionsChanged(serverId, currentConnections, currentConnections);

    /// <inheritdoc />
    public void CurrentConnectionsChanged(ushort serverId, int currentConnections, int humanConnections)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        while (this._servers.TryGetValue(serverId, out var existing))
        {
            var updated = existing with
            {
                CurrentConnections = currentConnections,
                HumanConnections = humanConnections,
            };
            if (this._servers.TryUpdate(serverId, updated, existing))
            {
                this._commands.Writer.TryWrite(ObserverCommand.ForHeartbeat(
                    new ConnectServerHeartbeatRequest(serverId, currentConnections, updated.MaximumConnections, this._realm, this._clientKey, humanConnections),
                    existing.Generation));
                return;
            }
        }
    }

    /// <summary>
    /// Immediately sends a heartbeat for all currently registered servers.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task SendHeartbeatsAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!this._commands.Writer.TryWrite(ObserverCommand.ForHeartbeatSweep(completion)))
        {
            return;
        }

        await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task SendHeartbeatsCoreAsync(CancellationToken cancellationToken)
    {
        foreach (var state in this._servers.Values)
        {
            if (state.NeedsRegistration)
            {
                await this.SendRegisterAsync(
                    state.RegisterRequest with
                    {
                        CurrentConnections = state.CurrentConnections,
                        MaximumConnections = state.MaximumConnections,
                        HumanConnections = state.HumanConnections,
                    },
                    state.Generation,
                    cancellationToken).ConfigureAwait(false);
                continue;
            }

            await this.SendHeartbeatAsync(
                new ConnectServerHeartbeatRequest(state.ServerId, state.CurrentConnections, state.MaximumConnections, this._realm, this._clientKey, state.HumanConnections),
                state.Generation,
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Stops the background loops, drains queued commands, and unregisters any remaining game servers.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the shutdown operation.</returns>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._commands.Writer.TryComplete();

        try
        {
            await this._commandWorker.WaitAsync(this._requestTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
        }

        await this._lifecycleCts.CancelAsync().ConfigureAwait(false);

        try
        {
            await this._heartbeatWorker.WaitAsync(this._requestTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
        }

        var remainingIds = this._servers.Keys.ToArray();
        this._servers.Clear();
        foreach (var serverId in remainingIds)
        {
            await this.PostJsonAsync(UnregisterPath, new ConnectServerUnregisterRequest(serverId, this._realm, this._clientKey), cancellationToken).ConfigureAwait(false);
        }

        this._httpClient.Dispose();
        this._lifecycleCts.Dispose();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await this.StopAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    private async Task ProcessCommandsAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await this._commands.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (this._commands.Reader.TryRead(out var command))
                {
                    await this.ExecuteCommandAsync(command, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Complete any queued HeartbeatSweep waiters so callers do not hang on shutdown.
            while (this._commands.Reader.TryRead(out var pending))
            {
                pending.Completion?.TrySetResult();
            }
        }
    }

    private async Task ExecuteCommandAsync(ObserverCommand command, CancellationToken cancellationToken)
    {
        switch (command.Kind)
        {
            case CommandKind.Register:
                await this.SendRegisterAsync(command.Register!, command.Generation, cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.Heartbeat:
                await this.SendHeartbeatAsync(command.Heartbeat!, command.Generation, cancellationToken).ConfigureAwait(false);
                break;
            case CommandKind.HeartbeatSweep:
                try
                {
                    await this.SendHeartbeatsCoreAsync(cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    command.Completion?.TrySetResult();
                }

                break;
            case CommandKind.Unregister:
                await this.PostJsonAsync(UnregisterPath, command.Unregister!, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private async Task SendRegisterAsync(ConnectServerRegisterRequest request, long generation, CancellationToken cancellationToken)
    {
        if (!this._servers.TryGetValue(request.ServerId, out var before) || before.Generation != generation)
        {
            return;
        }

        var status = await this.PostJsonAsync(RegisterPath, request, cancellationToken).ConfigureAwait(false);
        var succeeded = status is { } code && (int)code >= 200 && (int)code < 300;
        while (this._servers.TryGetValue(request.ServerId, out var current) && current.Generation == generation)
        {
            if (this._servers.TryUpdate(request.ServerId, current with { NeedsRegistration = !succeeded }, current))
            {
                break;
            }
        }
    }

    private async Task SendHeartbeatAsync(ConnectServerHeartbeatRequest request, long generation, CancellationToken cancellationToken)
    {
        if (!this._servers.TryGetValue(request.ServerId, out var current) || current.Generation != generation)
        {
            return;
        }

        if (current.NeedsRegistration)
        {
            await this.SendRegisterAsync(
                current.RegisterRequest with
                {
                    CurrentConnections = request.CurrentConnections,
                    MaximumConnections = request.MaximumConnections ?? current.MaximumConnections,
                    HumanConnections = request.HumanConnections ?? current.HumanConnections,
                },
                generation,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        var status = await this.PostJsonAsync(HeartbeatPath, request, cancellationToken).ConfigureAwait(false);
        if (status == HttpStatusCode.NotFound)
        {
            RegisteredServerState? missing = null;
            while (this._servers.TryGetValue(request.ServerId, out var candidate) && candidate.Generation == generation)
            {
                if (this._servers.TryUpdate(request.ServerId, candidate with { NeedsRegistration = true }, candidate))
                {
                    missing = candidate;
                    break;
                }
            }

            if (missing is not null)
            {
                await this.SendRegisterAsync(
                    missing.RegisterRequest with
                    {
                        CurrentConnections = missing.CurrentConnections,
                        MaximumConnections = missing.MaximumConnections,
                        HumanConnections = missing.HumanConnections,
                    },
                    generation,
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task RunHeartbeatLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(this._heartbeatInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await this.SendHeartbeatsAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<HttpStatusCode?> PostJsonAsync<TPayload>(string relativePath, TPayload payload, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(this._requestTimeout);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, relativePath)
            {
                Content = JsonContent.Create(payload),
            };
            request.Headers.TryAddWithoutValidation(HostTokenHeaderName, this._hostToken);

            using var response = await this._httpClient.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                this._logger.LogWarning(
                    "Shared host call {Path} returned HTTP {StatusCode}.",
                    relativePath,
                    (int)response.StatusCode);
            }

            return response.StatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                this._logger.LogWarning(ex, "Shared host call {Path} failed.", relativePath);
            }

            return null;
        }
    }

    private enum CommandKind
    {
        Register,
        Heartbeat,
        HeartbeatSweep,
        Unregister,
    }

    private sealed record RegisteredServerState(
        ushort ServerId,
        int CurrentConnections,
        int HumanConnections,
        int MaximumConnections,
        ConnectServerRegisterRequest RegisterRequest,
        bool NeedsRegistration,
        long Generation);

    private sealed record ObserverCommand(
        CommandKind Kind,
        ConnectServerRegisterRequest? Register = null,
        ConnectServerHeartbeatRequest? Heartbeat = null,
        ConnectServerUnregisterRequest? Unregister = null,
        long Generation = 0,
        TaskCompletionSource? Completion = null)
    {
        public static ObserverCommand ForRegister(ConnectServerRegisterRequest request, long generation)
            => new(CommandKind.Register, Register: request, Generation: generation);

        public static ObserverCommand ForHeartbeat(ConnectServerHeartbeatRequest request, long generation)
            => new(CommandKind.Heartbeat, Heartbeat: request, Generation: generation);

        public static ObserverCommand ForHeartbeatSweep(TaskCompletionSource completion)
            => new(CommandKind.HeartbeatSweep, Completion: completion);

        public static ObserverCommand ForUnregister(ConnectServerUnregisterRequest request)
            => new(CommandKind.Unregister, Unregister: request);
    }
}
