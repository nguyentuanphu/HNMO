// <copyright file="LanServerDiscovery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Discovers HNMO servers on the local network using a lightweight UDP broadcast probe.
/// </summary>
public static class LanServerDiscovery
{
    /// <summary>UDP port used for LAN server discovery.</summary>
    public const int DiscoveryPort = 44409;

    /// <summary>Probe payload sent by the launcher.</summary>
    public const string ProbePayload = "HNMO-DISCOVER-V1";

    /// <summary>Broadcasts a discovery probe and collects responding servers within <paramref name="timeout"/>.</summary>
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
            await udp.SendAsync(probeBytes, probeBytes.Length, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort)).ConfigureAwait(false);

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

    /// <summary>Parses a LAN discovery beacon JSON payload.</summary>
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

            var port = root.TryGetProperty("connectPort", out var cp) && cp.TryGetInt32(out var p) ? p : 44406;
            var webPort = root.TryGetProperty("webPort", out var wp) && wp.TryGetInt32(out var w) ? w : 8080;
            entry = new SavedServerEntry
            {
                ServerId = root.TryGetProperty("serverId", out var sid) ? sid.GetString() ?? string.Empty : string.Empty,
                Name = name!,
                Host = senderIp,
                Port = port,
                WebsiteUrl = $"http://{senderIp}:{webPort}",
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
}
