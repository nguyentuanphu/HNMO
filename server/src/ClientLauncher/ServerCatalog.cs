// <copyright file="ServerCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;

/// <summary>
/// A season endpoint offered by an HNMO server.
/// </summary>
public sealed class ServerSeasonOption
{
    /// <summary>Gets or sets the season id (e.g. <c>s6</c>, <c>s9</c>, or <c>classic</c>).</summary>
    public string Id { get; set; } = "s6";

    /// <summary>Gets or sets the display name.</summary>
    public string Name { get; set; } = "Season 6.3";

    /// <summary>Gets or sets the short realm badge (e.g. <c>S6.3</c>, <c>S9</c>, <c>Arena</c>, <c>Classic</c>).</summary>
    public string Badge { get; set; } = "S6.3";

    /// <summary>Gets or sets the connect server port.</summary>
    public int Port { get; set; } = 44406;

    /// <summary>Gets or sets a value indicating whether the realm is online.</summary>
    public bool Online { get; set; } = true;

    /// <summary>Gets or sets the optional English realm summary.</summary>
    public string DescriptionEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional Vietnamese realm summary.</summary>
    public string DescriptionVi { get; set; } = string.Empty;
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

    /// <summary>Gets or sets the server logo URL.</summary>
    public string? LogoUrl { get; set; }

    /// <summary>Gets or sets the optional brand accent hex color (<c>#RRGGBB</c>).</summary>
    public string? AccentColor { get; set; }

    /// <summary>Gets or sets the optional brand background hex color (<c>#RRGGBB</c>).</summary>
    public string? BackgroundColor { get; set; }

    /// <summary>Gets or sets the optional brand panel hex color (<c>#RRGGBB</c>).</summary>
    public string? PanelColor { get; set; }

    /// <summary>Gets or sets the optional brand text hex color (<c>#RRGGBB</c>).</summary>
    public string? TextColor { get; set; }

    /// <summary>Gets or sets the short server description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets recent news lines.</summary>
    public List<string> News { get; set; } = new();

    /// <summary>Gets or sets structured news/notice feed items.</summary>
    public List<ServerNoticeItem> Notices { get; set; } = new();

    /// <summary>Gets or sets the addresses for phones, as the server told them last. They aren't saved: they change with the network.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<HNMO.ClientLauncher.Core.PhonePlayAddress> PhonePlay { get; set; } = new();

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

    /// <summary>Gets or sets a value indicating whether the server's website endpoint failed to answer on the last check.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool WebsiteUnreachable { get; set; }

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

    /// <summary>Gets or sets a value indicating whether this entry came from the Hub public directory.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsPublicDirectory { get; set; }

    /// <summary>Gets or sets values of a newer launcher, which are kept as they are.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? MoreValues { get; set; }

    /// <summary>Gets the stable key used for deduplication.</summary>
    public string Key => !string.IsNullOrWhiteSpace(this.ServerId)
        ? $"{this.ServerId}@{this.GetCredentialKey()}"
        : this.GetCredentialKey();

    /// <summary>
    /// Gets the key of the saved login: the website which gets the password and the host which gets the game login.
    /// Anybody can write a link with a website that is known and a host of their own, so both count.
    /// </summary>
    /// <returns>The key.</returns>
    public string GetCredentialKey() => HNMO.ClientLauncher.Core.ServerCatalog.GetCredentialKey(this.Host, this.Port, this.WebsiteUrl);

    /// <summary>Gets the key under which 1.0.9 and older launchers saved a login. It is only for finding such a login.</summary>
    /// <returns>The old key.</returns>
    public string GetLegacyCredentialKey() =>
        !string.IsNullOrWhiteSpace(this.ServerId)
            ? this.ServerId.Trim()
            : $"{this.Host.Trim().ToLowerInvariant()}:{this.Port}";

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
    /// <summary>Environment variable name overriding the launcher user-data directory during tests.</summary>
    internal const string TestUserDataDirectoryEnvVar = "HNMO_TEST_USER_DATA_DIR";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    /// <summary>Gets the default catalog path under <see cref="GetUserDataDirectory"/> (<c>servers.json</c>).</summary>
    public static string DefaultPath => Path.Combine(GetUserDataDirectory(), "servers.json");

    /// <summary>Gets or sets an in-process user-data directory override for tests.</summary>
    internal static string? UserDataDirectoryOverrideForTests { get; set; }

    /// <summary>Loads saved servers from <paramref name="path"/>, without entries which name no host.</summary>
    /// <param name="path">The file, or null for the player's own list.</param>
    /// <param name="onlyLook">True for a reader which never saves the list.</param>
    public static List<SavedServerEntry> Load(string? path = null, bool onlyLook = false)
    {
        _ = UserFile.ReadJson<List<SavedServerEntry>>(path ?? DefaultPath, JsonOptions, out var entries, onlyLook);
        return KeepValid(entries);
    }

    /// <summary>
    /// Saves the server list to <paramref name="path"/>. A list which could not be read before is kept as a copy. If it
    /// was only busy and can be read now, its servers are added to <paramref name="entries"/>, so that none is lost.
    /// </summary>
    public static void Save(IList<SavedServerEntry> entries, string? path = null)
    {
        var file = path ?? DefaultPath;
        if (!entries.IsReadOnly && UserFile.TryReadMissedJson<List<SavedServerEntry>>(file, JsonOptions, out var missed))
        {
            foreach (var entry in KeepValid(missed))
            {
                if (entries.FirstOrDefault(e => IsSameServer(e, entry)) is { } current)
                {
                    TakeOver(current, entry);
                }
                else
                {
                    entries.Add(entry);
                }
            }
        }

        UserFile.WriteJson(file, entries, JsonOptions);
    }

    private static List<SavedServerEntry> KeepValid(List<SavedServerEntry>? entries) =>
        entries?.Where(e => !string.IsNullOrWhiteSpace(e?.Host)).ToList() ?? new List<SavedServerEntry>();

    // The port follows the chosen realm, so a server without an id is also known by the ports of its realms.
    private static bool IsSameServer(SavedServerEntry a, SavedServerEntry b)
    {
        if (!string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (a.Port != b.Port && !HasRealmPort(a, b.Port) && !HasRealmPort(b, a.Port))
        {
            return false;
        }

        var originA = HNMO.ClientLauncher.Core.ServerCatalog.NormalizeWebsiteOrigin(a.WebsiteUrl);
        var originB = HNMO.ClientLauncher.Core.ServerCatalog.NormalizeWebsiteOrigin(b.WebsiteUrl);
        if (originA is not null && originB is not null && !string.Equals(originA, originB, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(a.ServerId) && !string.IsNullOrWhiteSpace(b.ServerId))
        {
            return string.Equals(a.ServerId, b.ServerId, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private static bool HasRealmPort(SavedServerEntry entry, int port) => entry.Seasons?.Any(s => s?.Port == port) is true;

    // The realm and its port stay the ones on the screen.
    private static void TakeOver(SavedServerEntry current, SavedServerEntry saved)
    {
        current.ServerId = string.IsNullOrWhiteSpace(current.ServerId) ? saved.ServerId : current.ServerId;
        current.WebsiteUrl ??= saved.WebsiteUrl;
        current.LogoUrl ??= saved.LogoUrl;
        current.AccentColor ??= saved.AccentColor;
        current.LastPlayedUtc ??= saved.LastPlayedUtc;
        current.LastPlayedSeason ??= saved.LastPlayedSeason;
        current.MoreValues ??= saved.MoreValues;
    }

    /// <summary>Inserts or updates a server from an <c>hnmo://join?...</c> link without ever overwriting a different host or website.</summary>
    public static SavedServerEntry UpsertFromJoin(IList<SavedServerEntry> list, JoinRequest join)
    {
        var joinOrigin = HNMO.ClientLauncher.Core.ServerCatalog.NormalizeWebsiteOrigin(join.WebsiteUrl);
        var existing = list.FirstOrDefault(s =>
        {
            if (!string.Equals(s.Host, join.Host, StringComparison.OrdinalIgnoreCase) || s.Port != join.Port)
            {
                return false;
            }

            var existingOrigin = HNMO.ClientLauncher.Core.ServerCatalog.NormalizeWebsiteOrigin(s.WebsiteUrl);
            if (existingOrigin is not null && joinOrigin is not null &&
                !string.Equals(existingOrigin, joinOrigin, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return existingOrigin is not null || HNMO.ClientLauncher.Core.ServerCatalog.IsWebsiteOfHost(joinOrigin, s.Host);
        });

        if (existing is null)
        {
            existing = new SavedServerEntry
            {
                ServerId = join.ServerId ?? string.Empty,
                Name = join.Name,
                Host = join.Host,
                Port = join.Port,
                WebsiteUrl = joinOrigin ?? join.WebsiteUrl,
                SelectedSeason = join.Season,
            };
            list.Add(existing);
        }
        else
        {
            existing.Name = string.IsNullOrWhiteSpace(join.Name) ? existing.Name : join.Name;
            existing.SelectedSeason = join.Season;
            if (!string.IsNullOrWhiteSpace(joinOrigin ?? join.WebsiteUrl) && string.IsNullOrWhiteSpace(existing.WebsiteUrl))
            {
                existing.WebsiteUrl = joinOrigin ?? join.WebsiteUrl;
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
            AccentColor = root.TryGetProperty("accentColor", out var ac) && ac.ValueKind == JsonValueKind.String ? ac.GetString() : null,
            BackgroundColor = root.TryGetProperty("backgroundColor", out var bc) && bc.ValueKind == JsonValueKind.String ? bc.GetString() : null,
            PanelColor = root.TryGetProperty("panelColor", out var pc) && pc.ValueKind == JsonValueKind.String ? pc.GetString() : null,
            TextColor = root.TryGetProperty("textColor", out var tc) && tc.ValueKind == JsonValueKind.String ? tc.GetString() : null,
            Description = root.TryGetProperty("description", out var d) ? d.GetString() ?? string.Empty : string.Empty,
            Status = root.TryGetProperty("status", out var st) ? st.GetString() ?? "online" : "online",
            MaintenanceNote = root.TryGetProperty("maintenanceNote", out var mn) ? mn.GetString() ?? string.Empty : string.Empty,
            PlayersOnline = root.TryGetProperty("playersOnline", out var po) && po.TryGetInt32(out var count) ? count : 0,
            ServerVersion = NormalizeVersionString(root.TryGetProperty("version", out var v) ? v.GetString() : null),
            PhonePlay = HNMO.ClientLauncher.Core.PhonePlayAddress.Read(root),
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
                var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? "s6" : "s6";
                var normalizedId = id.Trim().ToLowerInvariant();
                var defaultName = normalizedId switch
                {
                    "s6" => "Season 6.3",
                    "s9" => "Season 9",
                    "arena" => "Arena",
                    "classic" => "Classic 0.97d",
                    _ => id,
                };
                var defaultBadge = GetDefaultSeasonBadge(id);
                var defaultPortOffset = GetDefaultSeasonPortOffset(id);
                var defaultPort = entry.Port + defaultPortOffset <= 65535 ? entry.Port + defaultPortOffset : entry.Port;
                var rawName = item.TryGetProperty("name", out var sn) ? sn.GetString() : null;
                var rawBadge = item.TryGetProperty("badge", out var sb) ? sb.GetString() : null;
                entry.Seasons.Add(new ServerSeasonOption
                {
                    Id = id,
                    Name = string.IsNullOrWhiteSpace(rawName) ? defaultName : rawName,
                    Badge = string.IsNullOrWhiteSpace(rawBadge) ? defaultBadge : rawBadge,
                    Port = item.TryGetProperty("port", out var sp) && sp.TryGetInt32(out var sport) && sport is >= 1 and <= 65535 ? sport : defaultPort,
                    Online = item.TryGetProperty("online", out var on) && on.ValueKind == JsonValueKind.True,
                    DescriptionEn = item.TryGetProperty("descriptionEn", out var de) ? de.GetString() ?? string.Empty : string.Empty,
                    DescriptionVi = item.TryGetProperty("descriptionVi", out var dv) ? dv.GetString() ?? string.Empty : string.Empty,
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
        target.PhonePlay = live.PhonePlay;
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

    /// <summary>Gets a value indicating whether a test user-data directory override is active.</summary>
    internal static bool HasTestUserDataDirectoryOverride =>
        !string.IsNullOrWhiteSpace(UserDataDirectoryOverrideForTests)
        || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TestUserDataDirectoryEnvVar));

    /// <summary>
    /// Resolves the per-user HNMO launcher data directory, honoring test overrides before falling back to
    /// <see cref="GetRealUserDataDirectory"/>.
    /// </summary>
    /// <returns>The resolved writable user data directory.</returns>
    internal static string GetUserDataDirectory()
    {
        if (!string.IsNullOrWhiteSpace(UserDataDirectoryOverrideForTests))
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(UserDataDirectoryOverrideForTests.Trim()));
        }

        var envOverride = Environment.GetEnvironmentVariable(TestUserDataDirectoryEnvVar);
        if (!string.IsNullOrWhiteSpace(envOverride))
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(envOverride.Trim()));
        }

        return GetRealUserDataDirectory();
    }

    /// <summary>Returns the real OS per-user HNMO launcher data directory (<c>%LocalAppData%\HNMO</c>).</summary>
    /// <returns>The real <c>%LocalAppData%\HNMO</c> directory path.</returns>
    internal static string GetRealUserDataDirectory() => LauncherPaths.TryResolveUserDataDirectory(
        Environment.GetEnvironmentVariable("LOCALAPPDATA"),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HNMO");

    /// <summary>Returns the real un-isolated default catalog file path (<c>%LocalAppData%\HNMO\servers.json</c>) for tests.</summary>
    /// <returns>The real <c>servers.json</c> file path.</returns>
    internal static string GetRealDefaultPathForTests() => Path.Combine(GetRealUserDataDirectory(), "servers.json");

    /// <summary>Strips whitespace and repeated leading <c>v</c>/<c>V</c> prefixes from a version string.</summary>
    internal static string? NormalizeVersionString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var stripped = raw.Trim().TrimStart('v', 'V');
        return string.IsNullOrWhiteSpace(stripped) ? null : stripped;
    }

    /// <summary>Returns the default short badge label for a realm season id.</summary>
    internal static string GetDefaultSeasonBadge(string? seasonId)
    {
        var raw = seasonId?.Trim() ?? string.Empty;
        return raw.ToLowerInvariant() switch
        {
            "s6" => "S6.3",
            "s9" => "S9",
            "arena" => "Arena",
            "classic" => "Classic",
            "" => "S6.3",
            _ => raw.ToUpperInvariant(),
        };
    }

    /// <summary>Returns the standard ConnectServer port offset for a realm season id.</summary>
    internal static int GetDefaultSeasonPortOffset(string? seasonId) =>
        (seasonId?.Trim().ToLowerInvariant()) switch
        {
            "s9" => 100,
            "arena" => 200,
            "classic" => 300,
            _ => 0,
        };

    /// <summary>
    /// Measures TCP connect latency, falling back to an HTTPS endpoint check when running in tunnel mode.
    /// </summary>
    public static async Task<int?> MeasurePingAsync(
        string host,
        int port,
        string? fallbackWebsiteUrl,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        var tcpPing = await MeasurePingAsync(host, port, cancellationToken).ConfigureAwait(false);
        if (tcpPing.HasValue)
        {
            return tcpPing;
        }

        return await MeasureHttpsPingAsync(fallbackWebsiteUrl, httpClient, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Measures HTTPS (or loopback HTTP) round-trip latency when direct TCP game ports are tunneled.
    /// </summary>
    public static async Task<int?> MeasureHttpsPingAsync(
        string? websiteUrl,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(websiteUrl)
            || !Uri.TryCreate(websiteUrl.Trim(), UriKind.Absolute, out var uri)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return null;
        }

        var isLocalHttp = uri.Scheme == Uri.UriSchemeHttp
            && (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase));
        if (uri.Scheme != Uri.UriSchemeHttps && !isLocalHttp)
        {
            return null;
        }

        var ownsClient = httpClient is null;
        var client = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(2500));
            var sw = Stopwatch.StartNew();
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(uri, "/data/seasons.json"));
            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            sw.Stop();
            return (int)Math.Max(1, sw.ElapsedMilliseconds);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (ownsClient)
            {
                client.Dispose();
            }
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
