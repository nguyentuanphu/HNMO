// <copyright file="WssRelayForwarder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;

/// <summary>A single player-facing loopback TCP port managed by <see cref="WssRelayForwarder"/>.</summary>
/// <param name="Realm">Realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
/// <param name="Role">Port role (<c>connect</c>, <c>game</c>, or <c>chat</c>).</param>
/// <param name="Port">Player TCP port number.</param>
public sealed record RelayPortPlan(string Realm, string Role, int Port);

/// <summary>Describes a loopback port conflict preventing binding of a relay forwarder listener.</summary>
/// <param name="Port">Conflicting port number.</param>
/// <param name="Role">Port role (<c>connect</c>, <c>game</c>, or <c>chat</c>).</param>
/// <param name="Realm">Realm key.</param>
/// <param name="MessageEn">English remediation message.</param>
/// <param name="MessageVi">Vietnamese remediation message.</param>
public sealed record RelayPortConflict(
    int Port,
    string Role,
    string Realm,
    string MessageEn,
    string MessageVi);

/// <summary>
/// Player-side loopback TCP-to-WSS (<c>/relay</c>) forwarder for desktop clients connecting to a
/// Cloudflare Tunnel server without open raw TCP game ports: reads enabled realm ports from
/// <c>/data/seasons.json</c>, binds local <c>127.0.0.1</c> listeners for connect/game/chat ports
/// across all enabled realms (never admin/DB/internal ports), opens one
/// <c>wss://&lt;domain&gt;/relay?host=127.0.0.1&amp;port=P&amp;encrypted=0</c> socket per TCP connection,
/// and re-frames raw MU TCP streams into whole <c>C1/C2/C3/C4</c> packets.
/// </summary>
public sealed class WssRelayForwarder : IAsyncDisposable, IDisposable
{
    private const int DefaultBaseConnectPort = 44406;
    private const int DefaultBaseChatPort = 45980;
    private const int MaxPacketSize = 0xFFFF;
    private const int PostgresDefaultPort = 5432;

    private readonly Func<Uri, CancellationToken, Task<WebSocket>> _webSocketFactory;
    private readonly int _maxConnectAttempts;
    private readonly List<TcpListener> _listeners = [];
    private readonly List<int> _boundPorts = [];
    private readonly List<RelayPortConflict> _conflicts = [];
    private readonly List<Task> _acceptTasks = [];
    private readonly ConcurrentDictionary<int, int> _portMap = new();
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Uri? _websiteBaseUri;
    private int _reconnectAttempts;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="WssRelayForwarder"/> class.
    /// </summary>
    /// <param name="webSocketFactory">Optional custom WebSocket factory (primarily for tests).</param>
    /// <param name="maxConnectAttempts">Maximum upstream <c>/relay</c> dial attempts per TCP session.</param>
    public WssRelayForwarder(
        Func<Uri, CancellationToken, Task<WebSocket>>? webSocketFactory = null,
        int maxConnectAttempts = 3)
    {
        this._webSocketFactory = webSocketFactory ?? CreateDefaultWebSocketAsync;
        this._maxConnectAttempts = Math.Clamp(maxConnectAttempts, 1, 5);
    }

    /// <summary>Gets the local loopback TCP ports currently bound by this forwarder.</summary>
    public IReadOnlyList<int> BoundPorts
    {
        get
        {
            lock (this._gate)
            {
                return [.. this._boundPorts];
            }
        }
    }

    /// <summary>Gets any port-in-use conflicts encountered while binding local listeners.</summary>
    public IReadOnlyList<RelayPortConflict> Conflicts
    {
        get
        {
            lock (this._gate)
            {
                return [.. this._conflicts];
            }
        }
    }

    /// <summary>Gets the count of transient upstream reconnect retries performed across sessions.</summary>
    public int ReconnectAttempts => Volatile.Read(ref this._reconnectAttempts);

    /// <summary>Gets the remote target port mapped to a local bound port (supports port 0 in tests).</summary>
    public int ResolveTargetPort(int localPort)
        => this._portMap.TryGetValue(localPort, out var remote) ? remote : localPort;

    /// <summary>Builds <c>wss://&lt;domain&gt;/relay?host=127.0.0.1&amp;port=P&amp;encrypted=0</c>.</summary>
    /// <param name="websiteBaseUri">Public HTTPS (or loopback HTTP) server base URI.</param>
    /// <param name="targetPort">Target game/connect/chat port on the host.</param>
    /// <returns>WebSocket URI pointing at the bridge relay.</returns>
    public static Uri BuildRelayUri(Uri websiteBaseUri, int targetPort)
    {
        ArgumentNullException.ThrowIfNull(websiteBaseUri);
        var scheme = string.Equals(websiteBaseUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            ? "ws"
            : "wss";
        var builder = new UriBuilder(websiteBaseUri)
        {
            Scheme = scheme,
            Port = websiteBaseUri.IsDefaultPort ? -1 : websiteBaseUri.Port,
            Path = "/relay",
            Query = $"host=127.0.0.1&port={targetPort.ToString(CultureInfo.InvariantCulture)}&encrypted=0",
        };
        return builder.Uri;
    }

    /// <summary>
    /// Validates that <paramref name="port"/> is a safe player-facing port and never an internal
    /// admin (<c>8095+</c>), database (<c>5432</c>), web/TLS (<c>80/443/8080/8443</c>), or privileged port.
    /// </summary>
    /// <param name="port">Candidate TCP port.</param>
    /// <returns><see langword="true"/> when permitted for loopback game/chat forwarding.</returns>
    public static bool IsAllowedPlayerPort(int port)
    {
        if (port is <= 1023 or > 65535)
        {
            return false;
        }

        if (port == PostgresDefaultPort
            || port == 8443
            || port is >= 8080 and <= 8099
            || port is >= 8180 and <= 8199
            || port is >= 8280 and <= 8299
            || port is >= 8380 and <= 8399)
        {
            return false;
        }

        // Refuse internal bridge ports (player port + 1000.. or outside standard connect/game/chat ranges)
        return port is (>= 44400 and <= 44999)
            or (>= 45900 and <= 46999)
            or (>= 55900 and <= 56399);
    }

    /// <summary>
    /// Parses <c>/data/seasons.json</c> and returns all player connect, game, and chat (<c>45980+offset</c>)
    /// ports for enabled realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>), strictly excluding admin/DB/internal ports.
    /// </summary>
    /// <param name="seasonsJson">Raw JSON text from <c>/data/seasons.json</c>.</param>
    /// <returns>Deduplicated ordered port plans.</returns>
    public static IReadOnlyList<RelayPortPlan> ParseSeasonsPorts(string seasonsJson)
    {
        if (string.IsNullOrWhiteSpace(seasonsJson))
        {
            return [];
        }

        using var doc = JsonDocument.Parse(seasonsJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var plans = new List<RelayPortPlan>();
        var seenPorts = new HashSet<int>();

        void AddSafe(string realm, string role, int port)
        {
            if (IsAllowedPlayerPort(port) && seenPorts.Add(port))
            {
                plans.Add(new RelayPortPlan(realm, role, port));
            }
        }

        var connectObj = root.TryGetProperty("connect", out var cEl) && cEl.ValueKind == JsonValueKind.Object
            ? cEl
            : default;

        foreach (var descriptor in HnmoSeasonInstance.AllSeasons)
        {
            var key = descriptor.Key;
            var offset = descriptor.PortOffset;

            var enabled = root.TryGetProperty(key, out var topBool) && topBool.ValueKind == JsonValueKind.True;
            if (root.TryGetProperty("realms", out var realmsObj)
                && realmsObj.ValueKind == JsonValueKind.Object
                && realmsObj.TryGetProperty(key, out var realmEntry)
                && realmEntry.ValueKind == JsonValueKind.Object)
            {
                if (realmEntry.TryGetProperty("ready", out var readyEl) && readyEl.ValueKind == JsonValueKind.True)
                {
                    enabled = true;
                }
                else if (realmEntry.TryGetProperty("state", out var stateEl)
                    && stateEl.ValueKind == JsonValueKind.String
                    && string.Equals(stateEl.GetString(), "off", StringComparison.OrdinalIgnoreCase))
                {
                    enabled = false;
                }
            }

            int? connectPort = null;
            if (connectObj.ValueKind == JsonValueKind.Object
                && connectObj.TryGetProperty(key, out var cpEl)
                && cpEl.ValueKind == JsonValueKind.Number
                && cpEl.TryGetInt32(out var cpVal))
            {
                connectPort = cpVal;
            }

            if (!enabled && connectPort is null)
            {
                continue;
            }

            // Also check explicit connectPort == null while seasons.json marks s9=true (pack-only, realm off)
            if (connectObj.ValueKind == JsonValueKind.Object
                && connectObj.TryGetProperty(key, out var explicitNull)
                && explicitNull.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            var resolvedConnect = connectPort ?? (DefaultBaseConnectPort + offset);
            AddSafe(key, "connect", resolvedConnect);

            // Standard HNMO GameServer ports for the realm (S6: 45901..45902 / 55901, +100 S9, +200 Arena, +300 Classic)
            if (root.TryGetProperty("gamePorts", out var gpEl) && gpEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in gpEl.EnumerateArray())
                {
                    if (item.TryGetInt32(out var rawBase))
                    {
                        AddSafe(key, "game", rawBase + offset);
                    }
                }
            }

            AddSafe(key, "game", 55901 + offset);
            for (var channel = 1; channel <= 6; channel++)
            {
                AddSafe(key, "game", 45900 + channel + offset);
            }

            // ChatServer port: 45980 + realm offset (45980 S6, 46080 S9, 46180 Arena, 46280 Classic)
            var chatBase = root.TryGetProperty("chatPort", out var chEl) && chEl.ValueKind == JsonValueKind.Number && chEl.TryGetInt32(out var chVal)
                ? chVal
                : DefaultBaseChatPort;
            AddSafe(key, "chat", chatBase + offset);
        }

        return plans;
    }

    /// <summary>
    /// Inspects the leading bytes of a TCP stream buffer and determines whether one full MU packet
    /// (<c>0xC1/0xC3</c> 1-byte length or <c>0xC2/0xC4</c> 2-byte big-endian length) is available.
    /// </summary>
    /// <param name="buffer">Buffered raw TCP bytes.</param>
    /// <param name="packetLength">Complete packet byte length when returning <see langword="true"/>.</param>
    /// <param name="malformed">Set to <see langword="true"/> when the header byte or length is invalid.</param>
    /// <returns><see langword="true"/> when at least one complete packet is present at index 0.</returns>
    public static bool TryExtractWholeMuPacket(ReadOnlySpan<byte> buffer, out int packetLength, out bool malformed)
    {
        packetLength = 0;
        malformed = false;
        if (buffer.Length < 3)
        {
            return false;
        }

        switch (buffer[0])
        {
            case 0xC1 or 0xC3:
                packetLength = buffer[1];
                if (packetLength < 3)
                {
                    malformed = true;
                    return false;
                }

                return buffer.Length >= packetLength;

            case 0xC2 or 0xC4:
                if (buffer.Length < 4)
                {
                    return false;
                }

                packetLength = (buffer[1] << 8) | buffer[2];
                if (packetLength < 4)
                {
                    malformed = true;
                    return false;
                }

                return buffer.Length >= packetLength;

            default:
                malformed = true;
                return false;
        }
    }

    /// <summary>Fetches <c>https://&lt;domain&gt;/data/seasons.json</c> and starts forwarding enabled realm ports.</summary>
    /// <param name="websiteBaseUri">Public HTTPS base URI of the server.</param>
    /// <param name="httpClient">Optional HTTP client for fetching <c>/data/seasons.json</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bound port plans discovered from <c>/data/seasons.json</c>.</returns>
    public async Task<IReadOnlyList<RelayPortPlan>> StartFromWebsiteAsync(
        Uri websiteBaseUri,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(websiteBaseUri);
        ObjectDisposedException.ThrowIf(this._disposed, this);

        var ownsClient = httpClient is null;
        var client = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        try
        {
            var seasonsUri = new Uri(websiteBaseUri, "/data/seasons.json");
            using var resp = await client.GetAsync(seasonsUri, cancellationToken).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var plans = ParseSeasonsPorts(json);
            this.Start(plans, websiteBaseUri);
            return plans;
        }
        finally
        {
            if (ownsClient)
            {
                client.Dispose();
            }
        }
    }

    /// <summary>Starts loopback listeners for <paramref name="plans"/> forwarding to <paramref name="websiteBaseUri"/>.</summary>
    /// <param name="plans">Port plans to expose on <c>127.0.0.1</c>.</param>
    /// <param name="websiteBaseUri">Target HTTPS/WSS origin.</param>
    /// <param name="listenerPortSelector">Optional local listener port selector (return 0 for ephemeral test ports).</param>
    public void Start(
        IReadOnlyList<RelayPortPlan> plans,
        Uri websiteBaseUri,
        Func<int, int>? listenerPortSelector = null)
    {
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(websiteBaseUri);
        ObjectDisposedException.ThrowIf(this._disposed, this);

        this.StopInternal();

        var cts = new CancellationTokenSource();
        lock (this._gate)
        {
            this._cts = cts;
            this._websiteBaseUri = websiteBaseUri;
            this._conflicts.Clear();
            this._boundPorts.Clear();
            this._portMap.Clear();

            foreach (var plan in plans)
            {
                if (!IsAllowedPlayerPort(plan.Port))
                {
                    continue;
                }

                var localBindPort = listenerPortSelector?.Invoke(plan.Port) ?? plan.Port;
                TcpListener? listener = null;
                try
                {
                    listener = new TcpListener(IPAddress.Loopback, localBindPort);
                    listener.Server.ExclusiveAddressUse = true;
                    listener.Start();
                    var boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                    this._listeners.Add(listener);
                    this._boundPorts.Add(boundPort);
                    this._portMap[boundPort] = plan.Port;
                    this._acceptTasks.Add(Task.Run(() => this.AcceptLoopAsync(listener, plan.Port, websiteBaseUri, cts.Token), cts.Token));
                }
                catch (SocketException ex)
                {
                    listener?.Dispose();
                    this._conflicts.Add(new RelayPortConflict(
                        plan.Port,
                        plan.Role,
                        plan.Realm,
                        $"Local port {plan.Port} ({plan.Realm} {plan.Role}) is already in use by another program ({ex.SocketErrorCode}). Close conflicting tools or change host ports.",
                        $"Cổng cục bộ {plan.Port} ({plan.Realm} {plan.Role}) đang bị chương trình khác chiếm ({ex.SocketErrorCode}). Hãy đóng ứng dụng trùng cổng."));
                }
            }
        }
    }

    /// <summary>Stops all loopback listeners and active relay sessions.</summary>
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        this.StopInternal();
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        this.Dispose();
        return ValueTask.CompletedTask;
    }

    private static async Task<WebSocket> CreateDefaultWebSocketAsync(Uri relayUri, CancellationToken cancellationToken)
    {
        var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        var originScheme = string.Equals(relayUri.Scheme, "ws", StringComparison.OrdinalIgnoreCase) ? "http" : "https";
        var origin = new UriBuilder(relayUri)
        {
            Scheme = originScheme,
            Path = string.Empty,
            Query = string.Empty,
        }.Uri.GetLeftPart(UriPartial.Authority);
        ws.Options.SetRequestHeader("Origin", origin);
        await ws.ConnectAsync(relayUri, cancellationToken).ConfigureAwait(false);
        return ws;
    }

    private void StopInternal()
    {
        CancellationTokenSource? oldCts;
        List<TcpListener> listeners;
        lock (this._gate)
        {
            oldCts = this._cts;
            this._cts = null;
            listeners = [.. this._listeners];
            this._listeners.Clear();
            this._acceptTasks.Clear();
        }

        try
        {
            oldCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        foreach (var listener in listeners)
        {
            try
            {
                listener.Stop();
            }
            catch
            {
            }
        }

        oldCts?.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener listener, int targetPort, Uri websiteBaseUri, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient? client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                break;
            }

            _ = Task.Run(() => this.PumpConnectionAsync(client, targetPort, websiteBaseUri, cancellationToken), cancellationToken);
        }
    }

    private async Task PumpConnectionAsync(TcpClient tcpClient, int targetPort, Uri websiteBaseUri, CancellationToken cancellationToken)
    {
        using (tcpClient)
        {
            tcpClient.NoDelay = true;
            var relayUri = BuildRelayUri(websiteBaseUri, targetPort);

            WebSocket? ws = null;
            for (var attempt = 1; attempt <= this._maxConnectAttempts && !cancellationToken.IsCancellationRequested; attempt++)
            {
                try
                {
                    ws = await this._webSocketFactory(relayUri, cancellationToken).ConfigureAwait(false);
                    break;
                }
                catch (Exception ex) when (attempt < this._maxConnectAttempts && ex is WebSocketException or HttpRequestException)
                {
                    Interlocked.Increment(ref this._reconnectAttempts);
                    await Task.Delay(100 * attempt, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    return;
                }
            }

            if (ws is null)
            {
                return;
            }

            using (ws)
            {
                using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                using var stream = tcpClient.GetStream();
                var tcpToWs = this.ForwardTcpPacketsToWebSocketAsync(stream, ws, sessionCts.Token);
                var wsToTcp = this.ForwardWebSocketToTcpAsync(ws, stream, sessionCts.Token);
                await Task.WhenAny(tcpToWs, wsToTcp).ConfigureAwait(false);
                await sessionCts.CancelAsync().ConfigureAwait(false);
                try
                {
                    await Task.WhenAll(tcpToWs, wsToTcp).ConfigureAwait(false);
                }
                catch
                {
                }
            }
        }
    }

    private async Task ForwardTcpPacketsToWebSocketAsync(NetworkStream stream, WebSocket ws, CancellationToken cancellationToken)
    {
        var readBuf = ArrayPool<byte>.Shared.Rent(MaxPacketSize);
        var pending = new List<byte>(4096);
        try
        {
            while (!cancellationToken.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var read = await stream.ReadAsync(readBuf, cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                pending.AddRange(readBuf.AsSpan(0, read));
                var offset = 0;
                while (offset < pending.Count)
                {
                    var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(pending)[offset..];
                    if (!TryExtractWholeMuPacket(span, out var packetLen, out var malformed))
                    {
                        if (malformed)
                        {
                            return;
                        }

                        break;
                    }

                    var packetBytes = span[..packetLen].ToArray();
                    await ws.SendAsync(packetBytes, WebSocketMessageType.Binary, endOfMessage: true, cancellationToken).ConfigureAwait(false);
                    offset += packetLen;
                }

                if (offset > 0)
                {
                    pending.RemoveRange(0, offset);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or WebSocketException or ObjectDisposedException)
        {
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(readBuf);
        }
    }

    private async Task ForwardWebSocketToTcpAsync(WebSocket ws, NetworkStream stream, CancellationToken cancellationToken)
    {
        var recvBuf = ArrayPool<byte>.Shared.Rent(MaxPacketSize);
        var messageBuf = new List<byte>(4096);
        try
        {
            while (!cancellationToken.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                messageBuf.Clear();
                ValueWebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(recvBuf.AsMemory(), cancellationToken).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    if (result.Count > 0)
                    {
                        messageBuf.AddRange(recvBuf.AsSpan(0, result.Count));
                        if (messageBuf.Count > MaxPacketSize)
                        {
                            return;
                        }
                    }
                }
                while (!result.EndOfMessage);

                if (messageBuf.Count > 0)
                {
                    var outBytes = messageBuf.ToArray();
                    await stream.WriteAsync(outBytes, cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or WebSocketException or ObjectDisposedException)
        {
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(recvBuf);
        }
    }
}
