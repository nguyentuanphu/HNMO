// <copyright file="LanServerDiscovery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Discovers local-machine and local-network HNMO servers via localhost fast probe and
/// multi-NIC UDP directed broadcast probe on port <c>44409</c> (<c>HNMO-DISCOVER-V1</c>).
/// </summary>
public static class LanServerDiscovery
{
    /// <summary>
    /// UDP port used by HNMO LAN discovery responders.
    /// </summary>
    public const int DiscoveryPort = 44409;

    /// <summary>
    /// Magic ASCII request payload sent over UDP broadcast.
    /// </summary>
    public const string ProbePayload = "HNMO-DISCOVER-V1";

    /// <summary>
    /// Default localhost launcher-info web port.
    /// </summary>
    public const int DefaultLocalWebPort = 8080;

    /// <summary>
    /// Maximum timeout for localhost fast probe so offline machines do not stall startup.
    /// </summary>
    public static readonly TimeSpan DefaultLocalhostProbeTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Computes all IPv4 discovery targets: directed broadcast addresses for every active
    /// non-loopback IPv4 NIC, plus <see cref="IPAddress.Loopback"/> and <see cref="IPAddress.Broadcast"/>.
    /// </summary>
    /// <returns>Deduplicated list of IPv4 target addresses.</returns>
    public static IReadOnlyList<IPAddress> GetDiscoveryTargetAddresses()
    {
        var targets = new List<IPAddress>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddTarget(IPAddress addr)
        {
            if (addr.AddressFamily == AddressFamily.InterNetwork && seen.Add(addr.ToString()))
            {
                targets.Add(addr);
            }
        }

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    if (nic.OperationalStatus != OperationalStatus.Up ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    {
                        continue;
                    }

                    var ipProps = nic.GetIPProperties();
                    foreach (var unicast in ipProps.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork ||
                            IPAddress.IsLoopback(unicast.Address))
                        {
                            continue;
                        }

                        var directed = ComputeDirectedBroadcast(unicast.Address, unicast.IPv4Mask);
                        if (directed is not null)
                        {
                            AddTarget(directed);
                        }
                    }
                }
                catch (Exception ex) when (ex is NetworkInformationException or SocketException or PlatformNotSupportedException)
                {
                    // Isolate virtual/tunnel adapters (Tailscale/WSL/Hyper-V) that fail NIC queries.
                }
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
        }

        AddTarget(IPAddress.Loopback);
        AddTarget(IPAddress.Broadcast);
        return targets;
    }

    /// <summary>
    /// Computes the IPv4 directed broadcast address <c>(unicast &amp; mask) | (~mask)</c>.
    /// </summary>
    /// <param name="unicast">NIC IPv4 unicast address.</param>
    /// <param name="subnetMask">NIC IPv4 subnet mask.</param>
    /// <returns>Directed broadcast address, or <c>null</c> if invalid.</returns>
    public static IPAddress? ComputeDirectedBroadcast(IPAddress unicast, IPAddress? subnetMask)
    {
        if (unicast.AddressFamily != AddressFamily.InterNetwork ||
            subnetMask is null ||
            subnetMask.AddressFamily != AddressFamily.InterNetwork)
        {
            return null;
        }

        var ipBytes = unicast.GetAddressBytes();
        var maskBytes = subnetMask.GetAddressBytes();
        if (ipBytes.Length != 4 || maskBytes.Length != 4)
        {
            return null;
        }

        var allZero = true;
        var broadcastBytes = new byte[4];
        for (var i = 0; i < 4; i++)
        {
            if (maskBytes[i] != 0)
            {
                allZero = false;
            }

            broadcastBytes[i] = (byte)((ipBytes[i] & maskBytes[i]) | (~maskBytes[i] & 0xFF));
        }

        return allZero ? null : new IPAddress(broadcastBytes);
    }

    /// <summary>
    /// Probes localhost <c>/api/website/launcher-info</c> on port 8080, <c>HNMO_BRIDGE_PORT_OFFSET</c>,
    /// and any saved loopback ports with a fast <c>&lt;= 500ms</c> timeout.
    /// </summary>
    /// <param name="httpClient">HTTP client to use.</param>
    /// <param name="extraPorts">Optional additional loopback web ports to probe.</param>
    /// <param name="timeout">Probe timeout (defaults to 500ms).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of discovered local <see cref="SavedServerEntry"/> servers.</returns>
    public static async Task<IReadOnlyList<SavedServerEntry>> ProbeLocalhostAsync(
        HttpClient httpClient,
        IEnumerable<int>? extraPorts = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        var ports = new List<int>();
        var seenPorts = new HashSet<int>();

        void AddPort(int p)
        {
            if (p is >= 1 and <= 65535 && seenPorts.Add(p))
            {
                ports.Add(p);
            }
        }

        AddPort(DefaultLocalWebPort);
        var offsetRaw = Environment.GetEnvironmentVariable("HNMO_BRIDGE_PORT_OFFSET");
        if (int.TryParse(offsetRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset) && offset != 0)
        {
            AddPort(DefaultLocalWebPort + offset);
        }

        if (extraPorts is not null)
        {
            foreach (var p in extraPorts)
            {
                AddPort(p);
            }
        }

        var probeTimeout = timeout ?? DefaultLocalhostProbeTimeout;
        var tasks = new List<Task<SavedServerEntry?>>(ports.Count);
        foreach (var port in ports)
        {
            tasks.Add(ProbeSingleLocalPortAsync(httpClient, port, probeTimeout, cancellationToken));
        }

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        var discovered = new List<SavedServerEntry>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in results)
        {
            if (entry is not null && seenKeys.Add(entry.GetStableKey()))
            {
                discovered.Add(entry);
            }
        }

        return discovered;
    }

    /// <summary>
    /// Broadcasts a LAN discovery probe across all active IPv4 NIC directed broadcast addresses
    /// and collects server announcements until <paramref name="timeout"/> elapses.
    /// </summary>
    /// <param name="timeout">Listen window after sending the broadcast probe.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of discovered <see cref="SavedServerEntry"/> servers.</returns>
    public static async Task<IReadOnlyList<SavedServerEntry>> DiscoverAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var window = timeout ?? TimeSpan.FromMilliseconds(1200);
        var discovered = new List<SavedServerEntry>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var udp = new UdpClient(0)
            {
                EnableBroadcast = true,
            };

            var probeBytes = Encoding.ASCII.GetBytes(ProbePayload);
            foreach (var targetAddress in GetDiscoveryTargetAddresses())
            {
                try
                {
                    var endpoint = new IPEndPoint(targetAddress, DiscoveryPort);
                    await udp.SendAsync(probeBytes, endpoint, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
                {
                    // Isolate per-NIC send failures (e.g., Tailscale/WSL/Hyper-V adapters).
                }
            }

            using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadlineCts.CancelAfter(window);

            while (!deadlineCts.IsCancellationRequested)
            {
                var result = await udp.ReceiveAsync(deadlineCts.Token).ConfigureAwait(false);
                var entry = TryParseResponse(result.Buffer, result.RemoteEndPoint.Address);
                if (entry is not null && seenKeys.Add(entry.GetStableKey()))
                {
                    discovered.Add(entry);
                }
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }

        return discovered;
    }

    /// <summary>
    /// Parses a JSON discovery response datagram into a <see cref="SavedServerEntry"/>.
    /// When the responder reports a loopback or unspecified host from a non-loopback sender,
    /// derives the reachable LAN IP from <paramref name="remoteAddress"/>.
    /// </summary>
    /// <param name="payload">Raw datagram bytes.</param>
    /// <param name="remoteAddress">Sender IP address used as fallback host.</param>
    /// <returns>A parsed <see cref="SavedServerEntry"/> if valid; otherwise <c>null</c>.</returns>
    public static SavedServerEntry? TryParseResponse(byte[] payload, IPAddress remoteAddress)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(remoteAddress);

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var remoteIp = remoteAddress.IsIPv4MappedToIPv6 ? remoteAddress.MapToIPv4() : remoteAddress;
            var rawHost = root.TryGetProperty("host", out var hostEl) && hostEl.ValueKind == JsonValueKind.String
                ? hostEl.GetString()
                : null;
            var validatedHost = GameLauncher.ValidateClientHost(rawHost);
            var host = (validatedHost is null || (IsLoopbackOrUnspecifiedHost(validatedHost) && !IPAddress.IsLoopback(remoteIp)))
                ? remoteIp.ToString()
                : validatedHost;

            var port = root.TryGetProperty("port", out var portEl) && portEl.TryGetInt32(out var parsedPort) && parsedPort is >= 1 and <= 65535
                ? parsedPort
                : (root.TryGetProperty("connectPort", out var cpEl) && cpEl.TryGetInt32(out var cpPort) && cpPort is >= 1 and <= 65535
                    ? cpPort
                    : 44406);

            var name = root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(nameEl.GetString())
                ? nameEl.GetString()!.Trim()
                : $"LAN ({host})";

            var rawWebsiteUrl = root.TryGetProperty("websiteUrl", out var urlEl) && urlEl.ValueKind == JsonValueKind.String
                ? ServerCatalog.NormalizeWebsiteOrigin(urlEl.GetString())
                : null;

            var webPort = root.TryGetProperty("webPort", out var wpEl) && wpEl.TryGetInt32(out var parsedWebPort) && parsedWebPort is >= 1 and <= 65535
                ? parsedWebPort
                : DefaultLocalWebPort;

            string? websiteUrl = rawWebsiteUrl;
            if (websiteUrl is null)
            {
                websiteUrl = $"http://{host}:{webPort}";
            }
            else if (!IPAddress.IsLoopback(remoteIp) && Uri.TryCreate(websiteUrl, UriKind.Absolute, out var siteUri) && IsLoopbackOrUnspecifiedHost(siteUri.Host))
            {
                websiteUrl = $"{siteUri.Scheme}://{remoteIp}:{siteUri.Port}";
            }

            var season = UriSchemeRegistrar.NormalizeSeason(
                root.TryGetProperty("season", out var seasonEl) && seasonEl.ValueKind == JsonValueKind.String
                    ? seasonEl.GetString()
                    : null);

            return new SavedServerEntry
            {
                ServerId = root.TryGetProperty("serverId", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    ? idEl.GetString()?.Trim() ?? string.Empty
                    : string.Empty,
                Name = name,
                Host = host,
                Port = port,
                WebsiteUrl = websiteUrl,
                SelectedSeason = season,
                Status = "online",
                IsLanDiscovered = true,
                Seasons = ServerCatalog.BuildOfflineFallbackSeasons(port, season, "online"),
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool IsLoopbackOrUnspecifiedHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var trimmed = host.Trim();
        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (IPAddress.TryParse(trimmed, out var ip))
        {
            return IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any);
        }

        return false;
    }

    private static async Task<SavedServerEntry?> ProbeSingleLocalPortAsync(
        HttpClient httpClient,
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        try
        {
            var probeUri = new Uri($"http://localhost:{port}/api/website/launcher-info");
            using var response = await httpClient.GetAsync(probeUri, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var connectPort = root.TryGetProperty("connectPort", out var cp) && cp.TryGetInt32(out var p) && p is >= 1 and <= 65535
                ? p
                : 44406;

            var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString())
                ? n.GetString()!.Trim()
                : "Local Server";

            var season = UriSchemeRegistrar.NormalizeSeason(
                root.TryGetProperty("season", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null);

            return new SavedServerEntry
            {
                ServerId = root.TryGetProperty("serverId", out var sid) && sid.ValueKind == JsonValueKind.String
                    ? sid.GetString()?.Trim() ?? string.Empty
                    : string.Empty,
                Name = name,
                Host = "127.0.0.1",
                Port = connectPort,
                WebsiteUrl = $"http://localhost:{port}",
                Status = root.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String
                    ? st.GetString() ?? "online"
                    : "online",
                SelectedSeason = season,
                IsLanDiscovered = true,
                Tagline = "Local server on this PC",
                Seasons = ServerCatalog.BuildOfflineFallbackSeasons(connectPort, season, "online"),
            };
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or JsonException)
        {
            return null;
        }
    }
}
