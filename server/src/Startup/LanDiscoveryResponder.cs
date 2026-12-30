// <copyright file="LanDiscoveryResponder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Responds to <c>HNMO-DISCOVER-V1</c> UDP discovery probes on port <c>44409</c> from loopback and private LAN peers.
/// </summary>
internal sealed class LanDiscoveryResponder : BackgroundService
{
    /// <summary>The UDP port listened on for LAN discovery probes.</summary>
    internal const int DiscoveryPort = 44409;

    /// <summary>The exact magic probe and protocol identifier.</summary>
    internal const string MagicProtocol = "HNMO-DISCOVER-V1";

    /// <summary>The environment variable overriding <c>LanDiscovery:Enabled</c> (<c>1</c>/<c>0</c>).</summary>
    internal const string EnabledEnvironmentVariable = "HNMO_LAN_DISCOVERY";

    /// <summary>Maximum accepted probe payload length in bytes.</summary>
    internal const int MaxProbeBytes = 64;

    /// <summary>Maximum response JSON payload length in bytes.</summary>
    internal const int MaxResponseBytes = 512;

    /// <summary>Maximum global replies allowed per second.</summary>
    internal const int GlobalMaxRepliesPerSecond = 20;

    /// <summary>Minimum interval between replies to the same source IP.</summary>
    internal static readonly TimeSpan PerSourceCooldown = TimeSpan.FromMilliseconds(1000);

    private const string WhiteLabelFeatureId = "whitelabel-classic:whitelabel-client";
    private const int SioUdpConnReset = -1744830452;
    private const int MaxTrackedSources = 4096;

    private readonly IConfiguration _configuration;
    private readonly ILogger<LanDiscoveryResponder> _logger;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<string, string?> _getEnvironmentVariable;
    private readonly Func<LanDiscoveryResponse> _responseFactory;
    private readonly object _rateLimitLock = new();
    private readonly Dictionary<IPAddress, DateTimeOffset> _lastReplyByIp = new();
    private readonly Queue<DateTimeOffset> _globalReplyTimestamps = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="LanDiscoveryResponder"/> class.
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="logger">The logger.</param>
    public LanDiscoveryResponder(IConfiguration configuration, ILogger<LanDiscoveryResponder> logger)
        : this(configuration, logger, () => DateTimeOffset.UtcNow, Environment.GetEnvironmentVariable, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LanDiscoveryResponder"/> class for unit testing.
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="utcNow">The clock provider.</param>
    /// <param name="getEnvironmentVariable">Optional environment variable lookup.</param>
    /// <param name="responseFactory">Optional metadata response factory.</param>
    internal LanDiscoveryResponder(
        IConfiguration configuration,
        ILogger<LanDiscoveryResponder> logger,
        Func<DateTimeOffset> utcNow,
        Func<string, string?>? getEnvironmentVariable = null,
        Func<LanDiscoveryResponse>? responseFactory = null)
    {
        this._configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        this._logger = logger ?? throw new ArgumentNullException(nameof(logger));
        this._utcNow = utcNow ?? throw new ArgumentNullException(nameof(utcNow));
        this._getEnvironmentVariable = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        this._responseFactory = responseFactory ?? (() => BuildDefaultMetadata(this._getEnvironmentVariable));
    }

    /// <summary>
    /// Evaluates whether LAN discovery is enabled via <c>HNMO_LAN_DISCOVERY</c> or <c>LanDiscovery:Enabled</c> (default <see langword="true"/>).
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="getEnvironmentVariable">Optional environment variable lookup.</param>
    /// <returns><see langword="true"/> if LAN discovery is enabled; otherwise <see langword="false"/>.</returns>
    internal static bool IsEnabled(IConfiguration? configuration, Func<string, string?>? getEnvironmentVariable = null)
    {
        var envLookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var envValue = envLookup(EnabledEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(envValue))
        {
            var trimmed = envValue.Trim();
            if (string.Equals(trimmed, "0", StringComparison.Ordinal)
                || string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (string.Equals(trimmed, "1", StringComparison.Ordinal)
                || string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "on", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var configValue = configuration?["LanDiscovery:Enabled"];
        if (!string.IsNullOrWhiteSpace(configValue) && bool.TryParse(configValue.Trim(), out var parsed))
        {
            return parsed;
        }

        return true;
    }

    /// <summary>
    /// Determines whether <paramref name="address"/> is loopback or private/link-local IPv4 (RFC-1918 or 169.254.0.0/16).
    /// </summary>
    /// <param name="address">The remote sender IP address.</param>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    internal static bool IsAllowedLanOrLoopback(IPAddress? address)
    {
        if (address is null)
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        if (bytes.Length != 4)
        {
            return false;
        }

        // 10.0.0.0/8
        if (bytes[0] == 10)
        {
            return true;
        }

        // 172.16.0.0/12
        if (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
        {
            return true;
        }

        // 192.168.0.0/16
        if (bytes[0] == 192 && bytes[1] == 168)
        {
            return true;
        }

        // 169.254.0.0/16 (link-local)
        if (bytes[0] == 169 && bytes[1] == 254)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Validates whether <paramref name="payload"/> matches the exact <c>HNMO-DISCOVER-V1</c> magic probe within <see cref="MaxProbeBytes"/>.
    /// </summary>
    /// <param name="payload">The raw UDP datagram payload.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    internal static bool IsValidProbe(ReadOnlySpan<byte> payload)
    {
        if (payload.Length == 0 || payload.Length > MaxProbeBytes)
        {
            return false;
        }

        var decoded = Encoding.UTF8.GetString(payload).Trim('\0', ' ', '\t', '\r', '\n');
        return string.Equals(decoded, MagicProtocol, StringComparison.Ordinal);
    }

    /// <summary>
    /// Processes an incoming UDP probe and builds the UTF-8 JSON response if enabled, valid, allowed by subnet, and within rate limits.
    /// </summary>
    /// <param name="payload">The raw UDP datagram payload.</param>
    /// <param name="remoteAddress">The remote sender IP address.</param>
    /// <param name="responseBytes">The serialized UTF-8 JSON response (<c>&lt;= 512</c> bytes) when returning <see langword="true"/>.</param>
    /// <returns><see langword="true"/> if a reply should be sent; otherwise <see langword="false"/>.</returns>
    internal bool TryBuildResponse(ReadOnlySpan<byte> payload, IPAddress? remoteAddress, out byte[] responseBytes)
    {
        responseBytes = Array.Empty<byte>();

        if (!IsEnabled(this._configuration, this._getEnvironmentVariable))
        {
            return false;
        }

        if (!IsValidProbe(payload))
        {
            return false;
        }

        if (!IsAllowedLanOrLoopback(remoteAddress))
        {
            return false;
        }

        var normalizedIp = NormalizeIp(remoteAddress!);
        if (!this.TryAcquireRateLimitSlot(normalizedIp))
        {
            return false;
        }

        var response = this._responseFactory();
        responseBytes = SerializeBounded(response);
        return responseBytes.Length is > 0 and <= MaxResponseBytes;
    }

    /// <summary>
    /// Alias for <see cref="TryBuildResponse"/> for callers/tests inspecting probe handling.
    /// </summary>
    /// <param name="payload">The raw UDP datagram payload.</param>
    /// <param name="remoteAddress">The remote sender IP address.</param>
    /// <returns>The UTF-8 JSON response bytes, or <see langword="null"/> when the probe is dropped.</returns>
    internal byte[]? HandleProbe(ReadOnlySpan<byte> payload, IPAddress? remoteAddress) =>
        this.TryBuildResponse(payload, remoteAddress, out var bytes) ? bytes : null;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!IsEnabled(this._configuration, this._getEnvironmentVariable))
        {
            this._logger.LogInformation("LAN discovery responder is disabled via configuration.");
            return;
        }

        Socket? socket = null;
        try
        {
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    socket.IOControl(SioUdpConnReset, new byte[4], null);
                }
                catch (SocketException)
                {
                    // Best-effort suppression of ICMP port-unreachable resets on Windows.
                }
            }

            socket.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            this._logger.LogInformation("LAN discovery responder listening on UDP port {Port}.", DiscoveryPort);
        }
        catch (SocketException ex)
        {
            this._logger.LogWarning(ex, "LAN discovery responder could not bind UDP port {Port}; continuing without LAN discovery.", DiscoveryPort);
            socket?.Dispose();
            return;
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            this._logger.LogWarning(ex, "LAN discovery responder failed to start on UDP port {Port}; continuing without LAN discovery.", DiscoveryPort);
            socket?.Dispose();
            return;
        }

        using (socket)
        {
            var buffer = new byte[MaxProbeBytes + 1];
            EndPoint remoteEndPoint = new IPEndPoint(IPAddress.Any, 0);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, remoteEndPoint, stoppingToken).ConfigureAwait(false);
                    var receivedLength = result.ReceivedBytes;
                    if (receivedLength <= 0 || receivedLength > MaxProbeBytes)
                    {
                        continue;
                    }

                    if (result.RemoteEndPoint is not IPEndPoint senderEndPoint)
                    {
                        continue;
                    }

                    if (!this.TryBuildResponse(buffer.AsSpan(0, receivedLength), senderEndPoint.Address, out var replyBytes))
                    {
                        continue;
                    }

                    await socket.SendToAsync(replyBytes, SocketFlags.None, senderEndPoint, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (SocketException ex) when (!stoppingToken.IsCancellationRequested)
                {
                    this._logger.LogDebug(ex, "Transient socket error in LAN discovery responder.");
                }
                catch (ObjectDisposedException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }

    private static IPAddress NormalizeIp(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static LanDiscoveryResponse BuildDefaultMetadata(Func<string, string?> getEnvironmentVariable)
    {
        var settingsPath = HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var hostSettings = HostSettingsStore.TryLoad(settingsPath);

        var whiteLabelAllowed = HubFeatureGate.Default.IsFeatureAllowed(WhiteLabelFeatureId);
        var rawName = whiteLabelAllowed ? hostSettings?.Brand?.EffectiveName : HostBrandSettings.DefaultName;
        var name = string.IsNullOrWhiteSpace(rawName) ? HostBrandSettings.DefaultName : rawName.Trim();
        var serverId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name))).ToLowerInvariant()[..16];

        var rawHost = hostSettings?.PublicAddress?.Trim();
        var host = string.IsNullOrWhiteSpace(rawHost)
            || string.Equals(rawHost, "0.0.0.0", StringComparison.Ordinal)
            || string.Equals(rawHost, "::", StringComparison.Ordinal)
            || string.Equals(rawHost, "*", StringComparison.Ordinal)
            || rawHost.IndexOfAny([' ', '\t', '\r', '\n']) >= 0
            ? "localhost"
            : rawHost;

        _ = int.TryParse(getEnvironmentVariable("HNMO_PORT_OFFSET"), out var portOffset);

        var baseConnectPort = hostSettings?.GetPrimaryConnectServerPort() is int configuredConnectPort and >= 1 and <= 65535
            ? configuredConnectPort
            : 44406;
        var connectPort = baseConnectPort + portOffset is >= 1 and <= 65535
            ? baseConnectPort + portOffset
            : baseConnectPort;

        var (scheme, webPort) = ResolveWebSchemeAndPort(hostSettings, portOffset, getEnvironmentVariable);
        var websiteUrl = $"{scheme}://{host}:{webPort}";
        var season = hostSettings?.GetPrimarySeason() ?? HnmoSeasonInstance.Current;

        return new LanDiscoveryResponse
        {
            Protocol = MagicProtocol,
            ServerId = serverId,
            Name = name,
            Host = host,
            Port = connectPort,
            WebsiteUrl = websiteUrl,
            Season = season,
        };
    }

    private static (string Scheme, int Port) ResolveWebSchemeAndPort(
        HostSettings? hostSettings,
        int portOffset,
        Func<string, string?> getEnvironmentVariable)
    {
        var urls = getEnvironmentVariable("ASPNETCORE_URLS");
        if (!string.IsNullOrWhiteSpace(urls))
        {
            var firstUrl = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
            var normalized = firstUrl
                .Replace("://*:", "://localhost:", StringComparison.Ordinal)
                .Replace("://+:", "://localhost:", StringComparison.Ordinal)
                .Replace("://0.0.0.0:", "://localhost:", StringComparison.Ordinal)
                .Replace("://[::]:", "://localhost:", StringComparison.Ordinal);
            if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) && uri.Port is >= 1 and <= 65535)
            {
                var scheme = string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? "https" : "http";
                return (scheme, uri.Port);
            }
        }

        var baseWebPort = hostSettings?.WebPort is int configuredWebPort and >= 1 and <= 65535
            ? configuredWebPort
            : 8080;
        var effectiveWebPort = baseWebPort + portOffset is >= 1 and <= 65535
            ? baseWebPort + portOffset
            : baseWebPort;
        return ("http", effectiveWebPort);
    }

    private static byte[] SerializeBounded(LanDiscoveryResponse response)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(response);
        if (bytes.Length <= MaxResponseBytes)
        {
            return bytes;
        }

        var trimmed = new LanDiscoveryResponse
        {
            Protocol = MagicProtocol,
            ServerId = response.ServerId,
            Name = Truncate(response.Name, 48),
            Host = Truncate(response.Host, 64),
            Port = response.Port,
            WebsiteUrl = Truncate(response.WebsiteUrl, 96),
            Season = Truncate(response.Season, 16),
        };
        bytes = JsonSerializer.SerializeToUtf8Bytes(trimmed);
        if (bytes.Length <= MaxResponseBytes)
        {
            return bytes;
        }

        trimmed.Name = Truncate(trimmed.Name, 16);
        trimmed.WebsiteUrl = Truncate(trimmed.WebsiteUrl, 48);
        return JsonSerializer.SerializeToUtf8Bytes(trimmed);
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private bool TryAcquireRateLimitSlot(IPAddress sourceIp)
    {
        var now = this._utcNow();
        lock (this._rateLimitLock)
        {
            while (this._globalReplyTimestamps.Count > 0 && now - this._globalReplyTimestamps.Peek() >= TimeSpan.FromSeconds(1))
            {
                this._globalReplyTimestamps.Dequeue();
            }

            if (this._globalReplyTimestamps.Count >= GlobalMaxRepliesPerSecond)
            {
                return false;
            }

            if (this._lastReplyByIp.TryGetValue(sourceIp, out var lastReply) && now - lastReply < PerSourceCooldown)
            {
                return false;
            }

            if (this._lastReplyByIp.Count >= MaxTrackedSources)
            {
                var expired = new List<IPAddress>();
                foreach (var pair in this._lastReplyByIp)
                {
                    if (now - pair.Value >= PerSourceCooldown)
                    {
                        expired.Add(pair.Key);
                    }
                }

                foreach (var key in expired)
                {
                    this._lastReplyByIp.Remove(key);
                }

                if (this._lastReplyByIp.Count >= MaxTrackedSources)
                {
                    this._lastReplyByIp.Clear();
                }
            }

            this._lastReplyByIp[sourceIp] = now;
            this._globalReplyTimestamps.Enqueue(now);
            return true;
        }
    }

    /// <summary>
    /// JSON payload returned in response to a valid <c>HNMO-DISCOVER-V1</c> LAN discovery probe.
    /// </summary>
    internal sealed class LanDiscoveryResponse
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="LanDiscoveryResponse"/> class.
        /// </summary>
        public LanDiscoveryResponse()
        {
        }

        /// <summary>Gets or sets the discovery protocol identifier.</summary>
        [JsonPropertyName("protocol")]
        public string Protocol { get; set; } = MagicProtocol;

        /// <summary>Gets or sets the deterministic 16-hex-character server identifier.</summary>
        [JsonPropertyName("serverId")]
        public string ServerId { get; set; } = string.Empty;

        /// <summary>Gets or sets the public server display name.</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the server host name or address.</summary>
        [JsonPropertyName("host")]
        public string Host { get; set; } = "localhost";

        /// <summary>Gets or sets the ConnectServer TCP port.</summary>
        [JsonPropertyName("port")]
        public int Port { get; set; } = 44406;

        /// <summary>Gets or sets the server website base URL.</summary>
        [JsonPropertyName("websiteUrl")]
        public string WebsiteUrl { get; set; } = "http://localhost:8080";

        /// <summary>Gets or sets the active primary season key.</summary>
        [JsonPropertyName("season")]
        public string Season { get; set; } = "s6";
    }
}
