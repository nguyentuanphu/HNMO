// <copyright file="LanServerDiscovery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Discovers local-network HNMO servers via UDP broadcast probe on port <c>44409</c> (<c>HNMO-DISCOVER-V1</c>).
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
    /// Broadcasts a LAN discovery probe and collects server announcements until <paramref name="timeout"/> elapses.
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
            var broadcastEndpoint = new IPEndPoint(IPAddress.Broadcast, DiscoveryPort);
            await udp.SendAsync(probeBytes, broadcastEndpoint, cancellationToken).ConfigureAwait(false);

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

            var rawHost = root.TryGetProperty("host", out var hostEl) && hostEl.ValueKind == JsonValueKind.String
                ? hostEl.GetString()
                : remoteAddress.ToString();
            var host = GameLauncher.ValidateClientHost(rawHost) ?? remoteAddress.ToString();

            var port = root.TryGetProperty("port", out var portEl) && portEl.TryGetInt32(out var parsedPort) && parsedPort is >= 1 and <= 65535
                ? parsedPort
                : 44406;

            var name = root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(nameEl.GetString())
                ? nameEl.GetString()!.Trim()
                : $"LAN ({host})";

            var websiteUrl = root.TryGetProperty("websiteUrl", out var urlEl) && urlEl.ValueKind == JsonValueKind.String
                ? ServerCatalog.NormalizeWebsiteOrigin(urlEl.GetString())
                : null;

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
                Seasons = ServerCatalog.BuildOfflineFallbackSeasons(port, season, "online"),
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
