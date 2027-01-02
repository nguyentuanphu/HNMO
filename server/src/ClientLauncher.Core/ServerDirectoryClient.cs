// <copyright file="ServerDirectoryClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Fetches and strictly validates public community servers from the Hub directory
/// (<c>GET /api/directory/servers</c>).
/// </summary>
public static class ServerDirectoryClient
{
    /// <summary>
    /// Default Hub directory endpoint URL.
    /// </summary>
    public const string DefaultDirectoryUrl = "https://hnmo.au/api/directory/servers";

    /// <summary>
    /// Maximum timeout for directory fetch so offline launches remain responsive.
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(4000);

    /// <summary>
    /// Fetches public servers from the Hub directory, rejecting any entry with an invalid or
    /// SSRF-unsafe <c>host</c>, <c>port</c>, or <c>websiteUrl</c>.
    /// </summary>
    /// <param name="httpClient">HTTP client to use.</param>
    /// <param name="directoryUrl">Optional directory URL override (defaults to <see cref="DefaultDirectoryUrl"/>).</param>
    /// <param name="timeout">Optional request timeout (defaults to 4000ms).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>List of validated public <see cref="SavedServerEntry"/> items.</returns>
    public static async Task<IReadOnlyList<SavedServerEntry>> FetchPublicServersAsync(
        HttpClient httpClient,
        string? directoryUrl = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        var targetUrl = string.IsNullOrWhiteSpace(directoryUrl) ? DefaultDirectoryUrl : directoryUrl.Trim();
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri) ||
            (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
        {
            return Array.Empty<SavedServerEntry>();
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout ?? DefaultTimeout);

        try
        {
            using var response = await httpClient.GetAsync(uri, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Array.Empty<SavedServerEntry>();
            }

            var json = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            return ParseDirectoryResponse(json);
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or JsonException)
        {
            return Array.Empty<SavedServerEntry>();
        }
    }

    /// <summary>
    /// Parses a Hub directory JSON payload into validated <see cref="SavedServerEntry"/> entries.
    /// </summary>
    /// <param name="json">Raw JSON response string.</param>
    /// <returns>Validated public directory entries.</returns>
    public static IReadOnlyList<SavedServerEntry> ParseDirectoryResponse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<SavedServerEntry>();
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            JsonElement arrayElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                arrayElement = root;
            }
            else if (root.ValueKind == JsonValueKind.Object &&
                     root.TryGetProperty("servers", out var serversProp) &&
                     serversProp.ValueKind == JsonValueKind.Array)
            {
                arrayElement = serversProp;
            }
            else
            {
                return Array.Empty<SavedServerEntry>();
            }

            var entries = new List<SavedServerEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in arrayElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var entry = TryValidatePublicEntry(item);
                if (entry is not null && seen.Add(entry.GetStableKey()))
                {
                    entries.Add(entry);
                }
            }

            return entries;
        }
        catch (JsonException)
        {
            return Array.Empty<SavedServerEntry>();
        }
    }

    /// <summary>
    /// Validates a single public directory JSON object, rejecting private/loopback/link-local SSRF targets
    /// and non-http/https <c>websiteUrl</c> schemes.
    /// </summary>
    /// <param name="item">JSON object element.</param>
    /// <returns>Validated <see cref="SavedServerEntry"/>, or <c>null</c> if invalid.</returns>
    public static SavedServerEntry? TryValidatePublicEntry(JsonElement item)
    {
        var rawHost = item.TryGetProperty("host", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() : null;
        var host = GameLauncher.ValidateClientHost(rawHost);
        if (host is null || IsPrivateOrLoopbackOrLinkLocalHost(host))
        {
            return null;
        }

        var port = item.TryGetProperty("connectPort", out var cp) && cp.TryGetInt32(out var p) ? p
            : (item.TryGetProperty("port", out var pEl) && pEl.TryGetInt32(out var p2) ? p2 : 44406);
        if (port is < 1 or > 65535)
        {
            return null;
        }

        string? websiteUrl = null;
        if (item.TryGetProperty("websiteUrl", out var w) && w.ValueKind == JsonValueKind.String)
        {
            var rawSite = w.GetString();
            if (!string.IsNullOrWhiteSpace(rawSite))
            {
                if (!Uri.TryCreate(rawSite.Trim(), UriKind.Absolute, out var siteUri) ||
                    (!string.Equals(siteUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                     !string.Equals(siteUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)) ||
                    IsPrivateOrLoopbackOrLinkLocalHost(siteUri.Host))
                {
                    return null;
                }

                websiteUrl = siteUri.GetLeftPart(UriPartial.Authority);
            }
        }

        var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString())
            ? n.GetString()!.Trim()
            : host;

        var seasonKeys = new List<string>();
        if (item.TryGetProperty("seasons", out var seasonsArr) && seasonsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var sEl in seasonsArr.EnumerateArray())
            {
                if (sEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(sEl.GetString()))
                {
                    var norm = UriSchemeRegistrar.NormalizeSeason(sEl.GetString());
                    if (!seasonKeys.Contains(norm, StringComparer.OrdinalIgnoreCase))
                    {
                        seasonKeys.Add(norm);
                    }
                }
            }
        }

        if (seasonKeys.Count == 0 && item.TryGetProperty("season", out var s) && s.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(s.GetString()))
        {
            seasonKeys.Add(UriSchemeRegistrar.NormalizeSeason(s.GetString()));
        }

        var season = seasonKeys.Count > 0 ? seasonKeys[0] : UriSchemeRegistrar.NormalizeSeason(null);
        var fallbackSeasons = ServerCatalog.BuildOfflineFallbackSeasons(port, season, status);
        var seasons = seasonKeys.Count > 0
            ? fallbackSeasons.FindAll(opt => seasonKeys.Contains(UriSchemeRegistrar.NormalizeSeason(opt.Key), StringComparer.OrdinalIgnoreCase))
            : fallbackSeasons;
        if (seasons.Count == 0)
        {
            seasons = fallbackSeasons;
        }

        var serverId = item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(idEl.GetString())
            ? idEl.GetString()!.Trim()
            : (item.TryGetProperty("serverId", out var sid) && sid.ValueKind == JsonValueKind.String
                ? sid.GetString()?.Trim() ?? string.Empty
                : string.Empty);

        var status = item.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String
            ? st.GetString() ?? "online"
            : "online";

        var tagline = item.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(d.GetString())
            ? d.GetString()!.Trim()
            : (item.TryGetProperty("region", out var r) && r.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(r.GetString())
                ? r.GetString()!.Trim()
                : null);

        return new SavedServerEntry
        {
            ServerId = serverId,
            Name = name,
            Host = host,
            Port = port,
            WebsiteUrl = websiteUrl,
            SelectedSeason = season,
            Status = status,
            Tagline = tagline,
            IsPublicDirectory = true,
            Seasons = seasons,
        };
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="host"/> is loopback, unspecified, RFC1918 private,
    /// or link-local/metadata (<c>169.254.0.0/16</c>, <c>fe80::/10</c>).
    /// </summary>
    /// <param name="host">Hostname or IP address.</param>
    /// <returns><c>true</c> if private/loopback/link-local; otherwise <c>false</c>.</returns>
    public static bool IsPrivateOrLoopbackOrLinkLocalHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return true;
        }

        var trimmed = host.Trim().Trim('[', ']');
        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!IPAddress.TryParse(trimmed, out var ip))
        {
            return false;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
        {
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            return bytes[0] == 10 ||
                   bytes[0] == 127 ||
                   bytes[0] == 0 ||
                   (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                   (bytes[0] == 192 && bytes[1] == 168) ||
                   (bytes[0] == 169 && bytes[1] == 254);
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast;
        }

        return false;
    }
}
