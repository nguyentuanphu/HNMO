// Web readiness per Realm (bridge readiness audit, findings 1, 2 and 5). /health only says this web server runs; a
// Realm is "ready" for web players when the way a browser takes really works through /relay, with deadlines and
// without any account:
//   1. the Realm's (web) connect server through /relay: its hello, then the server list;
//   2. for each listed game server, its ConnectionInfo (host and port as advertised) on a new connect server connection;
//   3. each advertised game server through /relay in the encrypted mode the web client uses: its greeting
//      (GameServerEntered, C1 F1 00);
//   4. the chat server: no greeting to wait for, so the state of its bridge listener in the Realm's endpoint snapshot.
// Failing endpoints are named (role, port, bridge port, the step and the reason, with the snapshot's bind error when
// there is one). The launcher's "ready", /api/control/status, /api/readiness and /data/seasons.json (no connect port
// for a Realm that isn't ready) use the result.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;

/// <summary>A packet channel to a game endpoint (through /relay in production, a plain socket in tests).</summary>
internal interface IRelayChannel : IAsyncDisposable
{
    Task SendAsync(byte[] packet, CancellationToken cancellationToken);

    /// <summary>Receives the next whole packet; <c>null</c> when the other side closed.</summary>
    Task<byte[]?> ReceiveAsync(CancellationToken cancellationToken);
}

/// <summary>Opens <see cref="IRelayChannel"/>s.</summary>
internal interface IRelayChannelFactory
{
    Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken);
}

/// <summary>Opens channels through this web server's own /relay, as a browser does.</summary>
internal sealed class WebSocketRelayChannelFactory(Func<Uri> relayBase) : IRelayChannelFactory
{
    public async Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken)
    {
        var socket = new ClientWebSocket();
        try
        {
            var uri = new Uri(relayBase(), $"relay?host={Uri.EscapeDataString(host)}&port={port}&encrypted={(encrypted ? 1 : 0)}");
            await socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
            return new Channel(socket);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private sealed class Channel(ClientWebSocket socket) : IRelayChannel
    {
        public Task SendAsync(byte[] packet, CancellationToken cancellationToken) =>
            socket.SendAsync(packet, WebSocketMessageType.Binary, true, cancellationToken);

        public async Task<byte[]?> ReceiveAsync(CancellationToken cancellationToken)
        {
            var buffer = new byte[0x10000];
            var length = 0;
            while (true)
            {
                var result = await socket.ReceiveAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    var reason = socket.CloseStatusDescription;
                    throw new RelayClosedException(socket.CloseStatus, reason);
                }

                length += result.Count;
                if (result.EndOfMessage)
                {
                    return buffer[..length];
                }

                if (length >= buffer.Length)
                {
                    throw new InvalidOperationException("packet too large");
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (socket.State == WebSocketState.Open)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "probe done", timeout.Token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
                // gone already.
            }

            socket.Dispose();
        }
    }
}

/// <summary>The relay closed the WebSocket (e.g. EndpointUnavailable: it couldn't dial the game endpoint).</summary>
internal sealed class RelayClosedException(WebSocketCloseStatus? status, string? reason)
    : Exception($"the relay closed the connection ({status}{(string.IsNullOrEmpty(reason) ? string.Empty : ": " + reason)})");

/// <summary>The check of one endpoint.</summary>
internal sealed record EndpointCheck(
    string Role,
    int? ServerId,
    string Host,
    int Port,
    int? BridgePort,
    string Step,
    bool Ok,
    string? Error,
    long Milliseconds);

/// <summary>The web readiness of one Realm.</summary>
internal sealed record RealmReadinessState(
    string Realm,
    string State,
    bool Enabled,
    bool WebReady,
    bool? DesktopReady,
    int ConnectServerPort,
    DateTime? CheckedUtc,
    DateTime? ReadySinceUtc,
    string? Reason,
    IReadOnlyList<EndpointCheck> Checks,
    IReadOnlyList<RealmEndpointInfo> Endpoints,
    int? ProcessId,
    DateTime? ProcessStartedUtc,
    int? ServerBridgePortOffset,
    string? ServerBridgePortOffsetError)
{
    /// <summary>Gets the players' ports which another program holds. The server goes on trying to open them.</summary>
    public IReadOnlyList<int> ClosedPorts => this.Endpoints
        .Where(e => e.PrimaryState is not "Bound" && e.PrimaryError is not null)
        .Select(e => e.PrimaryPort)
        .Distinct()
        .Order()
        .ToList();

    /// <summary>Says for the host which ports are closed.</summary>
    /// <param name="ports">The closed ports.</param>
    /// <returns>The text in English and Vietnamese; <c>null</c> when none is closed.</returns>
    public static (string En, string Vi)? DescribeClosedPorts(IReadOnlyList<int> ports)
    {
        var list = string.Join(", ", ports);
        return ports.Count switch
        {
            0 => null,
            1 => ($"Port {list} is closed: another program uses it. HNMO keeps trying until it opens.",
                $"Cổng {list} đang đóng: chương trình khác đang dùng cổng này. HNMO tiếp tục thử cho đến khi mở được."),
            _ => ($"Ports {list} are closed: another program uses them. HNMO keeps trying until they open.",
                $"Các cổng {list} đang đóng: chương trình khác đang dùng các cổng này. HNMO tiếp tục thử cho đến khi mở được."),
        };
    }
}

internal static class ReadinessStates
{
    public const string Ready = "ready";
    public const string Starting = "starting";
    public const string Unready = "unready";
    public const string Degraded = "degraded";
    public const string Off = "off";
}

internal sealed class RealmReadiness
{
    /// <summary>The deadline of one step of a probe (open, a packet).</summary>
    public static TimeSpan StepDeadline { get; set; } = TimeSpan.FromSeconds(5);

    private readonly IRelayChannelFactory _channels;
    private readonly RealmEndpointCatalog _catalog;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, RealmReadinessState> _states = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _probeLock = new(1, 1);
    private int _relayOffset;
    private string? _relayOffsetError;

    public RealmReadiness(IRelayChannelFactory channels, RealmEndpointCatalog catalog, ILogger logger, HNMO.Network.ProxyHeader.OffsetSetting relayOffset)
    {
        this._channels = channels;
        this._catalog = catalog;
        this._logger = logger;
        this._relayOffset = relayOffset.Offset;
        this._relayOffsetError = relayOffset.Error;
    }

    /// <summary>Gets the time of the last completed round of probes.</summary>
    public DateTime? LastRoundUtc { get; private set; }

    /// <summary>The state of a Realm; "starting" until its first probe.</summary>
    public RealmReadinessState Get(string realm)
    {
        if (this._states.TryGetValue(realm, out var state))
        {
            return state;
        }

        var source = this._catalog.Sources.FirstOrDefault(s => s.Realm == realm);
        var enabled = source?.Enabled ?? false;
        return new RealmReadinessState(realm, enabled ? ReadinessStates.Starting : ReadinessStates.Off, enabled, false, null, source?.ConnectServerPort ?? 0, null, null, enabled ? "not checked yet" : "not enabled", [], [], null, null, null, null);
    }

    /// <summary>All Realms' states.</summary>
    public IReadOnlyList<RealmReadinessState> All() => this._catalog.Sources.Select(s => this.Get(s.Realm)).ToList();

    /// <summary>Whether a Realm may be offered to web players now.</summary>
    public bool IsWebReady(string realm) => this.Get(realm).WebReady;

    /// <summary>Gets the live <c>ChatServer</c> port reported in a Realm's endpoint snapshot or readiness state.</summary>
    internal int? GetChatServerPort(string realmKey)
    {
        if (string.IsNullOrWhiteSpace(realmKey))
        {
            return null;
        }

        var endpoints = this._catalog.Get(realmKey)?.Endpoints;
        if (endpoints is null || endpoints.Count == 0)
        {
            endpoints = this.Get(realmKey).Endpoints;
        }

        foreach (var endpoint in endpoints)
        {
            if (!string.Equals(endpoint.Role, "ChatServer", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.Equals(endpoint.PrimaryState, "Bound", StringComparison.Ordinal))
            {
                continue;
            }

            var port = endpoint.AdvertisedPort > 0 ? endpoint.AdvertisedPort : endpoint.PrimaryPort;
            if (port is >= 1 and <= 65535)
            {
                return port;
            }
        }

        return null;
    }

    /// <summary>Forgets a Realm's state (it is being stopped or started again): it isn't offered until a new probe passes.</summary>
    public void Reset(string realm, string reason)
    {
        var current = this.Get(realm);

        // What the program told about its ports before doesn't count any more.
        this._catalog.Remove(realm);
        this._states[realm] = current with { Endpoints = [], State = ReadinessStates.Starting, WebReady = false, ReadySinceUtc = null, Reason = reason, CheckedUtc = DateTime.UtcNow };
    }

    /// <summary>Probes every enabled Realm once (one round at a time).</summary>
    public async Task ProbeAllAsync(CancellationToken cancellationToken)
    {
        await this._probeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await this._catalog.RefreshAsync(cancellationToken).ConfigureAwait(false);
            foreach (var source in this._catalog.Sources)
            {
                if (!source.Enabled)
                {
                    this._states[source.Realm] = new RealmReadinessState(source.Realm, ReadinessStates.Off, false, false, null, source.ConnectServerPort, DateTime.UtcNow, null, "not enabled", [], [], null, null, null, null);
                    continue;
                }

                var state = await this.ProbeAsync(source, cancellationToken).ConfigureAwait(false);
                this.Store(state);
            }

            this.LastRoundUtc = DateTime.UtcNow;
        }
        finally
        {
            this._probeLock.Release();
        }
    }

    /// <summary>Probes one Realm (without storing the result).</summary>
    public async Task<RealmReadinessState> ProbeAsync(RealmSource source, CancellationToken cancellationToken)
    {
        var checks = new List<EndpointCheck>();
        var snapshot = this._catalog.Get(source.Realm);
        var endpoints = snapshot?.Endpoints ?? [];
        RealmEndpointInfo? EndpointOn(int advertised) => endpoints.FirstOrDefault(e => e.AdvertisedPort == advertised)
                                                         ?? this._catalog.FindOnSharedHost(advertised);
        int? BridgeOf(int advertised) => EndpointOn(advertised)?.BridgePort
                                        ?? HNMO.Network.ProxyHeader.BridgePortFor(advertised, this._relayOffset);
        string? BindErrorOf(int advertised) => EndpointOn(advertised) is { BridgeState: not "Bound" and not "Off" } e
            ? $"bridge {e.BridgeState}: {e.BridgeError}"
            : null;

        var serverIds = new List<int>();
        var watch = Stopwatch.StartNew();
        try
        {
            await using var connect = await this.OpenAsync(source.ConnectServerPort, false, cancellationToken).ConfigureAwait(false);
            await ExpectAsync(connect, p => p.Length >= 4 && p[0] == 0xC1 && p[2] == 0x00 && p[3] == 0x01, cancellationToken).ConfigureAwait(false);
            await connect.SendAsync([0xC1, 0x04, 0xF4, 0x06], cancellationToken).ConfigureAwait(false);
            var list = await ExpectAsync(connect, p => p.Length >= 7 && p[0] == 0xC2 && p[3] == 0xF4 && p[4] == 0x06, cancellationToken).ConfigureAwait(false);
            var count = (list[5] << 8) | list[6];
            for (var i = 0; i < count && 7 + (i * 4) + 1 < list.Length; i++)
            {
                serverIds.Add(list[7 + (i * 4)] | (list[8 + (i * 4)] << 8));
            }

            checks.Add(new EndpointCheck("ConnectServer", null, "127.0.0.1", source.ConnectServerPort, BridgeOf(source.ConnectServerPort), "server-list", serverIds.Count > 0, serverIds.Count > 0 ? null : "the server list is empty", watch.ElapsedMilliseconds));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            checks.Add(new EndpointCheck("ConnectServer", null, "127.0.0.1", source.ConnectServerPort, BridgeOf(source.ConnectServerPort), "hello/server-list", false, Join(Describe(ex), BindErrorOf(source.ConnectServerPort)), watch.ElapsedMilliseconds));
        }

        foreach (var serverId in serverIds)
        {
            watch.Restart();
            string host;
            int port;
            try
            {
                await using var connect = await this.OpenAsync(source.ConnectServerPort, false, cancellationToken).ConfigureAwait(false);
                await ExpectAsync(connect, p => p.Length >= 4 && p[0] == 0xC1 && p[2] == 0x00 && p[3] == 0x01, cancellationToken).ConfigureAwait(false);
                await connect.SendAsync([0xC1, 0x06, 0xF4, 0x03, (byte)serverId, (byte)(serverId >> 8)], cancellationToken).ConfigureAwait(false);
                var info = await ExpectAsync(connect, p => p.Length >= 22 && p[0] == 0xC1 && p[2] == 0xF4 && p[3] == 0x03, cancellationToken).ConfigureAwait(false);
                host = System.Text.Encoding.ASCII.GetString(info, 4, 16).TrimEnd('\0');
                port = info[20] | (info[21] << 8);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                checks.Add(new EndpointCheck("GameServer", serverId, "?", 0, null, "connection-info", false, Describe(ex), watch.ElapsedMilliseconds));
                continue;
            }

            watch.Restart();
            try
            {
                await using var game = await this.OpenAsync(host, port, true, cancellationToken).ConfigureAwait(false);
                await ExpectAsync(game, p => p.Length >= 4 && p[0] == 0xC1 && p[2] == 0xF1 && p[3] == 0x00, cancellationToken).ConfigureAwait(false);
                checks.Add(new EndpointCheck("GameServer", serverId, host, port, BridgeOf(port), "greeting", true, null, watch.ElapsedMilliseconds));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                checks.Add(new EndpointCheck("GameServer", serverId, host, port, BridgeOf(port), "greeting", false, Join(Describe(ex), BindErrorOf(port)), watch.ElapsedMilliseconds));
            }
        }

        foreach (var chat in endpoints.Where(e => string.Equals(e.Role, "ChatServer", StringComparison.OrdinalIgnoreCase)))
        {
            var primaryOk = string.Equals(chat.PrimaryState, "Bound", StringComparison.Ordinal);
            var bridgeOk = chat.BridgeState is "Bound" or "Off";
            var ok = primaryOk && bridgeOk;
            var step = primaryOk ? "bridge-bind" : "primary-bind";
            var primaryError = chat.PrimaryError ?? chat.BridgeError;
            var error = ok
                ? null
                : !primaryOk
                    ? string.IsNullOrWhiteSpace(primaryError)
                        ? $"primary {chat.PrimaryState ?? "unknown"}"
                        : $"primary {chat.PrimaryState ?? "unknown"}: {primaryError}"
                    : $"bridge {chat.BridgeState}: {chat.BridgeError}";
            checks.Add(new EndpointCheck("ChatServer", null, "127.0.0.1", chat.AdvertisedPort, chat.BridgePort, step, ok, error, 0));
        }

        var webReady = checks.Count > 0 && checks.All(c => c.Ok) && serverIds.Count > 0;
        bool? desktopReady = snapshot is null
            ? null
            : snapshot.Endpoints.Count > 0
              && snapshot.Endpoints.Any(e => string.Equals(e.Role, "ChatServer", StringComparison.OrdinalIgnoreCase))
              && snapshot.Endpoints.All(e => e.PrimaryState == "Bound");
        var previous = this._states.TryGetValue(source.Realm, out var before) ? before : null;
        var sameStart = previous?.ProcessStartedUtc == snapshot?.ProcessStartedUtc;
        var wasReady = sameStart && previous?.ReadySinceUtc is not null;
        var failing = checks.FirstOrDefault(c => !c.Ok);
        var reason = webReady
            ? null
            : this._relayOffsetError ?? snapshot?.BridgePortOffsetError
              ?? (failing is null ? "no check ran" : $"{failing.Role}{(failing.ServerId is { } id ? " " + id : string.Empty)} port {failing.Port} (bridge {failing.BridgePort?.ToString() ?? "-"}), {failing.Step}: {failing.Error}");
        var offsetMismatch = snapshot is not null && snapshot.BridgePortOffsetError is null && this._relayOffsetError is null && snapshot.BridgePortOffset != this._relayOffset
            ? $"the server's {HNMO.Network.ProxyHeader.BridgePortOffsetVariable} is {snapshot.BridgePortOffset}, the relay's {this._relayOffset}"
            : null;
        if (offsetMismatch is not null)
        {
            reason = reason is null ? offsetMismatch : reason + "; " + offsetMismatch;
        }

        var stateName = webReady ? ReadinessStates.Ready : wasReady ? ReadinessStates.Degraded : ReadinessStates.Unready;
        return new RealmReadinessState(
            source.Realm,
            stateName,
            true,
            webReady,
            desktopReady,
            source.ConnectServerPort,
            DateTime.UtcNow,
            webReady ? (wasReady ? previous!.ReadySinceUtc : DateTime.UtcNow) : null,
            reason,
            checks,
            endpoints,
            snapshot?.ProcessId,
            snapshot?.ProcessStartedUtc,
            snapshot?.BridgePortOffset,
            snapshot?.BridgePortOffsetError);
    }

    /// <summary>Waits until a Realm is web ready or the deadline passes, probing it meanwhile.</summary>
    public async Task<RealmReadinessState> WaitReadyAsync(string realm, TimeSpan deadline, CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow + deadline;
        while (true)
        {
            await this.ProbeAllAsync(cancellationToken).ConfigureAwait(false);
            var state = this.Get(realm);
            if (state.WebReady || DateTime.UtcNow >= until)
            {
                return state;
            }

            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Waits until all of the Realms are web ready without a closed port, or the deadline passes.</summary>
    /// <param name="realms">The Realms.</param>
    /// <param name="deadline">How long to wait at most.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Their states in the same order.</returns>
    public async Task<IReadOnlyList<RealmReadinessState>> WaitAllAsync(IReadOnlyList<string> realms, TimeSpan deadline, CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow + deadline;
        while (true)
        {
            await this.ProbeAllAsync(cancellationToken).ConfigureAwait(false);
            var states = realms.Select(this.Get).ToList();
            if (states.All(s => s.WebReady && s.ClosedPorts.Count == 0) || DateTime.UtcNow >= until)
            {
                return states;
            }

            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
        }
    }

    internal void Store(RealmReadinessState state)
    {
        var previous = this._states.TryGetValue(state.Realm, out var before) ? before : null;
        this._states[state.Realm] = state;
        if (previous?.WebReady != state.WebReady || previous?.State != state.State)
        {
            if (state.WebReady)
            {
                this._logger.LogInformation("Web readiness {Realm}: ready ({Checks} endpoints checked through /relay).", state.Realm, state.Checks.Count);
            }
            else
            {
                this._logger.LogWarning("Web readiness {Realm}: {State}: {Reason}", state.Realm, state.State, state.Reason);
            }
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        OperationCanceledException => $"no answer within {StepDeadline.TotalSeconds:0} s",
        WebSocketException ws => $"relay: {ws.Message}",
        _ => ex.Message,
    };

    private static string Join(string first, string? second) => second is null ? first : $"{first} ({second})";

    private static async Task<byte[]> ExpectAsync(IRelayChannel channel, Func<byte[], bool> match, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(StepDeadline);
        while (true)
        {
            var packet = await channel.ReceiveAsync(timeout.Token).ConfigureAwait(false)
                ?? throw new InvalidOperationException("closed by the server");
            if (match(packet))
            {
                return packet;
            }
        }
    }

    private Task<IRelayChannel> OpenAsync(int port, bool encrypted, CancellationToken cancellationToken) =>
        this.OpenAsync("127.0.0.1", port, encrypted, cancellationToken);

    private async Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(StepDeadline);
        return await this._channels.OpenAsync(host, port, encrypted, timeout.Token).ConfigureAwait(false);
    }
}

/// <summary>Probes the Realms in the background: every 15 s while all are ready, every 3 s otherwise.</summary>
internal sealed class RealmReadinessService(RealmReadiness readiness, ILogger<RealmReadinessService> logger) : BackgroundService
{
    public static TimeSpan ReadyInterval { get; set; } = TimeSpan.FromSeconds(15);

    public static TimeSpan UnreadyInterval { get; set; } = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the web server start listening first: the probes go through its own /relay.
        await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken).ConfigureAwait(false);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await readiness.ProbeAllAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "A round of web readiness probes failed.");
            }

            var allReady = readiness.All().All(s => !s.Enabled || s.WebReady);
            await Task.Delay(allReady ? ReadyInterval : UnreadyInterval, stoppingToken).ConfigureAwait(false);
        }
    }
}
