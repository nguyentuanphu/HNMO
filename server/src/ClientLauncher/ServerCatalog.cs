// <copyright file="ServerCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// A season endpoint offered by an HNMO server.
/// </summary>
public sealed class ServerSeasonOption
{
    /// <summary>Gets or sets the season id (e.g. <c>s6</c> or <c>s9</c>).</summary>
    public string Id { get; set; } = "s6";

    /// <summary>Gets or sets the display name.</summary>
    public string Name { get; set; } = "Season 6.3";

    /// <summary>Gets or sets the connect server port.</summary>
    public int Port { get; set; } = 44406;

    /// <summary>Gets or sets a value indicating whether the realm is online.</summary>
    public bool Online { get; set; } = true;
}

/// <summary>
/// A structured news or announcement item returned by <c>/api/website/launcher-info</c>.
/// </summary>
public sealed class ServerNoticeItem
{
    /// <summary>Gets or sets the notice kind in English.</summary>
    public string Kind { get; set; } = "News";

    /// <summary>Gets or sets the notice kind in Vietnamese.</summary>
    public string KindVi { get; set; } = "Tin tức";

    /// <summary>Gets or sets the notice headline in English.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the notice headline in Vietnamese.</summary>
    public string TitleVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the notice summary in English.</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>Gets or sets the notice summary in Vietnamese.</summary>
    public string SummaryVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the ISO 8601 publish timestamp.</summary>
    public string PublishedAt { get; set; } = string.Empty;

    /// <summary>Gets the localized kind label for the given language.</summary>
    /// <param name="language">UI language (<c>en</c> or <c>vi</c>).</param>
    /// <returns>The localized kind text.</returns>
    public string GetKind(string language) =>
        string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(this.KindVi)
            ? this.KindVi
            : (string.IsNullOrWhiteSpace(this.Kind) ? "News" : this.Kind);

    /// <summary>Gets the localized headline for the given language.</summary>
    /// <param name="language">UI language (<c>en</c> or <c>vi</c>).</param>
    /// <returns>The localized headline.</returns>
    public string GetTitle(string language) =>
        string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(this.TitleVi)
            ? this.TitleVi
            : this.Title;

    /// <summary>Gets the localized summary for the given language.</summary>
    /// <param name="language">UI language (<c>en</c> or <c>vi</c>).</param>
    /// <returns>The localized summary.</returns>
    public string GetSummary(string language) =>
        string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(this.SummaryVi)
            ? this.SummaryVi
            : this.Summary;
}

/// <summary>
/// Sanitized support and community URLs advertised by a server.
/// </summary>
public sealed class ServerSupportLinks
{
    /// <summary>Gets or sets the external HTTPS website link.</summary>
    public string WebsiteUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Discord invite URL.</summary>
    public string DiscordUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Zalo group/contact URL.</summary>
    public string ZaloUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Facebook page URL.</summary>
    public string FacebookUrl { get; set; } = string.Empty;
}

/// <summary>
/// A server entry shown in the launcher's server list.
/// </summary>
public sealed class SavedServerEntry
{
    /// <summary>Gets or sets the stable server identifier.</summary>
    public string ServerId { get; set; } = string.Empty;

    /// <summary>Gets or sets the server display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the game connect host.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>Gets or sets the game connect port.</summary>
    public int Port { get; set; } = 44406;

    /// <summary>Gets or sets the server website URL.</summary>
    public string? WebsiteUrl { get; set; }

    /// <summary>Gets or sets optional failover website URLs advertised by the server for multi-node fallback.</summary>
    public List<string> FailoverUrls { get; set; } = [];

    /// <summary>Gets or sets the server logo URL.</summary>
    public string? LogoUrl { get; set; }

    /// <summary>Gets or sets the short server description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets recent news lines.</summary>
    public List<string> News { get; set; } = new();

    /// <summary>Gets or sets structured news/notice feed items.</summary>
    public List<ServerNoticeItem> Notices { get; set; } = new();

    /// <summary>Gets or sets the server theme identifier.</summary>
    public string Theme { get; set; } = "classic";

    /// <summary>Gets or sets sanitized support and community links.</summary>
    public ServerSupportLinks Support { get; set; } = new();

    /// <summary>Gets or sets status: <c>online</c>, <c>maintenance</c>, or <c>offline</c>.</summary>
    public string Status { get; set; } = "offline";

    /// <summary>Gets or sets an optional maintenance message (e.g. <c>back at 21:00</c>).</summary>
    public string MaintenanceNote { get; set; } = string.Empty;

    /// <summary>Gets or sets online player count.</summary>
    public int PlayersOnline { get; set; }

    /// <summary>Gets or sets measured TCP ping in milliseconds, or null if unreachable.</summary>
    public int? PingMs { get; set; }

    /// <summary>Gets or sets when the player last launched this server.</summary>
    public DateTimeOffset? LastPlayedUtc { get; set; }

    /// <summary>Gets or sets the season id last launched on this server.</summary>
    public string? LastPlayedSeason { get; set; }

    /// <summary>Gets or sets the selected season id (<c>s6</c> / <c>s9</c>).</summary>
    public string SelectedSeason { get; set; } = "s6";

    /// <summary>Gets or sets available seasons on this server.</summary>
    public List<ServerSeasonOption> Seasons { get; set; } = new();

    /// <summary>Gets or sets the game version required by the server.</summary>
    public string? ServerVersion { get; set; }

    /// <summary>Gets or sets a value indicating whether this entry was discovered on LAN.</summary>
    public bool IsLanDiscovered { get; set; }

    /// <summary>Gets the stable key used for credential storage and deduplication.</summary>
    public string Key => !string.IsNullOrWhiteSpace(this.ServerId)
        ? this.ServerId
        : $"{this.Host.ToLowerInvariant()}:{this.Port}";

    /// <summary>
    /// Returns candidate base URLs ordered primary first, followed by deduplicated valid <see cref="FailoverUrls"/>.
    /// Enforces HTTPS (loopback HTTP only when <paramref name="allowLoopbackHttp"/> is <see langword="true"/>),
    /// rejects userinfo/query/fragment/non-root paths, and blocks private/link-local/metadata IP addresses.
    /// </summary>
    /// <param name="allowLoopbackHttp">Whether loopback HTTP/HTTPS origins are permitted.</param>
    /// <returns>Ordered list of trimmed base URLs without trailing slashes.</returns>
    public IReadOnlyList<string> BuildCandidateBaseUrls(bool allowLoopbackHttp = false)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string? raw)
        {
            if (!IsValidFailoverUrl(raw, allowLoopbackHttp))
            {
                return;
            }

            var trimmed = raw!.Trim().TrimEnd('/');
            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        TryAdd(this.WebsiteUrl);
        if (this.FailoverUrls is { Count: > 0 })
        {
            foreach (var failover in this.FailoverUrls)
            {
                TryAdd(failover);
            }
        }

        return result;
    }

    /// <summary>
    /// Validates a failover/website base URL for the launcher: requires HTTPS (loopback HTTP only when opted in),
    /// rejects credentials/query/fragment/non-root paths, and blocks private, link-local, unspecified, multicast, and metadata IPs.
    /// </summary>
    /// <param name="rawUrl">The candidate URL string.</param>
    /// <param name="allowLoopbackHttp">Whether loopback HTTP/HTTPS hosts (<c>localhost</c>, <c>127.0.0.1</c>, <c>::1</c>) are permitted.</param>
    /// <returns><see langword="true"/> when the URL is valid and safe.</returns>
    public static bool IsValidFailoverUrl(string? rawUrl, bool allowLoopbackHttp = false)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        var trimmed = rawUrl.Trim();
        if (trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || uri.AbsolutePath != "/")
        {
            return false;
        }

        var host = uri.Host.Trim('[', ']');
        if (string.IsNullOrWhiteSpace(host)
            || string.Equals(host, "metadata.google.internal", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "metadata.azure.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var isLoopbackHost = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
        if (IPAddress.TryParse(host, out var ip))
        {
            if (ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }

            if (IPAddress.IsLoopback(ip))
            {
                isLoopbackHost = true;
            }
            else if (IsDisallowedFailoverAddress(ip))
            {
                return false;
            }
        }

        if (isLoopbackHost && !allowLoopbackHttp)
        {
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        return allowLoopbackHttp && uri.Scheme == Uri.UriSchemeHttp && isLoopbackHost;
    }

    private static bool IsDisallowedFailoverAddress(IPAddress ip)
    {
        if (ip.Equals(IPAddress.Any)
            || ip.Equals(IPAddress.IPv6Any)
            || ip.Equals(IPAddress.Broadcast)
            || ip.IsIPv6LinkLocal
            || ip.IsIPv6SiteLocal
            || ip.IsIPv6Multicast)
        {
            return true;
        }

        var bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork && bytes.Length == 4)
        {
            return bytes[0] == 0
                || bytes[0] == 10
                || bytes[0] == 127
                || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
                || (bytes[0] == 169 && bytes[1] == 254)
                || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || bytes[0] >= 224;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6 && bytes.Length == 16)
        {
            return (bytes[0] & 0xFE) == 0xFC;
        }

        return false;
    }

    /// <summary>
    /// Returns structured notices, falling back to synthesized items from <see cref="News"/> when cached offline.
    /// </summary>
    /// <returns>The list of notice items.</returns>
    public IReadOnlyList<ServerNoticeItem> GetEffectiveNotices()
    {
        if (this.Notices.Count > 0)
        {
            return this.Notices;
        }

        return this.News
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => new ServerNoticeItem
            {
                Kind = "News",
                KindVi = "Tin tức",
                Title = line.Trim(),
                TitleVi = line.Trim(),
                Summary = line.Trim(),
                SummaryVi = line.Trim(),
            })
            .ToArray();
    }
}

/// <summary>
/// Persists and refreshes the multi-server catalog for the launcher.
/// </summary>
public static class ServerCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    /// <summary>Gets the default catalog path under <c>%LocalAppData%\HNMO\servers.json</c>.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HNMO",
        "servers.json");

    /// <summary>Loads saved servers from <paramref name="path"/>.</summary>
    public static List<SavedServerEntry> Load(string? path = null)
    {
        var target = path ?? DefaultPath;
        try
        {
            if (!File.Exists(target))
            {
                return new List<SavedServerEntry>();
            }

            var json = File.ReadAllText(target, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<SavedServerEntry>>(json, JsonOptions) ?? new List<SavedServerEntry>();
        }
        catch (Exception)
        {
            return new List<SavedServerEntry>();
        }
    }

    /// <summary>Saves the server list to <paramref name="path"/>.</summary>
    public static void Save(IReadOnlyList<SavedServerEntry> entries, string? path = null)
    {
        var target = path ?? DefaultPath;
        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(target, JsonSerializer.Serialize(entries, JsonOptions), Encoding.UTF8);
    }

    /// <summary>Inserts or updates a server from an <c>hnmo://join?...</c> link.</summary>
    public static SavedServerEntry UpsertFromJoin(IList<SavedServerEntry> list, JoinRequest join)
    {
        var existing = list.FirstOrDefault(s =>
            (!string.IsNullOrWhiteSpace(join.ServerId) && string.Equals(s.ServerId, join.ServerId, StringComparison.OrdinalIgnoreCase))
            || (string.Equals(s.Host, join.Host, StringComparison.OrdinalIgnoreCase) && s.Port == join.Port));

        if (existing is null)
        {
            existing = new SavedServerEntry
            {
                ServerId = join.ServerId ?? string.Empty,
                Name = join.Name,
                Host = join.Host,
                Port = join.Port,
                WebsiteUrl = join.WebsiteUrl,
                SelectedSeason = join.Season,
            };
            list.Add(existing);
        }
        else
        {
            existing.Name = string.IsNullOrWhiteSpace(join.Name) ? existing.Name : join.Name;
            existing.Host = join.Host;
            existing.Port = join.Port;
            existing.SelectedSeason = join.Season;
            if (!string.IsNullOrWhiteSpace(join.WebsiteUrl))
            {
                existing.WebsiteUrl = join.WebsiteUrl;
            }
        }

        return existing;
    }

    /// <summary>Imports a bundled <see cref="HostProfile"/> if not already in the list.</summary>
    public static SavedServerEntry UpsertFromHostProfile(IList<SavedServerEntry> list, HostProfile profile)
    {
        var existing = list.FirstOrDefault(s =>
            string.Equals(s.Host, profile.Host, StringComparison.OrdinalIgnoreCase) && s.Port == profile.Port);
        if (existing is not null)
        {
            return existing;
        }

        var entry = new SavedServerEntry
        {
            Name = profile.DisplayName,
            Host = profile.Host,
            Port = profile.Port,
            Description = "Bundled server profile",
        };
        list.Add(entry);
        return entry;
    }

    /// <summary>Fetches live launcher metadata from <c>&lt;websiteUrl&gt;/api/website/launcher-info</c>.</summary>
    public static async Task<SavedServerEntry?> FetchLauncherInfoAsync(
        HttpClient httpClient,
        string websiteUrl,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(websiteUrl.Trim(), UriKind.Absolute, out var baseUri))
        {
            if (!Uri.TryCreate("http://" + websiteUrl.Trim(), UriKind.Absolute, out baseUri))
            {
                return null;
            }
        }

        var infoUri = new Uri(baseUri, "/api/website/launcher-info");
        using var response = await httpClient.GetAsync(infoUri, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var entry = new SavedServerEntry
        {
            ServerId = root.TryGetProperty("serverId", out var sid) ? sid.GetString() ?? string.Empty : string.Empty,
            Name = root.TryGetProperty("name", out var n) ? n.GetString() ?? baseUri.Host : baseUri.Host,
            Host = baseUri.Host,
            Port = root.TryGetProperty("connectPort", out var cp) && cp.TryGetInt32(out var p) ? p : 44406,
            WebsiteUrl = baseUri.GetLeftPart(UriPartial.Authority),
            LogoUrl = ResolveLogoUrl(baseUri, root.TryGetProperty("logoUrl", out var l) ? l.GetString() : null),
            Description = root.TryGetProperty("description", out var d) ? d.GetString() ?? string.Empty : string.Empty,
            Status = root.TryGetProperty("status", out var st) ? st.GetString() ?? "online" : "online",
            MaintenanceNote = root.TryGetProperty("maintenanceNote", out var mn) ? mn.GetString() ?? string.Empty : string.Empty,
            PlayersOnline = root.TryGetProperty("playersOnline", out var po) && po.TryGetInt32(out var count) ? count : 0,
            ServerVersion = root.TryGetProperty("version", out var v) ? v.GetString() : null,
        };

        if (root.TryGetProperty("news", out var newsArr) && newsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in newsArr.EnumerateArray())
            {
                var line = item.GetString();
                if (!string.IsNullOrWhiteSpace(line))
                {
                    entry.News.Add(line);
                }
            }
        }

        if (root.TryGetProperty("notices", out var noticesArr) && noticesArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in noticesArr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var title = item.TryGetProperty("title", out var tEl) ? tEl.GetString() ?? string.Empty : string.Empty;
                var titleVi = item.TryGetProperty("titleVi", out var tvEl) ? tvEl.GetString() ?? title : title;
                var summary = item.TryGetProperty("summary", out var sEl) ? sEl.GetString() ?? title : title;
                var summaryVi = item.TryGetProperty("summaryVi", out var svEl) ? svEl.GetString() ?? summary : summary;
                if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(titleVi))
                {
                    continue;
                }

                entry.Notices.Add(new ServerNoticeItem
                {
                    Kind = item.TryGetProperty("kind", out var kEl) ? kEl.GetString() ?? "News" : "News",
                    KindVi = item.TryGetProperty("kindVi", out var kvEl) ? kvEl.GetString() ?? "Tin tức" : "Tin tức",
                    Title = title,
                    TitleVi = titleVi,
                    Summary = summary,
                    SummaryVi = summaryVi,
                    PublishedAt = item.TryGetProperty("publishedAt", out var paEl) ? paEl.GetString() ?? string.Empty : string.Empty,
                });
            }
        }

        if (root.TryGetProperty("theme", out var themeEl) && themeEl.ValueKind == JsonValueKind.String)
        {
            entry.Theme = themeEl.GetString() ?? "classic";
        }

        if (root.TryGetProperty("support", out var supEl) && supEl.ValueKind == JsonValueKind.Object)
        {
            entry.Support = new ServerSupportLinks
            {
                WebsiteUrl = SafeHttps(supEl, "websiteUrl"),
                DiscordUrl = SafeHttps(supEl, "discordUrl"),
                ZaloUrl = SafeHttps(supEl, "zaloUrl"),
                FacebookUrl = SafeHttps(supEl, "facebookUrl"),
            };
        }

        if (root.TryGetProperty("seasons", out var seasonsArr) && seasonsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in seasonsArr.EnumerateArray())
            {
                entry.Seasons.Add(new ServerSeasonOption
                {
                    Id = item.TryGetProperty("id", out var id) ? id.GetString() ?? "s6" : "s6",
                    Name = item.TryGetProperty("name", out var sn) ? sn.GetString() ?? "Season 6.3" : "Season 6.3",
                    Port = item.TryGetProperty("port", out var sp) && sp.TryGetInt32(out var sport) ? sport : entry.Port,
                    Online = item.TryGetProperty("online", out var on) && on.ValueKind == JsonValueKind.True,
                });
            }
        }

        SynchronizeSelectedSeasonPort(entry);

        return entry;
    }

    /// <summary>Synchronizes <see cref="SavedServerEntry.SelectedSeason"/> and <see cref="SavedServerEntry.Port"/> with the active season selection.</summary>
    /// <param name="entry">The saved server entry to update.</param>
    /// <returns><see langword="true"/> when <see cref="SavedServerEntry.Port"/> changed.</returns>
    public static bool SynchronizeSelectedSeasonPort(SavedServerEntry entry)
    {
        var previousPort = entry.Port;
        var (preferredId, preferredPort) = ResolvePreferredSeason(entry);
        entry.SelectedSeason = preferredId;
        if (preferredPort > 0)
        {
            entry.Port = preferredPort;
        }

        return entry.Port != previousPort;
    }

    /// <summary>Applies refreshed website metadata onto a saved server entry while synchronizing the active season port.</summary>
    /// <param name="target">The saved server entry to update.</param>
    /// <param name="live">The freshly fetched server details.</param>
    /// <returns><see langword="true"/> when <see cref="SavedServerEntry.Port"/> changed.</returns>
    public static bool ApplyLauncherInfo(SavedServerEntry target, SavedServerEntry live)
    {
        var previousPort = target.Port;
        target.ServerId = string.IsNullOrWhiteSpace(live.ServerId) ? target.ServerId : live.ServerId;
        target.Name = live.Name;
        target.Description = live.Description;
        target.News = live.News;
        target.Notices = live.Notices;
        target.Theme = live.Theme;
        target.Support = live.Support;
        target.Status = live.Status;
        target.MaintenanceNote = live.MaintenanceNote;
        target.PlayersOnline = live.PlayersOnline;
        target.ServerVersion = live.ServerVersion;
        target.LogoUrl = live.LogoUrl;
        target.Seasons = live.Seasons;
        if (target.Seasons.Count == 0 && live.Port > 0)
        {
            target.Port = live.Port;
        }

        SynchronizeSelectedSeasonPort(target);
        return target.Port != previousPort;
    }

    /// <summary>
    /// Resolves a server-supplied <c>logoUrl</c> against <paramref name="baseUri"/>, accepting only safe
    /// <c>https://</c> or loopback <c>http://</c> URLs without credentials.
    /// </summary>
    /// <param name="baseUri">The host website base URI.</param>
    /// <param name="rawLogoUrl">The raw <c>logoUrl</c> value returned by <c>/api/website/launcher-info</c>.</param>
    /// <returns>An absolute <c>https://</c> or loopback <c>http://</c> URL, or <c>null</c> when empty or unsafe.</returns>
    public static string? ResolveLogoUrl(Uri baseUri, string? rawLogoUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        if (string.IsNullOrWhiteSpace(rawLogoUrl))
        {
            return null;
        }

        var trimmed = rawLogoUrl.Trim();
        if (trimmed.Length > 500
            || trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            || trimmed.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        Uri? candidate;
        if (trimmed.StartsWith("/", StringComparison.Ordinal))
        {
            if (trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                return null;
            }

            if (!Uri.TryCreate(baseUri, trimmed, out candidate)
                || !string.Equals(candidate.Authority, baseUri.Authority, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }
        else if (!Uri.TryCreate(trimmed, UriKind.Absolute, out candidate))
        {
            return null;
        }

        if (!string.IsNullOrEmpty(candidate.UserInfo))
        {
            return null;
        }

        var isLocalHttp = candidate.Scheme == Uri.UriSchemeHttp
            && (candidate.IsLoopback || string.Equals(candidate.Host, "localhost", StringComparison.OrdinalIgnoreCase));
        return candidate.Scheme == Uri.UriSchemeHttps || isLocalHttp
            ? candidate.AbsoluteUri
            : null;
    }

    /// <summary>Resolves the effective season id and connect port, preferring an online season when Season 6.3 is absent or off.</summary>
    public static (string SeasonId, int Port) ResolvePreferredSeason(SavedServerEntry entry)
    {
        if (entry.Seasons.Count == 0)
        {
            return (string.IsNullOrWhiteSpace(entry.SelectedSeason) ? "s6" : entry.SelectedSeason, entry.Port);
        }

        var selected = entry.Seasons.FirstOrDefault(s => string.Equals(s.Id, entry.SelectedSeason, StringComparison.OrdinalIgnoreCase));
        if (selected is { Online: true })
        {
            return (selected.Id, selected.Port > 0 ? selected.Port : entry.Port);
        }

        var online = entry.Seasons.FirstOrDefault(s => s.Online);
        var chosen = online ?? selected ?? entry.Seasons[0];
        return (chosen.Id, chosen.Port > 0 ? chosen.Port : entry.Port);
    }

    /// <summary>Measures TCP connect latency in milliseconds, or null if unreachable.</summary>
    public static async Task<int?> MeasurePingAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(host) || port is < 1 or > 65535)
        {
            return null;
        }

        try
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(1500));
            var sw = Stopwatch.StartNew();
            await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            sw.Stop();
            return (int)Math.Max(1, sw.ElapsedMilliseconds);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string SafeHttps(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var val) || val.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        var raw = val.GetString()?.Trim();
        return !string.IsNullOrWhiteSpace(raw)
            && Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && string.IsNullOrEmpty(uri.UserInfo)
            ? uri.AbsoluteUri
            : string.Empty;
    }
}
