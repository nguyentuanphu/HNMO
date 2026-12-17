// <copyright file="ServerCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Manages saved server entries, realm port mapping (<c>s6</c>, <c>s9</c>, <c>classic</c>),
/// <c>/api/website/launcher-info</c> synchronization, desktop-ticket redemption, and TCP latency probes.
/// </summary>
public static class ServerCatalog
{
    private const int DefaultS9PortOffset = 100;
    private const int DefaultClassicPortOffset = 300;
    private const string LauncherInfoPath = "/api/website/launcher-info";
    private const string TicketRedeemPath = "/portal/desktop-ticket/redeem";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// Returns the default path for the persisted <c>servers.json</c> file.
    /// </summary>
    /// <param name="overrideUserDir">Optional directory override for testing.</param>
    /// <returns>Full path to <c>servers.json</c>.</returns>
    public static string GetCatalogFilePath(string? overrideUserDir = null) =>
        Path.Combine(HostProfileLoader.GetUserDataDirectory(overrideUserDir), "servers.json");

    /// <summary>
    /// Loads saved servers from disk, returning an empty list if absent or unreadable.
    /// </summary>
    /// <param name="catalogPath">Optional explicit JSON path.</param>
    /// <returns>List of valid saved server entries.</returns>
    public static List<SavedServerEntry> Load(string? catalogPath = null)
    {
        var path = string.IsNullOrWhiteSpace(catalogPath) ? GetCatalogFilePath() : catalogPath;
        if (!File.Exists(path))
        {
            return new List<SavedServerEntry>();
        }

        try
        {
            var json = File.ReadAllText(path);
            var parsed = JsonSerializer.Deserialize<List<SavedServerEntry>>(json, JsonOptions);
            if (parsed is null)
            {
                return new List<SavedServerEntry>();
            }

            var cleaned = new List<SavedServerEntry>();
            foreach (var item in parsed)
            {
                var validHost = GameLauncher.ValidateClientHost(item.Host);
                if (validHost is null || item.Port < 1 || item.Port > 65535)
                {
                    continue;
                }

                item.Host = validHost;
                item.SelectedSeason = UriSchemeRegistrar.NormalizeSeason(item.SelectedSeason);
                item.Name = string.IsNullOrWhiteSpace(item.Name) ? validHost : item.Name.Trim();
                cleaned.Add(item);
            }

            return cleaned;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return new List<SavedServerEntry>();
        }
    }

    /// <summary>
    /// Saves the server catalog atomically via temp file + rename.
    /// </summary>
    /// <param name="servers">Servers to persist.</param>
    /// <param name="catalogPath">Optional explicit JSON path.</param>
    public static void Save(IEnumerable<SavedServerEntry> servers, string? catalogPath = null)
    {
        ArgumentNullException.ThrowIfNull(servers);
        var path = string.IsNullOrWhiteSpace(catalogPath) ? GetCatalogFilePath() : catalogPath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = path + ".tmp";
        var json = JsonSerializer.Serialize(servers.ToList(), JsonOptions);
        File.WriteAllText(tmpPath, json, Encoding.UTF8);
        File.Move(tmpPath, path, overwrite: true);
    }

    /// <summary>
    /// Builds the offline fallback realm list matching HNMO's standard port offsets:
    /// <c>s6</c> (<paramref name="basePort"/>), <c>s9</c> (<c>+100</c>), and <c>classic</c> (<c>+300</c>).
    /// Preserves an already-selected <paramref name="savedSeasonKey"/> cleanly.
    /// </summary>
    /// <param name="basePort">Base ConnectServer port.</param>
    /// <param name="savedSeasonKey">Optional saved season key.</param>
    /// <param name="status">Initial realm status string.</param>
    /// <returns>Ordered list of 3 offline fallback seasons.</returns>
    public static List<ServerSeasonOption> BuildOfflineFallbackSeasons(
        int basePort,
        string? savedSeasonKey = null,
        string status = "offline")
    {
        var s6Port = Math.Clamp(basePort > 0 ? basePort : 44406, 1, 65535);
        var s9Port = s6Port + DefaultS9PortOffset <= 65535 ? s6Port + DefaultS9PortOffset : s6Port;
        var classicPort = s6Port + DefaultClassicPortOffset <= 65535 ? s6Port + DefaultClassicPortOffset : s6Port;
        _ = UriSchemeRegistrar.NormalizeSeason(savedSeasonKey);

        return new List<ServerSeasonOption>
        {
            new()
            {
                Key = "s6",
                Label = "Season 6.3",
                Port = s6Port,
                Version = "1.0.8",
                Status = status,
                IsPlayable = true,
            },
            new()
            {
                Key = "s9",
                Label = "Season 9",
                Port = s9Port,
                Version = "1.0.8",
                Status = status,
                IsPlayable = true,
            },
            new()
            {
                Key = "classic",
                Label = "Classic 0.97d",
                Port = classicPort,
                Version = "0.97d",
                Status = status,
                IsPlayable = true,
            },
        };
    }

    /// <summary>
    /// Resolves the active realm option for <paramref name="server"/>, falling back cleanly
    /// when server metadata has not been fetched yet or the saved season is absent.
    /// </summary>
    /// <param name="server">Target server entry.</param>
    /// <returns>The resolved <see cref="ServerSeasonOption"/>.</returns>
    public static ServerSeasonOption ResolveSelectedSeasonOption(SavedServerEntry server)
    {
        ArgumentNullException.ThrowIfNull(server);
        var desired = UriSchemeRegistrar.NormalizeSeason(server.SelectedSeason);
        var seasons = server.Seasons is { Count: > 0 }
            ? server.Seasons
            : BuildOfflineFallbackSeasons(server.Port, desired, server.Status);

        var matched = seasons.FirstOrDefault(s =>
            string.Equals(UriSchemeRegistrar.NormalizeSeason(s.Key), desired, StringComparison.OrdinalIgnoreCase));

        return matched ?? seasons[0];
    }

    /// <summary>
    /// Merges an incoming <see cref="HostProfile"/> or <see cref="JoinRequest"/> into <paramref name="servers"/>
    /// and returns the matching entry.
    /// </summary>
    /// <param name="servers">Existing mutable server list.</param>
    /// <param name="host">Host name or IP.</param>
    /// <param name="port">Base port.</param>
    /// <param name="name">Display name.</param>
    /// <param name="season">Season key.</param>
    /// <param name="websiteUrl">Optional http/https website URL.</param>
    /// <param name="serverId">Optional server ID.</param>
    /// <returns>Matched or newly added <see cref="SavedServerEntry"/>.</returns>
    public static SavedServerEntry UpsertServer(
        IList<SavedServerEntry> servers,
        string host,
        int port,
        string name,
        string season = "s6",
        string? websiteUrl = null,
        string? serverId = null)
    {
        ArgumentNullException.ThrowIfNull(servers);
        var validHost = GameLauncher.ValidateClientHost(host)
            ?? throw new ArgumentException("Invalid host.", nameof(host));
        var normalizedSeason = UriSchemeRegistrar.NormalizeSeason(season);
        var normalizedWebsite = NormalizeWebsiteOrigin(websiteUrl);

        var existing = servers.FirstOrDefault(s =>
            (!string.IsNullOrWhiteSpace(serverId) && string.Equals(s.ServerId, serverId, StringComparison.OrdinalIgnoreCase)) ||
            (string.Equals(s.Host, validHost, StringComparison.OrdinalIgnoreCase) && s.Port == port));

        if (existing is not null)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                existing.Name = name.Trim();
            }

            if (normalizedWebsite is not null)
            {
                existing.WebsiteUrl = normalizedWebsite;
            }

            if (!string.IsNullOrWhiteSpace(serverId))
            {
                existing.ServerId = serverId.Trim();
            }

            existing.SelectedSeason = normalizedSeason;
            EnsureSeasonOptionPort(existing, normalizedSeason, port);
            return existing;
        }

        var entry = new SavedServerEntry
        {
            ServerId = serverId?.Trim() ?? string.Empty,
            Name = string.IsNullOrWhiteSpace(name) ? validHost : name.Trim(),
            Host = validHost,
            Port = Math.Clamp(port, 1, 65535),
            WebsiteUrl = normalizedWebsite,
            SelectedSeason = normalizedSeason,
            Seasons = BuildOfflineFallbackSeasons(port, normalizedSeason, "unknown"),
        };

        EnsureSeasonOptionPort(entry, normalizedSeason, entry.Port);
        servers.Add(entry);
        return entry;
    }

    /// <summary>
    /// Builds the browser web-client URL for a server and selected realm, appending
    /// <c>host</c>, <c>port</c>, and <c>season</c> query parameters so web play lands in the matching realm.
    /// </summary>
    /// <param name="server">Target server entry.</param>
    /// <param name="seasonKey">Optional season override.</param>
    /// <returns>Valid http/https URL, or <c>null</c> if the server has no valid website URL.</returns>
    public static string? BuildPlayInBrowserUrl(SavedServerEntry server, string? seasonKey = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        var origin = NormalizeWebsiteOrigin(server.WebsiteUrl);
        if (origin is null)
        {
            return null;
        }

        var desiredSeason = UriSchemeRegistrar.NormalizeSeason(seasonKey ?? server.SelectedSeason);
        var seasonOption = (server.Seasons is { Count: > 0 } ? server.Seasons : BuildOfflineFallbackSeasons(server.Port, desiredSeason))
            .FirstOrDefault(s => string.Equals(UriSchemeRegistrar.NormalizeSeason(s.Key), desiredSeason, StringComparison.OrdinalIgnoreCase))
            ?? ResolveSelectedSeasonOption(server);

        return $"{origin}/play?host={Uri.EscapeDataString(server.Host)}&port={seasonOption.Port}&season={Uri.EscapeDataString(desiredSeason)}";
    }

    /// <summary>
    /// Builds the web sign-in portal URL that returns a one-time ticket via <c>hnmo://join?...</c>.
    /// </summary>
    /// <param name="server">Target server entry.</param>
    /// <returns>Valid login portal URL, or <c>null</c> when website URL is absent.</returns>
    public static string? BuildWebSignInUrl(SavedServerEntry server)
    {
        ArgumentNullException.ThrowIfNull(server);
        var origin = NormalizeWebsiteOrigin(server.WebsiteUrl);
        if (origin is null)
        {
            return null;
        }

        var season = ResolveSelectedSeasonOption(server);
        var callback = UriSchemeRegistrar.BuildJoinUri(new JoinRequest(
            server.Host,
            season.Port,
            server.Name,
            season.Key,
            origin,
            server.ServerId));

        return $"{origin}/portal/desktop-login?redirect={Uri.EscapeDataString(callback)}";
    }

    /// <summary>
    /// Normalizes a website URL to a bare <c>http://</c> or <c>https://</c> authority string.
    /// Rejects non-HTTP schemes such as <c>javascript:</c> or <c>file:</c>.
    /// </summary>
    /// <param name="rawUrl">Raw URL string.</param>
    /// <returns>Normalized <c>scheme://host[:port]</c> authority, or <c>null</c>.</returns>
    public static string? NormalizeWebsiteOrigin(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        var candidate = rawUrl.Trim();
        if (!candidate.Contains("://", StringComparison.Ordinal))
        {
            candidate = "https://" + candidate;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Authority);
    }

    /// <summary>
    /// Resolves an optional logo/manifest URL relative to a server's website origin, enforcing http/https.
    /// </summary>
    /// <param name="websiteOrigin">Validated website origin.</param>
    /// <param name="relativeOrAbsolute">Relative path or absolute URL.</param>
    /// <returns>Absolute URL string if valid; otherwise <c>null</c>.</returns>
    public static string? ResolveWebsiteAssetUrl(string? websiteOrigin, string? relativeOrAbsolute)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsolute))
        {
            return null;
        }

        var trimmed = relativeOrAbsolute.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var abs))
        {
            return string.Equals(abs.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(abs.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                ? abs.AbsoluteUri
                : null;
        }

        var normalizedOrigin = NormalizeWebsiteOrigin(websiteOrigin);
        if (normalizedOrigin is null)
        {
            return null;
        }

        return Uri.TryCreate(new Uri(normalizedOrigin + "/"), trimmed.TrimStart('/'), out var combined)
            ? combined.AbsoluteUri
            : null;
    }

    /// <summary>
    /// Measures async TCP connect latency to <paramref name="host"/>:<paramref name="port"/>.
    /// </summary>
    /// <param name="host">Target host.</param>
    /// <param name="port">Target port.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Elapsed round-trip time in milliseconds, or <c>null</c> on timeout/failure.</returns>
    public static async Task<int?> MeasurePingAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(host) || port < 1 || port > 65535)
        {
            return null;
        }

        using var tcp = new TcpClient();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(TimeSpan.FromMilliseconds(2500));
        var sw = Stopwatch.StartNew();
        try
        {
            await tcp.ConnectAsync(host, port, linked.Token).ConfigureAwait(false);
            sw.Stop();
            return (int)Math.Max(1, sw.ElapsedMilliseconds);
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Fetches live realms, news notices, support links, and minimum version from <c>/api/website/launcher-info</c>
    /// and updates <paramref name="server"/> in place.
    /// </summary>
    /// <param name="server">Target server entry.</param>
    /// <param name="httpClient">Optional injected <see cref="HttpClient"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if launcher metadata was fetched and parsed; otherwise <c>false</c>.</returns>
    public static async Task<bool> RefreshLauncherInfoAsync(
        SavedServerEntry server,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        var season = ResolveSelectedSeasonOption(server);
        var pingTask = MeasurePingAsync(server.Host, season.Port, cancellationToken);

        var origin = NormalizeWebsiteOrigin(server.WebsiteUrl);
        if (origin is null)
        {
            server.LastPingMs = await pingTask.ConfigureAwait(false);
            server.Status = server.LastPingMs.HasValue ? "online" : "offline";
            server.LastCheckedUtc = DateTimeOffset.UtcNow;
            if (server.Seasons.Count == 0)
            {
                server.Seasons = BuildOfflineFallbackSeasons(server.Port, server.SelectedSeason, server.Status);
            }

            return false;
        }

        var ownsClient = httpClient is null;
        var client = httpClient ?? CreateDefaultHttpClient();
        try
        {
            using var response = await client.GetAsync(origin + LauncherInfoPath, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                server.LastPingMs = await pingTask.ConfigureAwait(false);
                server.Status = server.LastPingMs.HasValue ? "online" : "offline";
                server.LastCheckedUtc = DateTimeOffset.UtcNow;
                return false;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            ApplyLauncherInfoJson(server, origin, doc.RootElement);
            server.LastPingMs = await pingTask.ConfigureAwait(false);
            server.Status = server.LastPingMs.HasValue || server.Seasons.Any(s => string.Equals(s.Status, "online", StringComparison.OrdinalIgnoreCase))
                ? "online"
                : "offline";
            server.LastCheckedUtc = DateTimeOffset.UtcNow;
            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            server.LastPingMs = await pingTask.ConfigureAwait(false);
            server.Status = server.LastPingMs.HasValue ? "online" : "offline";
            server.LastCheckedUtc = DateTimeOffset.UtcNow;
            if (server.Seasons.Count == 0)
            {
                server.Seasons = BuildOfflineFallbackSeasons(server.Port, server.SelectedSeason, "offline");
            }

            return false;
        }
        finally
        {
            if (ownsClient)
            {
                client.Dispose();
            }
        }
    }

    /// <summary>
    /// Redeems a short-lived desktop token/code against <c>POST /portal/desktop-ticket/redeem</c>
    /// on the server's website, returning account username and single-use ticket for <c>HNMO_LOGIN_TICKET</c>.
    /// </summary>
    /// <param name="websiteOrigin">Server website base URL.</param>
    /// <param name="redeemToken">Opaque token from website callback.</param>
    /// <param name="httpClient">Optional injected HTTP client.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>(Username, Ticket)</c> tuple on success, or <c>null</c> on rejection/network failure.</returns>
    public static async Task<(string Username, string Ticket)?> RedeemDesktopTicketAsync(
        string websiteOrigin,
        string redeemToken,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        var origin = NormalizeWebsiteOrigin(websiteOrigin);
        if (origin is null || string.IsNullOrWhiteSpace(redeemToken))
        {
            return null;
        }

        var ownsClient = httpClient is null;
        var client = httpClient ?? CreateDefaultHttpClient();
        try
        {
            var bodyJson = JsonSerializer.Serialize(new { token = redeemToken.Trim() });
            using var content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(origin + TicketRedeemPath, content, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var user = GetOptionalString(root, "username") ?? GetOptionalString(root, "user");
            var ticket = GetOptionalString(root, "ticket");
            if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(ticket))
            {
                return null;
            }

            return (user.Trim(), ticket.Trim());
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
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

    private static void EnsureSeasonOptionPort(SavedServerEntry entry, string seasonKey, int explicitPort)
    {
        var clamped = Math.Clamp(explicitPort, 1, 65535);
        if (entry.Seasons.Count == 0)
        {
            entry.Seasons = BuildOfflineFallbackSeasons(clamped, seasonKey, entry.Status);
        }

        var matched = entry.Seasons.FirstOrDefault(s =>
            string.Equals(UriSchemeRegistrar.NormalizeSeason(s.Key), seasonKey, StringComparison.OrdinalIgnoreCase));
        if (matched is not null)
        {
            matched.Port = clamped;
        }
    }

    private static void ApplyLauncherInfoJson(SavedServerEntry server, string origin, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (GetOptionalString(root, "name") is { } name)
        {
            server.Name = name;
        }

        if (GetOptionalString(root, "serverId") is { } id)
        {
            server.ServerId = id;
        }

        server.Tagline = GetOptionalString(root, "tagline") ?? server.Tagline;
        server.ServerVersion = GetOptionalString(root, "version") ?? GetOptionalString(root, "serverVersion") ?? server.ServerVersion;
        server.MinClientVersion = GetOptionalString(root, "minClientVersion") ?? server.MinClientVersion;
        server.LogoUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(root, "logoUrl")) ?? server.LogoUrl;
        server.LogoHash = GetOptionalString(root, "logoHash") ?? server.LogoHash;
        server.ClientManifestUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(root, "clientManifestUrl")) ?? server.ClientManifestUrl;
        server.PakManifestUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(root, "pakManifestUrl")) ?? server.PakManifestUrl;

        if (root.TryGetProperty("seasons", out var seasonsEl) && seasonsEl.ValueKind == JsonValueKind.Array)
        {
            var parsedSeasons = new List<ServerSeasonOption>();
            foreach (var item in seasonsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var key = UriSchemeRegistrar.NormalizeSeason(GetOptionalString(item, "key") ?? GetOptionalString(item, "season"));
                var label = GetOptionalString(item, "label") ?? key switch
                {
                    "s9" => "Season 9",
                    "classic" => "Classic 0.97d",
                    _ => "Season 6.3",
                };
                var port = item.TryGetProperty("port", out var p) && p.TryGetInt32(out var pv) && pv is >= 1 and <= 65535
                    ? pv
                    : key switch
                    {
                        "s9" => server.Port + DefaultS9PortOffset,
                        "classic" => server.Port + DefaultClassicPortOffset,
                        _ => server.Port,
                    };
                var itemStatus = GetOptionalString(item, "status") ?? "online";
                var playable = !item.TryGetProperty("isPlayable", out var pl) || pl.ValueKind != JsonValueKind.False;

                parsedSeasons.Add(new ServerSeasonOption
                {
                    Key = key,
                    Label = label,
                    Port = port,
                    Version = GetOptionalString(item, "version"),
                    MinClientVersion = GetOptionalString(item, "minClientVersion"),
                    Status = itemStatus,
                    IsPlayable = playable,
                });
            }

            if (parsedSeasons.Count > 0)
            {
                server.Seasons = parsedSeasons;
            }
        }

        if (root.TryGetProperty("notices", out var noticesEl) && noticesEl.ValueKind == JsonValueKind.Array)
        {
            var parsedNotices = new List<ServerNoticeItem>();
            foreach (var item in noticesEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var title = GetOptionalString(item, "title");
                if (string.IsNullOrWhiteSpace(title))
                {
                    continue;
                }

                parsedNotices.Add(new ServerNoticeItem
                {
                    Id = GetOptionalString(item, "id"),
                    Title = title,
                    Summary = GetOptionalString(item, "summary") ?? GetOptionalString(item, "body"),
                    Url = ResolveWebsiteAssetUrl(origin, GetOptionalString(item, "url")),
                    PublishedAt = GetOptionalString(item, "publishedAt"),
                });
            }

            server.Notices = parsedNotices;
        }

        if (root.TryGetProperty("support", out var supportEl) && supportEl.ValueKind == JsonValueKind.Object)
        {
            server.SupportLinks = new ServerSupportLinks
            {
                DiscordUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(supportEl, "discordUrl")),
                FacebookUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(supportEl, "facebookUrl")),
                SupportUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(supportEl, "supportUrl")),
                RegisterUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(supportEl, "registerUrl")),
                DownloadUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(supportEl, "downloadUrl")),
            };
        }
    }

    private static string? GetOptionalString(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var el) || el.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = el.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static HttpClient CreateDefaultHttpClient() =>
        new() { Timeout = TimeSpan.FromSeconds(6) };
}
