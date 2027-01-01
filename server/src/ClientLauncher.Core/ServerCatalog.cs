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
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Manages saved server entries, realm port mapping (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>),
/// <c>/api/website/launcher-info</c> synchronization, desktop-ticket redemption, and TCP latency probes.
/// </summary>
public static class ServerCatalog
{
    private const int DefaultS9PortOffset = 100;
    private const int DefaultArenaPortOffset = 200;
    private const int DefaultClassicPortOffset = 300;
    private const string DefaultWebPlayRelativeUrl = "/account.html#play";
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
        _ = UserFile.ReadJson<List<SavedServerEntry>>(path, JsonOptions, out var parsed);
        return parsed is null ? [] : KeepValid(parsed);
    }

    /// <summary>
    /// Saves the server catalog in one step. A catalog which could not be read before is kept as a copy. If it was
    /// only busy and can be read now, its servers are added to <paramref name="servers"/>, so that none is lost.
    /// </summary>
    /// <param name="servers">Servers to persist.</param>
    /// <param name="catalogPath">Optional explicit JSON path.</param>
    public static void Save(IList<SavedServerEntry> servers, string? catalogPath = null)
    {
        ArgumentNullException.ThrowIfNull(servers);
        var path = string.IsNullOrWhiteSpace(catalogPath) ? GetCatalogFilePath() : catalogPath;
        if (!servers.IsReadOnly && UserFile.TryReadMissedJson<List<SavedServerEntry>>(path, JsonOptions, out var missed))
        {
            foreach (var entry in KeepValid(missed!))
            {
                if (servers.FirstOrDefault(s => IsSameServer(s, entry)) is { } current)
                {
                    TakeOver(current, entry);
                }
                else
                {
                    servers.Add(entry);
                }
            }
        }

        UserFile.WriteJson(path, servers, JsonOptions);
    }

    /// <summary>Gets the key of a saved login: the website which gets the password and the host which gets the game login.</summary>
    /// <param name="host">The host of the server.</param>
    /// <param name="port">The port of the server.</param>
    /// <param name="websiteUrl">The website of the server, if any.</param>
    /// <returns>The key.</returns>
    public static string GetCredentialKey(string host, int port, string? websiteUrl)
    {
        var normalizedHost = host.Trim().ToLowerInvariant();
        return NormalizeWebsiteOrigin(websiteUrl) is { } origin
            ? $"{origin.ToLowerInvariant()}|{normalizedHost}"
            : $"{normalizedHost}:{port}";
    }

    /// <summary>
    /// Finds the logins which an older launcher saved and which belong to exactly one of the servers; with two servers of
    /// the same id nobody knows whose login it is.
    /// </summary>
    /// <typeparam name="T">The type of a saved server.</typeparam>
    /// <param name="servers">The servers which were loaded from the disk.</param>
    /// <param name="oldKey">Gets the key which older launchers used.</param>
    /// <param name="newKey">Gets the key of today.</param>
    /// <returns>The old and the new key of each server.</returns>
    public static IReadOnlyDictionary<T, (string OldKey, string NewKey)> FindMovedLogins<T>(IEnumerable<T> servers, Func<T, string> oldKey, Func<T, string> newKey)
        where T : class =>
        servers
            .GroupBy(oldKey, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .Select(group => (Server: group.First(), Old: group.Key))
            .Where(pair => !string.Equals(pair.Old, newKey(pair.Server), StringComparison.Ordinal))
            .ToDictionary(pair => pair.Server, pair => (pair.Old, newKey(pair.Server)), (IEqualityComparer<T>)ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Whether a saved server without a website may get this one from a link: only one of its own host, because the login goes there.
    /// </summary>
    /// <param name="origin">The normalized origin of the website, if any.</param>
    /// <param name="host">The host of the saved server.</param>
    /// <returns><see langword="true"/> when the website may be taken.</returns>
    public static bool IsWebsiteOfHost(string? origin, string host) =>
        origin is null
        || string.Equals(new Uri(origin).Host.Trim('[', ']'), host.Trim().Trim('[', ']'), StringComparison.OrdinalIgnoreCase);

    private static bool IsSameServer(SavedServerEntry a, SavedServerEntry b)
    {
        if (!string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var originA = NormalizeWebsiteOrigin(a.WebsiteUrl);
        var originB = NormalizeWebsiteOrigin(b.WebsiteUrl);
        if (originA is not null && originB is not null && !string.Equals(originA, originB, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(a.ServerId) && !string.IsNullOrWhiteSpace(b.ServerId))
        {
            return string.Equals(a.ServerId.Trim(), b.ServerId.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        return a.Port == b.Port;
    }

    // The realm stays the one on the screen. A pinned update key which was saved counts more than a new one.
    private static void TakeOver(SavedServerEntry current, SavedServerEntry saved)
    {
        current.ServerId = string.IsNullOrWhiteSpace(current.ServerId) ? saved.ServerId : current.ServerId;
        current.LastUsername ??= saved.LastUsername;
        current.WebsiteUrl ??= saved.WebsiteUrl;
        current.WebPlayUrl ??= saved.WebPlayUrl;
        current.ClientManifestUrl ??= saved.ClientManifestUrl;
        current.PakManifestUrl ??= saved.PakManifestUrl;
        current.ClientUpdatePublicKeyPem = string.IsNullOrWhiteSpace(saved.ClientUpdatePublicKeyPem)
            ? current.ClientUpdatePublicKeyPem
            : saved.ClientUpdatePublicKeyPem;
        current.LogoUrl ??= saved.LogoUrl;
        current.LogoHash ??= saved.LogoHash;
        current.Tagline ??= saved.Tagline;
        current.MoreValues ??= saved.MoreValues;
    }

    private static List<SavedServerEntry> KeepValid(List<SavedServerEntry> parsed)
    {
        var cleaned = new List<SavedServerEntry>();
        foreach (var item in parsed)
        {
            if (item is null)
            {
                continue;
            }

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

    /// <summary>
    /// Returns the assembly informational version (without build metadata),
    /// falling back to the assembly version or <c>"unknown"</c> if unavailable.
    /// </summary>
    /// <param name="assembly">Optional assembly to inspect; defaults to <see cref="ServerCatalog"/>'s assembly.</param>
    /// <returns>Version string, or <c>"unknown"</c> when absent.</returns>
    public static string GetAssemblyVersion(Assembly? assembly = null)
    {
        var target = assembly ?? typeof(ServerCatalog).Assembly;
        var infoVersion = target.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            var plusIndex = infoVersion.IndexOf('+');
            var cleaned = (plusIndex >= 0 ? infoVersion[..plusIndex] : infoVersion).Trim();
            if (!string.IsNullOrEmpty(cleaned) && !string.Equals(cleaned, "0.0.0", StringComparison.Ordinal))
            {
                return cleaned;
            }
        }

        var asmVersion = target.GetName().Version;
        if (asmVersion is not null && (asmVersion.Major > 0 || asmVersion.Minor > 0 || asmVersion.Build > 0))
        {
            return asmVersion.ToString(3);
        }

        return "unknown";
    }

    /// <summary>
    /// Builds the offline fallback realm list matching HNMO's standard port offsets:
    /// <c>s6</c> (<paramref name="basePort"/>), <c>s9</c> (<c>+100</c>), <c>arena</c> (<c>+200</c>), and <c>classic</c> (<c>+300</c>).
    /// Preserves an already-selected <paramref name="savedSeasonKey"/> cleanly.
    /// </summary>
    /// <param name="basePort">Base ConnectServer port.</param>
    /// <param name="savedSeasonKey">Optional saved season key.</param>
    /// <param name="status">Initial realm status string.</param>
    /// <returns>Ordered list of 4 offline fallback seasons.</returns>
    public static List<ServerSeasonOption> BuildOfflineFallbackSeasons(
        int basePort,
        string? savedSeasonKey = null,
        string status = "offline")
    {
        var s6Port = Math.Clamp(basePort > 0 ? basePort : 44406, 1, 65535);
        var s9Port = s6Port + DefaultS9PortOffset <= 65535 ? s6Port + DefaultS9PortOffset : s6Port;
        var arenaPort = s6Port + DefaultArenaPortOffset <= 65535 ? s6Port + DefaultArenaPortOffset : s6Port;
        var classicPort = s6Port + DefaultClassicPortOffset <= 65535 ? s6Port + DefaultClassicPortOffset : s6Port;
        var defaultVersion = GetAssemblyVersion();
        _ = UriSchemeRegistrar.NormalizeSeason(savedSeasonKey);

        return new List<ServerSeasonOption>
        {
            new()
            {
                Key = "s6",
                Label = "Season 6.3",
                Port = s6Port,
                Version = defaultVersion,
                Status = status,
                IsPlayable = true,
            },
            new()
            {
                Key = "s9",
                Label = "Season 9",
                Port = s9Port,
                Version = defaultVersion,
                Status = status,
                IsPlayable = true,
            },
            new()
            {
                Key = "arena",
                Label = "Arena",
                Port = arenaPort,
                Version = defaultVersion,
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
    /// <param name="clientUpdatePublicKeyPem">Optional pinned Ed25519 SPKI PEM public key.</param>
    /// <returns>Matched or newly added <see cref="SavedServerEntry"/>.</returns>
    public static SavedServerEntry UpsertServer(
        IList<SavedServerEntry> servers,
        string host,
        int port,
        string name,
        string season = "s6",
        string? websiteUrl = null,
        string? serverId = null,
        string? clientUpdatePublicKeyPem = null)
    {
        ArgumentNullException.ThrowIfNull(servers);
        var validHost = GameLauncher.ValidateClientHost(host)
            ?? throw new ArgumentException("Invalid host.", nameof(host));
        var normalizedSeason = UriSchemeRegistrar.NormalizeSeason(season);
        var normalizedWebsite = NormalizeWebsiteOrigin(websiteUrl);
        string? validatedKeyPem = null;
        if (!string.IsNullOrWhiteSpace(clientUpdatePublicKeyPem) &&
            ClientUpdateKeyPinStore.TryValidatePublicKeyPem(
                System.Text.Encoding.UTF8.GetBytes(clientUpdatePublicKeyPem),
                out var normalizedKeyPem,
                out _))
        {
            validatedKeyPem = normalizedKeyPem;
        }

        var existing = servers.FirstOrDefault(s =>
        {
            if (!string.Equals(s.Host, validHost, StringComparison.OrdinalIgnoreCase) || s.Port != port)
            {
                return false;
            }

            var existingOrigin = NormalizeWebsiteOrigin(s.WebsiteUrl);
            if (existingOrigin is not null && normalizedWebsite is not null &&
                !string.Equals(existingOrigin, normalizedWebsite, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return existingOrigin is not null || IsWebsiteOfHost(normalizedWebsite, s.Host);
        });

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

            if (string.IsNullOrWhiteSpace(existing.ClientUpdatePublicKeyPem) && validatedKeyPem is not null)
            {
                existing.ClientUpdatePublicKeyPem = validatedKeyPem;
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
            ClientUpdatePublicKeyPem = validatedKeyPem,
            SelectedSeason = normalizedSeason,
            Seasons = BuildOfflineFallbackSeasons(port, normalizedSeason, "unknown"),
        };

        EnsureSeasonOptionPort(entry, normalizedSeason, entry.Port);
        servers.Add(entry);
        return entry;
    }

    /// <summary>
    /// Builds the browser web-client URL for a server and selected realm, honoring
    /// <see cref="SavedServerEntry.WebPlayUrl"/> (defaulting to <c>/account.html#play</c>) and
    /// preserving <c>?season=&lt;key&gt;</c> before any URL fragment.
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
        var baseTarget = ResolveWebsiteAssetUrl(origin, server.WebPlayUrl)
            ?? (origin + DefaultWebPlayRelativeUrl);

        return WithQueryParameterBeforeFragment(baseTarget, "season", desiredSeason);
    }

    /// <summary>
    /// Builds the account portal URL on the server's website that initiates launcher web sign-in
    /// matching Windows <c>ClientLauncher</c> and Bridge <c>accountPlay.ts</c> (<c>/account.html?from=launcher&amp;season=...</c>).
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
        return $"{origin}/account.html?from=launcher&season={Uri.EscapeDataString(season.Key)}";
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
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        // Guard against leading '/' parsing as an absolute file:// URI on Linux/macOS.
        if (!trimmed.StartsWith('/') && Uri.TryCreate(trimmed, UriKind.Absolute, out var abs))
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
    /// Measures async TCP connect latency to <paramref name="host"/>:<paramref name="port"/>, falling back to
    /// an HTTPS probe against <paramref name="fallbackWebsiteUrl"/> when running in tunnel mode without open raw TCP ports.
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
    /// Measures round-trip latency against an HTTPS (or loopback HTTP) website endpoint when direct TCP game ports are tunneled.
    /// </summary>
    public static async Task<int?> MeasureHttpsPingAsync(
        string? websiteUrl,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        var origin = NormalizeWebsiteOrigin(websiteUrl);
        if (origin is null)
        {
            return null;
        }

        var ownsClient = httpClient is null;
        var client = httpClient ?? CreateDefaultHttpClient();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(TimeSpan.FromMilliseconds(2500));
        var sw = Stopwatch.StartNew();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, origin + LauncherInfoPath);
            using var response = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            sw.Stop();
            return (int)Math.Max(1, sw.ElapsedMilliseconds);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or OperationCanceledException)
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
            server.LastPingMs = await pingTask.ConfigureAwait(false)
                ?? await MeasureHttpsPingAsync(origin, client, cancellationToken).ConfigureAwait(false);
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
    /// Redeems a scoped single-use desktop ticket for <paramref name="server"/> against
    /// <c>POST /portal/desktop-ticket/redeem</c>, returning account username and game login ticket.
    /// </summary>
    /// <param name="server">Target server entry.</param>
    /// <param name="loginName">Account login name.</param>
    /// <param name="ticket">Opaque desktop ticket received from website sign-in.</param>
    /// <param name="httpClient">Optional injected HTTP client.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>(Username, Ticket)</c> tuple on success, or <c>null</c> on rejection/network failure.</returns>
    public static Task<(string Username, string Ticket)?> RedeemDesktopTicketAsync(
        SavedServerEntry server,
        string loginName,
        string ticket,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        return RedeemDesktopTicketAsync(
            server.WebsiteUrl ?? string.Empty,
            loginName,
            ticket,
            server.ServerId,
            server.SelectedSeason,
            httpClient,
            cancellationToken);
    }

    /// <summary>
    /// Redeems a short-lived desktop sign-in ticket against <c>POST /portal/desktop-ticket/redeem</c>
    /// using Bridge's <c>{ loginName, ticket, serverId, season }</c> schema and returning
    /// <c>(Username, GameTicket)</c> for <c>HNMO_LOGIN_TICKET</c>.
    /// </summary>
    /// <param name="websiteOrigin">Server website base URL.</param>
    /// <param name="loginName">Account login name.</param>
    /// <param name="ticket">Opaque ticket from website callback.</param>
    /// <param name="serverId">Optional target server identifier (defaults to <c>default</c>).</param>
    /// <param name="season">Optional target season key (defaults to <c>s6</c>).</param>
    /// <param name="httpClient">Optional injected HTTP client.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>(Username, Ticket)</c> tuple on success, or <c>null</c> on rejection/network failure.</returns>
    public static async Task<(string Username, string Ticket)?> RedeemDesktopTicketAsync(
        string websiteOrigin,
        string loginName,
        string ticket,
        string? serverId = null,
        string? season = null,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        var origin = NormalizeWebsiteOrigin(websiteOrigin);
        if (origin is null || string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(ticket))
        {
            return null;
        }

        var ownsClient = httpClient is null;
        var client = httpClient ?? CreateDefaultHttpClient();
        try
        {
            var bodyJson = JsonSerializer.Serialize(new
            {
                loginName = loginName.Trim(),
                ticket = ticket.Trim(),
                serverId = string.IsNullOrWhiteSpace(serverId) ? "default" : serverId.Trim(),
                season = UriSchemeRegistrar.NormalizeSeason(season),
            });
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

            var user = GetOptionalString(root, "loginName")
                ?? GetOptionalString(root, "username")
                ?? GetOptionalString(root, "user")
                ?? loginName.Trim();
            var gameTicket = GetOptionalString(root, "gameTicket") ?? GetOptionalString(root, "ticket");
            if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(gameTicket))
            {
                return null;
            }

            return (user.Trim(), gameTicket.Trim());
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

    private static string WithQueryParameterBeforeFragment(string url, string paramName, string paramValue)
    {
        var hashIndex = url.IndexOf('#');
        var beforeHash = hashIndex >= 0 ? url[..hashIndex] : url;
        var fragment = hashIndex >= 0 ? url[hashIndex..] : string.Empty;

        var queryIndex = beforeHash.IndexOf('?');
        var pathPart = queryIndex >= 0 ? beforeHash[..queryIndex] : beforeHash;
        var existingPairs = new List<string>();
        if (queryIndex >= 0 && queryIndex + 1 < beforeHash.Length)
        {
            foreach (var rawPair in beforeHash[(queryIndex + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eqIndex = rawPair.IndexOf('=');
                var rawKey = eqIndex >= 0 ? rawPair[..eqIndex] : rawPair;
                if (!string.Equals(Uri.UnescapeDataString(rawKey), paramName, StringComparison.OrdinalIgnoreCase))
                {
                    existingPairs.Add(rawPair);
                }
            }
        }

        existingPairs.Add($"{Uri.EscapeDataString(paramName)}={Uri.EscapeDataString(paramValue)}");
        return $"{pathPart}?{string.Join('&', existingPairs)}{fragment}";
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

        server.PhonePlay = PhonePlayAddress.Read(root);
        server.Tagline = GetOptionalString(root, "tagline")
            ?? GetOptionalString(root, "description")
            ?? server.Tagline;
        server.ServerVersion = NormalizeVersionString(GetOptionalString(root, "version") ?? GetOptionalString(root, "serverVersion")) ?? server.ServerVersion;
        server.MinClientVersion = NormalizeVersionString(GetOptionalString(root, "minClientVersion")) ?? server.MinClientVersion;
        server.LogoUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(root, "logoUrl"));
        server.LogoHash = GetOptionalString(root, "logoHash") ?? server.LogoHash;
        server.AccentColor = GetOptionalString(root, "accentColor");
        server.BackgroundColor = GetOptionalString(root, "backgroundColor");
        server.PanelColor = GetOptionalString(root, "panelColor");
        server.TextColor = GetOptionalString(root, "textColor");
        server.WebPlayUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(root, "webPlayUrl")) ?? server.WebPlayUrl;
        server.ClientManifestUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(root, "clientManifestUrl")) ?? server.ClientManifestUrl;
        server.PakManifestUrl = ResolveWebsiteAssetUrl(origin, GetOptionalString(root, "pakManifestUrl")) ?? server.PakManifestUrl;
        if (root.TryGetProperty("connectPort", out var cpEl) &&
            cpEl.TryGetInt32(out var connectPortVal) &&
            connectPortVal is >= 1 and <= 65535)
        {
            server.Port = connectPortVal;
        }

        if (root.TryGetProperty("seasons", out var seasonsEl) && seasonsEl.ValueKind == JsonValueKind.Array)
        {
            var parsedSeasons = new List<ServerSeasonOption>();
            foreach (var item in seasonsEl.EnumerateArray())
            {
                if (ParseLauncherSeasonOption(item, server.Port) is { } seasonOption)
                {
                    parsedSeasons.Add(seasonOption);
                }
            }

            if (parsedSeasons.Count > 0)
            {
                server.Seasons = parsedSeasons;
            }
        }

        if (ParseLauncherNotices(root, origin) is { } parsedNotices)
        {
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

    private static ServerSeasonOption? ParseLauncherSeasonOption(JsonElement item, int fallbackBasePort)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var key = UriSchemeRegistrar.NormalizeSeason(
            GetOptionalString(item, "key")
            ?? GetOptionalString(item, "season")
            ?? GetOptionalString(item, "id"));

        var label = GetOptionalString(item, "label")
            ?? GetOptionalString(item, "name")
            ?? key switch
            {
                "s9" => "Season 9",
                "arena" => "Arena",
                "classic" => "Classic 0.97d",
                _ => "Season 6.3",
            };

        var port = item.TryGetProperty("port", out var p) && p.TryGetInt32(out var pv) && pv is >= 1 and <= 65535
            ? pv
            : key switch
            {
                "s9" => fallbackBasePort + DefaultS9PortOffset,
                "arena" => fallbackBasePort + DefaultArenaPortOffset,
                "classic" => fallbackBasePort + DefaultClassicPortOffset,
                _ => fallbackBasePort,
            };

        bool? onlineFlag = item.TryGetProperty("online", out var onEl) &&
            (onEl.ValueKind == JsonValueKind.True || onEl.ValueKind == JsonValueKind.False)
            ? onEl.ValueKind == JsonValueKind.True
            : null;

        var itemStatus = GetOptionalString(item, "status")
            ?? (onlineFlag == false ? "offline" : "online");

        var playable = item.TryGetProperty("isPlayable", out var pl) &&
            (pl.ValueKind == JsonValueKind.True || pl.ValueKind == JsonValueKind.False)
            ? pl.ValueKind == JsonValueKind.True
            : (onlineFlag ?? true);

        return new ServerSeasonOption
        {
            Key = key,
            Label = label,
            Port = port,
            Version = NormalizeVersionString(GetOptionalString(item, "version")),
            MinClientVersion = NormalizeVersionString(GetOptionalString(item, "minClientVersion")),
            Status = itemStatus,
            IsPlayable = playable,
        };
    }

    private static List<ServerNoticeItem>? ParseLauncherNotices(JsonElement root, string origin)
    {
        if (root.TryGetProperty("notices", out var noticesEl) && noticesEl.ValueKind == JsonValueKind.Array)
        {
            var parsed = new List<ServerNoticeItem>();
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

                parsed.Add(new ServerNoticeItem
                {
                    Id = GetOptionalString(item, "id"),
                    Title = title,
                    Summary = GetOptionalString(item, "summary") ?? GetOptionalString(item, "body"),
                    Url = ResolveWebsiteAssetUrl(origin, GetOptionalString(item, "url")),
                    PublishedAt = GetOptionalString(item, "publishedAt"),
                });
            }

            return parsed;
        }

        if (root.TryGetProperty("news", out var newsEl) && newsEl.ValueKind == JsonValueKind.Array)
        {
            var parsed = new List<ServerNoticeItem>();
            foreach (var item in newsEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var text = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        parsed.Add(new ServerNoticeItem { Title = text });
                    }
                }
                else if (item.ValueKind == JsonValueKind.Object &&
                         GetOptionalString(item, "title") is { } title)
                {
                    parsed.Add(new ServerNoticeItem
                    {
                        Id = GetOptionalString(item, "id"),
                        Title = title,
                        Summary = GetOptionalString(item, "summary") ?? GetOptionalString(item, "body"),
                        Url = ResolveWebsiteAssetUrl(origin, GetOptionalString(item, "url")),
                        PublishedAt = GetOptionalString(item, "publishedAt"),
                    });
                }
            }

            return parsed;
        }

        return null;
    }

    /// <summary>Strips whitespace and repeated leading <c>v</c>/<c>V</c> prefixes from a version string.</summary>
    /// <param name="raw">Raw version string.</param>
    /// <returns>Normalized version string, or <c>null</c> when empty.</returns>
    public static string? NormalizeVersionString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var stripped = raw.Trim().TrimStart('v', 'V');
        return string.IsNullOrWhiteSpace(stripped) ? null : stripped;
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
