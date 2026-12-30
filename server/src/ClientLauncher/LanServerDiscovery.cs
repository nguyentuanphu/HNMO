// <copyright file="LanServerDiscovery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Discovers HNMO servers on the local machine and local network using localhost fast probing
/// and multi-NIC UDP directed broadcast probes.
/// </summary>
public static class LanServerDiscovery
{
    /// <summary>UDP port used for LAN server discovery.</summary>
    public const int DiscoveryPort = 44409;

    /// <summary>Probe payload sent by the launcher.</summary>
    public const string ProbePayload = "HNMO-DISCOVER-V1";

    /// <summary>
    /// Probes localhost <c>/api/website/launcher-info</c> on port 8080, <c>HNMO_BRIDGE_PORT_OFFSET</c>,
    /// and any saved loopback ports with a fast <c>&lt;= 500ms</c> timeout.
    /// </summary>
    public static async Task<IReadOnlyList<SavedServerEntry>> ProbeLocalhostAsync(
        HttpClient httpClient,
        IEnumerable<int>? extraPorts = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var coreResults = await HNMO.ClientLauncher.Core.LanServerDiscovery
            .ProbeLocalhostAsync(httpClient, extraPorts, timeout, cancellationToken)
            .ConfigureAwait(false);

        return coreResults.Select(MapFromCore).ToList();
    }

    /// <summary>Broadcasts a discovery probe across all active IPv4 NICs and collects responding servers within <paramref name="timeout"/>.</summary>
    public static async Task<IReadOnlyList<SavedServerEntry>> DiscoverAsync(
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<SavedServerEntry>();
        var wait = timeout ?? TimeSpan.FromMilliseconds(750);

        try
        {
            using var udp = new UdpClient();
            udp.EnableBroadcast = true;
            var probeBytes = Encoding.UTF8.GetBytes(ProbePayload);
            foreach (var targetAddress in HNMO.ClientLauncher.Core.LanServerDiscovery.GetDiscoveryTargetAddresses())
            {
                try
                {
                    await udp.SendAsync(probeBytes, probeBytes.Length, new IPEndPoint(targetAddress, DiscoveryPort)).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
                {
                    // Isolate per-NIC send failures (e.g. Tailscale/WSL/Hyper-V).
                }
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(wait);
            while (!cts.IsCancellationRequested)
            {
                var received = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
                var json = Encoding.UTF8.GetString(received.Buffer);
                if (TryParseBeacon(json, received.RemoteEndPoint.Address.ToString(), out var entry) && entry is not null)
                {
                    if (!results.Any(r => string.Equals(r.Host, entry.Host, StringComparison.OrdinalIgnoreCase) && r.Port == entry.Port))
                    {
                        results.Add(entry);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal end of discovery window.
        }
        catch (SocketException)
        {
            // Network restricted or no broadcast interface available.
        }

        return results;
    }

    /// <summary>Parses a LAN discovery beacon JSON payload, deriving reachable LAN IP when responder reports localhost.</summary>
    public static bool TryParseBeacon(string json, string senderIp, out SavedServerEntry? entry)
    {
        entry = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var name = root.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            var isSenderLoopback = IPAddress.TryParse(senderIp, out var senderAddr) && IPAddress.IsLoopback(senderAddr);
            var rawHost = root.TryGetProperty("host", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() : null;
            var validatedHost = HNMO.ClientLauncher.Core.GameLauncher.ValidateClientHost(rawHost);
            var resolvedHost = (validatedHost is null || (HNMO.ClientLauncher.Core.LanServerDiscovery.IsLoopbackOrUnspecifiedHost(validatedHost) && !isSenderLoopback))
                ? senderIp
                : validatedHost;

            var port = root.TryGetProperty("connectPort", out var cp) && cp.TryGetInt32(out var p) ? p : 44406;
            var webPort = root.TryGetProperty("webPort", out var wp) && wp.TryGetInt32(out var w) ? w : 8080;
            entry = new SavedServerEntry
            {
                ServerId = root.TryGetProperty("serverId", out var sid) ? sid.GetString() ?? string.Empty : string.Empty,
                Name = name!,
                Host = resolvedHost,
                Port = port,
                WebsiteUrl = $"http://{resolvedHost}:{webPort}",
                Status = root.TryGetProperty("status", out var st) ? st.GetString() ?? "online" : "online",
                PlayersOnline = root.TryGetProperty("playersOnline", out var po) && po.TryGetInt32(out var c) ? c : 0,
                ServerVersion = root.TryGetProperty("version", out var v) ? v.GetString() : null,
                Description = "Found on your network",
                IsLanDiscovered = true,
            };
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal static SavedServerEntry MapFromCore(HNMO.ClientLauncher.Core.SavedServerEntry core) =>
        new()
        {
            ServerId = core.ServerId,
            Name = core.Name,
            Host = core.Host,
            Port = core.Port,
            WebsiteUrl = core.WebsiteUrl,
            SelectedSeason = core.SelectedSeason,
            Status = core.Status,
            Description = core.Tagline ?? (core.IsLanDiscovered ? "Local server on this PC" : string.Empty),
            IsLanDiscovered = core.IsLanDiscovered,
            IsPublicDirectory = core.IsPublicDirectory,
        };
}
