// <copyright file="ClientDownloadPage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using HNMO.Interfaces;

internal sealed record ClientDownloadSeason(string Id, string Name, int Port, bool Online = true);

internal sealed record ClientDownloadSeasonSelection(string? SeasonId, string DisplayName, int Port, bool IsSeasonSelected);

internal sealed record ClientDownloadMetadata(
    string? GameName,
    string? LogoUrl,
    int? ConnectPort,
    IReadOnlyList<ClientDownloadSeason> Seasons,
    string? Theme = null);

/// <summary>
/// Serves the per-server desktop client download page (<c>/download/client</c>) and its <c>hnmo-server.json</c>
/// profile (<c>/download/hnmo-server.json</c>), linking to the official <c>HNMO-client.zip</c> on the hub.
/// </summary>
internal static class ClientDownloadPage
{
    public const int SchemaVersion = 1;
    public const int MaxDisplayNameLength = 64;
    private const int DefaultConnectPort = 44406;
    private const string FallbackHubUrl = "https://hnmo.au";
    private static readonly string[] OfficialDownloadHosts = ["download.hnmo.au", "hnmo.au"];
    private static readonly Regex SafeSeasonIdPattern = new("^[a-z0-9_-]{1,16}$", RegexOptions.Compiled);
    private static readonly HashSet<string> AllowedThemes = new(StringComparer.Ordinal)
    {
        "classic",
        "azure",
        "ember",
        "jade",
        "violet",
        "parchment",
    };

    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    public static bool IsAllowedClientDownloadUri(Uri uri)
    {
        return uri.IsAbsoluteUri
            && uri.Scheme == Uri.UriSchemeHttps
            && string.IsNullOrEmpty(uri.UserInfo)
            && OfficialDownloadHosts.Any(allowed => uri.Host.Equals(allowed, StringComparison.OrdinalIgnoreCase));
    }

    public static string SanitizeHost(string? host, string? xForwardedHost = null)
    {
        // Never trust X-Forwarded-Host for hnmo-server.json profile generation.
        _ = xForwardedHost;
        var candidate = (host ?? string.Empty).Trim().Trim('[', ']');
        if (candidate.Length is 0 or > 253)
        {
            return "127.0.0.1";
        }

        foreach (var c in candidate)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c) || c is '/' or '\\' or '@' or '?' or '#')
            {
                return "127.0.0.1";
            }
        }

        if (candidate.Contains(':') && Uri.CheckHostName(candidate) != UriHostNameType.IPv6)
        {
            return "127.0.0.1";
        }

        return Uri.CheckHostName(candidate) is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6
            ? candidate
            : "127.0.0.1";
    }

    public static string SanitizeLogoUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > 500
            || trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            || trimmed.Contains('\\', StringComparison.Ordinal))
        {
            return string.Empty;
        }

        if (trimmed.StartsWith("/", StringComparison.Ordinal))
        {
            return !trimmed.StartsWith("//", StringComparison.Ordinal) ? trimmed : string.Empty;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return string.Empty;
        }

        var isLocalHttp = uri.Scheme == Uri.UriSchemeHttp
            && (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase));
        return uri.Scheme == Uri.UriSchemeHttps || isLocalHttp
            ? uri.AbsoluteUri
            : string.Empty;
    }

    public static string? SanitizeTheme(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var normalized = raw.Trim().ToLowerInvariant();
        return AllowedThemes.Contains(normalized) ? normalized : null;
    }

    public static IReadOnlyList<ClientDownloadSeason> BuildDownloadSeasons(
        ClientDownloadMetadata metadata,
        int basePort,
        bool s6Enabled,
        bool s6Online,
        bool s9Enabled,
        int s9Port,
        bool s9Online,
        bool arenaEnabled,
        int arenaPort,
        bool arenaOnline,
        bool classicEnabled,
        int classicPort,
        bool classicOnline)
    {
        var list = metadata.Seasons.ToList();
        if (s6Enabled && !list.Any(s => string.Equals(s.Id, HnmoSeasonInstance.SeasonSix, StringComparison.OrdinalIgnoreCase)))
        {
            list.Insert(0, new ClientDownloadSeason(HnmoSeasonInstance.SeasonSix, "Season 6.3", basePort, s6Online));
        }

        if (s9Enabled && !list.Any(s => string.Equals(s.Id, HnmoSeasonInstance.SeasonNine, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(new ClientDownloadSeason(HnmoSeasonInstance.SeasonNine, "Season 9", s9Port, s9Online));
        }

        if (arenaEnabled && !list.Any(s => string.Equals(s.Id, HnmoSeasonInstance.Arena, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(new ClientDownloadSeason(HnmoSeasonInstance.Arena, "Arena", arenaPort, arenaOnline));
        }

        if (classicEnabled && !list.Any(s => string.Equals(s.Id, HnmoSeasonInstance.Classic, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(new ClientDownloadSeason(HnmoSeasonInstance.Classic, "Classic 0.97d", classicPort, classicOnline));
        }

        return list;
    }
    public static ClientDownloadSeasonSelection ResolveSeason(
        string? rawSeason,
        int basePort,
        IReadOnlyList<ClientDownloadSeason>? seasons = null)
    {
        var validBase = basePort is >= 1 and <= 65535 ? basePort : DefaultConnectPort;
        var candidate = NormalizeSeasonId(rawSeason);
        if (candidate is null)
        {
            return new ClientDownloadSeasonSelection(null, string.Empty, validBase, false);
        }

        if (seasons is not null)
        {
            foreach (var entry in seasons)
            {
                var entryId = NormalizeSeasonId(entry.Id);
                if (string.Equals(entryId, candidate, StringComparison.Ordinal))
                {
                    var entryPort = entry.Port is >= 1 and <= 65535
                        ? entry.Port
                        : FallbackSeasonPort(candidate, validBase);
                    var label = CleanDisplayText(entry.Name);
                    if (string.IsNullOrEmpty(label))
                    {
                        label = DefaultSeasonLabel(candidate);
                    }

                    return new ClientDownloadSeasonSelection(candidate, label, entryPort, true);
                }
            }
        }

        if (candidate is "s6" or "s9" or "arena" or "classic")
        {
            return new ClientDownloadSeasonSelection(
                candidate,
                DefaultSeasonLabel(candidate),
                FallbackSeasonPort(candidate, validBase),
                true);
        }

        return new ClientDownloadSeasonSelection(null, string.Empty, validBase, false);
    }

    public static (string? WebUrl, string GameHost) ResolveSplitEndpoint(
        string? requestHost,
        string? publicDomainUrl,
        string? gameAddress,
        string? advertisedGameIp = null)
    {
        var webUrl = HostSettings.NormalizePublicDomainUrl(publicDomainUrl);
        var trimmedGame = gameAddress?.Trim() ?? string.Empty;
        string gameHost;
        if (trimmedGame.Length > 0
            && !trimmedGame.Equals("public", StringComparison.OrdinalIgnoreCase)
            && HostSettingsValidator.IsValidGameAddress(trimmedGame))
        {
            gameHost = SanitizeHost(trimmedGame);
        }
        else if (trimmedGame.Equals("public", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(advertisedGameIp)
            && !string.Equals(advertisedGameIp.Trim(), "127.127.127.127", StringComparison.Ordinal))
        {
            gameHost = SanitizeHost(advertisedGameIp);
        }
        else
        {
            gameHost = SanitizeHost(requestHost);
        }

        return (webUrl.Length > 0 ? webUrl : null, gameHost);
    }

    public static string BuildServerProfileJson(string? displayName, string? host, int port)
        => BuildServerProfileJson(displayName, host, port, season: null, seasons: null, webUrl: null);

    public static string BuildServerProfileJson(
        string? displayName,
        string? host,
        int port,
        string? season,
        IReadOnlyList<ClientDownloadSeason>? seasons = null)
        => BuildServerProfileJson(displayName, host, port, season, seasons, webUrl: null);

    public static string BuildServerProfileJson(
        string? displayName,
        string? host,
        int port,
        string? season,
        IReadOnlyList<ClientDownloadSeason>? seasons,
        string? webUrl)
    {
        var cleanBaseName = CleanDisplayText(displayName);
        if (cleanBaseName.Length == 0)
        {
            cleanBaseName = "HNMO";
        }
        else if (cleanBaseName.Length > MaxDisplayNameLength)
        {
            cleanBaseName = cleanBaseName[..MaxDisplayNameLength];
        }

        var cleanHost = SanitizeHost(host);
        var cleanWebUrl = HostSettings.NormalizePublicDomainUrl(webUrl);
        var selection = ResolveSeason(season, port, seasons);

        if (selection.IsSeasonSelected && selection.SeasonId is not null)
        {
            var profileName = FormatSeasonDisplayName(cleanBaseName, selection.DisplayName);
            if (cleanWebUrl.Length > 0)
            {
                return JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = SchemaVersion,
                        displayName = profileName,
                        host = cleanHost,
                        port = selection.Port,
                        season = selection.SeasonId,
                        webUrl = cleanWebUrl,
                    },
                    IndentedJson);
            }

            return JsonSerializer.Serialize(
                new
                {
                    schemaVersion = SchemaVersion,
                    displayName = profileName,
                    host = cleanHost,
                    port = selection.Port,
                    season = selection.SeasonId,
                },
                IndentedJson);
        }

        if (cleanWebUrl.Length > 0)
        {
            return JsonSerializer.Serialize(
                new
                {
                    schemaVersion = SchemaVersion,
                    displayName = cleanBaseName,
                    host = cleanHost,
                    port = selection.Port,
                    webUrl = cleanWebUrl,
                },
                IndentedJson);
        }

        return JsonSerializer.Serialize(
            new
            {
                schemaVersion = SchemaVersion,
                displayName = cleanBaseName,
                host = cleanHost,
                port = selection.Port,
            },
            IndentedJson);
    }

    public static ClientDownloadMetadata ParseMetadata(string? launcherInfoJson, string? websiteSettingsJson = null)
    {
        string? gameName = null;
        string? logoUrl = null;
        int? connectPort = null;
        var seasons = new List<ClientDownloadSeason>();

        if (!string.IsNullOrWhiteSpace(launcherInfoJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(launcherInfoJson);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                    {
                        var clean = CleanDisplayText(nameProp.GetString());
                        if (clean.Length > 0)
                        {
                            gameName = clean;
                        }
                    }

                    if (root.TryGetProperty("logoUrl", out var logoProp) && logoProp.ValueKind == JsonValueKind.String)
                    {
                        var safeLogo = SanitizeLogoUrl(logoProp.GetString());
                        if (safeLogo.Length > 0)
                        {
                            logoUrl = safeLogo;
                        }
                    }

                    if (root.TryGetProperty("connectPort", out var portProp)
                        && portProp.ValueKind == JsonValueKind.Number
                        && portProp.TryGetInt32(out var parsedPort)
                        && parsedPort is >= 1 and <= 65535)
                    {
                        connectPort = parsedPort;
                    }

                    if (root.TryGetProperty("seasons", out var seasonsProp) && seasonsProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in seasonsProp.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.Object)
                            {
                                continue;
                            }

                            var id = item.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String
                                ? NormalizeSeasonId(idProp.GetString())
                                : null;
                            if (id is null)
                            {
                                continue;
                            }

                            var sName = item.TryGetProperty("name", out var sNameProp) && sNameProp.ValueKind == JsonValueKind.String
                                ? CleanDisplayText(sNameProp.GetString())
                                : DefaultSeasonLabel(id);
                            if (sName.Length == 0)
                            {
                                sName = DefaultSeasonLabel(id);
                            }

                            var sPort = item.TryGetProperty("port", out var sPortProp)
                                && sPortProp.ValueKind == JsonValueKind.Number
                                && sPortProp.TryGetInt32(out var pVal)
                                && pVal is >= 1 and <= 65535
                                    ? pVal
                                    : FallbackSeasonPort(id, connectPort ?? DefaultConnectPort);

                            var online = !item.TryGetProperty("online", out var onProp)
                                || onProp.ValueKind != JsonValueKind.False;

                            seasons.Add(new ClientDownloadSeason(id, sName, sPort, online));
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore malformed launcher metadata and use safe defaults.
            }
        }

        string? theme = null;
        if (!string.IsNullOrWhiteSpace(websiteSettingsJson))
        {
            try
            {
                using var settingsDoc = JsonDocument.Parse(websiteSettingsJson);
                if (settingsDoc.RootElement.ValueKind == JsonValueKind.Object
                    && settingsDoc.RootElement.TryGetProperty("theme", out var themeProp)
                    && themeProp.ValueKind == JsonValueKind.String)
                {
                    theme = SanitizeTheme(themeProp.GetString());
                }
            }
            catch (JsonException)
            {
                // Ignore malformed settings JSON.
            }
        }

        return new ClientDownloadMetadata(gameName, logoUrl, connectPort, seasons, theme);
    }

    public static async Task<ClientDownloadMetadata> FetchMetadataAsync(
        HttpClient http,
        string? adminBaseUrl,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(adminBaseUrl) || !Uri.TryCreate(adminBaseUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var baseUri))
        {
            return new ClientDownloadMetadata(null, null, null, []);
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));

            var infoTask = TryFetchStringAsync(http, new Uri(baseUri, "api/website/launcher-info"), timeout.Token);
            var settingsTask = TryFetchStringAsync(http, new Uri(baseUri, "api/website/settings/public"), timeout.Token);
            await Task.WhenAll(infoTask, settingsTask).ConfigureAwait(false);
            return ParseMetadata(await infoTask.ConfigureAwait(false), await settingsTask.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            return new ClientDownloadMetadata(null, null, null, []);
        }
    }

    public static string FallbackClientUrl(string? hubBaseUrl)
    {
        var baseUrl = string.IsNullOrWhiteSpace(hubBaseUrl) ? FallbackHubUrl : hubBaseUrl.Trim().TrimEnd('/');
        return baseUrl + "/download?os=client";
    }

    public static string FallbackClientMacosUrl(string? hubBaseUrl)
    {
        var baseUrl = string.IsNullOrWhiteSpace(hubBaseUrl) ? FallbackHubUrl : hubBaseUrl.Trim().TrimEnd('/');
        return baseUrl + "/download?os=client-macos";
    }

    public static async Task<string> ResolveClientUrlAsync(HttpClient http, string? hubBaseUrl, string? latestReleaseUrl, CancellationToken cancellationToken)
    {
        var fallback = FallbackClientUrl(hubBaseUrl);
        if (string.IsNullOrWhiteSpace(latestReleaseUrl))
        {
            return fallback;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var response = await http.GetAsync(latestReleaseUrl, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return fallback;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
            if (document.RootElement.TryGetProperty("client_url", out var clientUrlProp)
                && clientUrlProp.GetString() is { } rawUrl
                && Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
                && IsAllowedClientDownloadUri(uri))
            {
                return uri.ToString();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            // Fall back to the hub's stable /download?os=client endpoint.
        }

        return fallback;
    }

    public static async Task<(HubDownloadStatus Status, bool Ok)> ResolveDownloadStatusAsync(
        HttpClient http,
        string? hubBaseUrl,
        string? downloadStatusUrl,
        string? latestReleaseUrl,
        CancellationToken cancellationToken)
    {
        var fallback = FallbackClientUrl(hubBaseUrl);
        var fallbackMac = FallbackClientMacosUrl(hubBaseUrl);
        if (string.IsNullOrWhiteSpace(downloadStatusUrl) && string.IsNullOrWhiteSpace(latestReleaseUrl))
        {
            return (HubDownloadStatus.FailOpen with { ClientUrl = fallback }, true);
        }

        var status = HubDownloadStatus.FailOpen;
        var statusOk = false;
        if (!string.IsNullOrWhiteSpace(downloadStatusUrl))
        {
            var rawStatus = await TryReadStringAsync(http, downloadStatusUrl, cancellationToken).ConfigureAwait(false);
            if (rawStatus is not null && TryParseDownloadStatus(rawStatus, out var parsed))
            {
                status = parsed;
                statusOk = true;
            }
        }

        var latestOk = false;
        if (!string.IsNullOrWhiteSpace(latestReleaseUrl) && (status.Client || !statusOk))
        {
            var rawLatest = await TryReadStringAsync(http, latestReleaseUrl, cancellationToken).ConfigureAwait(false);
            if (rawLatest is not null && TryApplyLatestOverlay(status, rawLatest, fallback, fallbackMac, out var overlaid))
            {
                status = overlaid;
                latestOk = true;
            }
        }

        if (status.Client && string.IsNullOrWhiteSpace(status.ClientUrl))
        {
            status = status with { ClientUrl = fallback };
        }
        else if (!status.Client)
        {
            status = status with { ClientUrl = null };
        }

        if (status.Client && status.ClientMacos && string.IsNullOrWhiteSpace(status.ClientMacosUrl))
        {
            status = status with { ClientMacosUrl = fallbackMac };
        }
        else if (!status.Client || !status.ClientMacos)
        {
            status = status with { ClientMacos = false, ClientMacosUrl = null };
        }

        return (status, statusOk || latestOk);
    }

    internal static bool TryParseDownloadStatus(string json, out HubDownloadStatus status)
    {
        status = HubDownloadStatus.FailOpen;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            bool Flag(string name, bool defaultValue) =>
                root.TryGetProperty(name, out var prop) && prop.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? prop.GetBoolean()
                    : defaultValue;

            var client = Flag("client", true);
            var server = Flag("server", true);
            var macosFlag = Flag("macos", true);
            var macosComingSoon = Flag("macosComingSoon", false);
            var macosMessage = macosComingSoon
                ? CleanSingleLine(root.TryGetProperty("macosMessage", out var msgProp) && msgProp.ValueKind == JsonValueKind.String ? msgProp.GetString() : null, 200)
                    ?? "macOS version coming soon"
                : null;
            var macosTag = CleanSingleLine(root.TryGetProperty("macosTag", out var tagProp) && tagProp.ValueKind == JsonValueKind.String ? tagProp.GetString() : null, 64);
            var macos = macosFlag && server && !macosComingSoon;

            var clientMacosComingSoon = Flag("clientMacosComingSoon", false);
            var clientMacosMessage = clientMacosComingSoon
                ? CleanSingleLine(root.TryGetProperty("clientMacosMessage", out var cmMsgProp) && cmMsgProp.ValueKind == JsonValueKind.String ? cmMsgProp.GetString() : null, 200)
                    ?? "macOS version coming soon"
                : null;
            var clientMacosTag = CleanSingleLine(root.TryGetProperty("clientMacosTag", out var cmTagProp) && cmTagProp.ValueKind == JsonValueKind.String ? cmTagProp.GetString() : null, 64);
            var clientMacos = Flag("clientMacos", false) && client && macosFlag && !clientMacosComingSoon;

            status = new HubDownloadStatus(
                Client: client,
                Server: server,
                Windows: Flag("windows", true) && server,
                Macos: macos,
                MacosComingSoon: macosComingSoon,
                MacosMessage: macosMessage,
                MacosTag: macosTag,
                Linux: Flag("linux", true) && server,
                AutoUpdates: Flag("autoUpdates", true),
                ClientUrl: null,
                ClientMacos: clientMacos,
                ClientMacosComingSoon: clientMacosComingSoon,
                ClientMacosMessage: clientMacosMessage,
                ClientMacosTag: clientMacosTag,
                ClientMacosUrl: null);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static bool TryApplyLatestOverlay(HubDownloadStatus current, string latestJson, string fallbackClientUrl, out HubDownloadStatus updated)
        => TryApplyLatestOverlay(current, latestJson, fallbackClientUrl, FallbackClientMacosUrl(null), out updated);

    internal static bool TryApplyLatestOverlay(HubDownloadStatus current, string latestJson, string fallbackClientUrl, string fallbackClientMacosUrl, out HubDownloadStatus updated)
    {
        updated = current;
        try
        {
            using var document = JsonDocument.Parse(latestJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var client = current.Client;
            var clientUrl = current.ClientUrl;
            if (root.TryGetProperty("client_url", out var clientUrlProp) && clientUrlProp.ValueKind == JsonValueKind.String)
            {
                var rawUrl = clientUrlProp.GetString() ?? string.Empty;
                if (rawUrl.Length == 0)
                {
                    client = false;
                    clientUrl = null;
                }
                else if (client)
                {
                    clientUrl = Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) && IsAllowedClientDownloadUri(uri)
                        ? uri.ToString()
                        : fallbackClientUrl;
                }
            }

            var macosComingSoon = current.MacosComingSoon
                || (root.TryGetProperty("macos_coming_soon", out var comingSoonProp) && comingSoonProp.ValueKind == JsonValueKind.True);
            var macos = current.Macos && !macosComingSoon;
            if (root.TryGetProperty("macos_available", out var macAvailProp) && macAvailProp.ValueKind == JsonValueKind.False)
            {
                macos = false;
            }

            var macosMessage = current.MacosMessage;
            if (macosComingSoon && string.IsNullOrWhiteSpace(macosMessage))
            {
                macosMessage = CleanSingleLine(root.TryGetProperty("macos_message", out var msgProp) && msgProp.ValueKind == JsonValueKind.String ? msgProp.GetString() : null, 200)
                    ?? "macOS version coming soon";
            }

            var macosTag = current.MacosTag
                ?? CleanSingleLine(root.TryGetProperty("macos_tag_name", out var tagProp) && tagProp.ValueKind == JsonValueKind.String ? tagProp.GetString() : null, 64);

            var clientMacosComingSoon = current.ClientMacosComingSoon
                || (root.TryGetProperty("client_macos_coming_soon", out var cmComingProp) && cmComingProp.ValueKind == JsonValueKind.True);
            var clientMacos = current.ClientMacos && client && !clientMacosComingSoon;
            var clientMacosUrl = client && clientMacos ? current.ClientMacosUrl : null;
            if (root.TryGetProperty("client_macos_available", out var cmAvailProp) && cmAvailProp.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                clientMacos = cmAvailProp.ValueKind == JsonValueKind.True && client && !clientMacosComingSoon;
            }

            if (root.TryGetProperty("client_macos_url", out var cmUrlProp) && cmUrlProp.ValueKind == JsonValueKind.String)
            {
                var rawMacUrl = cmUrlProp.GetString() ?? string.Empty;
                if (rawMacUrl.Length == 0)
                {
                    clientMacos = false;
                    clientMacosUrl = null;
                }
                else if (clientMacos)
                {
                    clientMacosUrl = Uri.TryCreate(rawMacUrl, UriKind.Absolute, out var cmUri) && IsAllowedClientDownloadUri(cmUri)
                        ? cmUri.ToString()
                        : fallbackClientMacosUrl;
                }
            }

            if (!client || !clientMacos)
            {
                clientMacos = false;
                clientMacosUrl = null;
            }

            var clientMacosMessage = current.ClientMacosMessage;
            if (clientMacosComingSoon && string.IsNullOrWhiteSpace(clientMacosMessage))
            {
                clientMacosMessage = "macOS version coming soon";
            }

            var clientMacosTag = current.ClientMacosTag
                ?? CleanSingleLine(root.TryGetProperty("client_macos_tag_name", out var cmTagProp) && cmTagProp.ValueKind == JsonValueKind.String ? cmTagProp.GetString() : null, 64);

            updated = current with
            {
                Client = client,
                Macos = macos,
                MacosComingSoon = macosComingSoon,
                MacosMessage = macosMessage,
                MacosTag = macosTag,
                ClientUrl = clientUrl,
                ClientMacos = clientMacos,
                ClientMacosComingSoon = clientMacosComingSoon,
                ClientMacosMessage = clientMacosMessage,
                ClientMacosTag = clientMacosTag,
                ClientMacosUrl = clientMacosUrl,
            };
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async Task<string?> TryReadStringAsync(HttpClient http, string requestUrl, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var response = await http.GetAsync(requestUrl, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false)
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return null;
        }
    }

    private static string? CleanSingleLine(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var cleaned = new string(value.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length == 0)
        {
            return null;
        }

        return cleaned.Length > maxLength ? cleaned[..maxLength] : cleaned;
    }

    public static string RenderHtml(string gameName, string host, int port, string clientUrl)
        => RenderHtml(gameName, host, port, clientUrl, season: null, seasons: null, logoUrl: null, theme: null, downloadStatus: null);

    public static string RenderHtml(string gameName, string host, int port, string clientUrl, HubDownloadStatus? downloadStatus)
        => RenderHtml(gameName, host, port, clientUrl, season: null, seasons: null, logoUrl: null, theme: null, downloadStatus: downloadStatus);

    public static string RenderHtml(
        string gameName,
        string host,
        int port,
        string clientUrl,
        string? season,
        IReadOnlyList<ClientDownloadSeason>? seasons = null,
        string? logoUrl = null,
        string? theme = null,
        HubDownloadStatus? downloadStatus = null)
        => RenderHtml(gameName, host, port, clientUrl, season, seasons, logoUrl, theme, downloadStatus, webUrl: null);

    public static string RenderHtml(
        string gameName,
        string host,
        int port,
        string clientUrl,
        string? season,
        IReadOnlyList<ClientDownloadSeason>? seasons,
        string? logoUrl,
        string? theme,
        HubDownloadStatus? downloadStatus,
        string? webUrl,
        bool hostStartAvailable = false)
    {
        var rawGameName = CleanDisplayText(gameName);
        if (rawGameName.Length == 0)
        {
            rawGameName = "HenryN Mu Online";
        }

        var safeName = WebUtility.HtmlEncode(rawGameName);
        var safeHostRaw = SanitizeHost(host);
        var safeHost = WebUtility.HtmlEncode(safeHostRaw);
        var safeClientUrl = WebUtility.HtmlEncode(SanitizeClientUrl(clientUrl));
        var selection = ResolveSeason(season, port, seasons);

        var backHref = selection.IsSeasonSelected && selection.SeasonId is not null
            ? $"/home.html?season={Uri.EscapeDataString(selection.SeasonId)}"
            : "/home.html";
        var profileHref = selection.IsSeasonSelected && selection.SeasonId is not null
            ? $"/download/hnmo-server.json?season={Uri.EscapeDataString(selection.SeasonId)}"
            : "/download/hnmo-server.json";

        var safeBackHref = WebUtility.HtmlEncode(backHref);
        var safeProfileHref = WebUtility.HtmlEncode(profileHref);
        var safeSeasonAttr = WebUtility.HtmlEncode(selection.SeasonId ?? string.Empty);
        var safeSeasonLabel = WebUtility.HtmlEncode(selection.DisplayName);
        var safeLogo = SanitizeLogoUrl(logoUrl);
        var cleanWebUrl = HostSettings.NormalizePublicDomainUrl(webUrl);
        var safeWebUrl = WebUtility.HtmlEncode(cleanWebUrl);
        var splitEndpointsHtml = cleanWebUrl.Length > 0
            ? $"""
    <div id="splitEndpoints" class="meta-row split-endpoints">
      <span><span data-i18n="webUrlLabel">Web URL</span>: <code id="webEndpoint">{safeWebUrl}</code></span>
      <span><span data-i18n="tcpAddressLabel">Game TCP (ServerIP)</span>: <code id="gameTcpEndpoint">{safeHost}:{selection.Port}</code></span>
    </div>
    <p id="splitEndpointNote" class="season-note" data-i18n="splitEndpointNote">Website &amp; realm list use HTTPS ({safeWebUrl}); desktop game client connects via TCP to {safeHost}:{selection.Port}.</p>
"""
            : string.Empty;
        var safeLogoHtml = safeLogo.Length > 0
            ? $"<img id=\"brandLogo\" class=\"brand-logo\" src=\"{WebUtility.HtmlEncode(safeLogo)}\" alt=\"{safeName}\" />"
            : $"<img id=\"brandLogo\" class=\"brand-logo\" src=\"\" alt=\"{safeName}\" hidden />";

        var safeTheme = SanitizeTheme(theme);
        var htmlThemeAttr = safeTheme is not null ? $" data-website-theme=\"{WebUtility.HtmlEncode(safeTheme)}\"" : string.Empty;
        var seasonBadgeHtml = selection.IsSeasonSelected && safeSeasonLabel.Length > 0
            ? $"<span id=\"seasonBadge\" class=\"season-pill\">{safeSeasonLabel}</span>"
            : "<span id=\"seasonBadge\" class=\"season-pill\" hidden></span>";
        var seasonSwitcherHtml = BuildSeasonSwitcherHtml(seasons, selection.SeasonId);
        var seasonNoteHidden = selection.IsSeasonSelected ? string.Empty : " hidden";
        var seasonNoteInitial = selection.IsSeasonSelected
            ? $"ConnectServer profile targets {safeSeasonLabel} ({safeHost}:{selection.Port}). Pick the matching world in the launcher."
            : string.Empty;

        var clientEnabled = downloadStatus?.Client ?? true;
        var clientMacosEnabled = clientEnabled
            && (downloadStatus?.ClientMacos ?? false)
            && !string.IsNullOrWhiteSpace(downloadStatus?.ClientMacosUrl);
        var macosComingSoon = !clientMacosEnabled
            && ((downloadStatus?.ClientMacosComingSoon ?? false) || (downloadStatus?.MacosComingSoon ?? false));
        var macosNoteHtml = macosComingSoon
            ? "\n    <p class=\"os-note\" data-macos-coming-soon=\"true\"><strong>macOS:</strong> macOS version coming soon · Phiên bản macOS sắp ra mắt</p>"
            : string.Empty;
        var macosButtonHtml = clientMacosEnabled
            ? $"\n      <a id=\"clientMacosDownloadLink\" class=\"btn secondary\" href=\"{WebUtility.HtmlEncode(SanitizeClientUrl(downloadStatus!.ClientMacosUrl))}\" rel=\"noopener\" data-i18n=\"btnDownloadMacosClient\">Download HNMO-client-macos.zip</a>"
            : string.Empty;
        var macosGuideHtml = clientMacosEnabled
            ? """

    <div class="box" id="macosGuide">
      <h2 data-i18n="macGuideTitle">On a Mac</h2>
      <ol>
        <li data-i18n="macStep1">Download and extract the macOS client zip (HNMO-client-macos-x64.zip for Intel or HNMO-client-macos-arm64.zip for Apple silicon), then drag HNMO.app to the Applications folder.</li>
        <li data-i18n="macStep2">Download hnmo-server.json and place it next to HNMO.app.</li>
        <li data-i18n="macStep3">Open HNMO.app. The first time, macOS says it cannot check the app, because HNMO is not registered with Apple. Close that message.</li>
        <li data-i18n="macStep4">Open System Settings, then Privacy &amp; Security, scroll down to Security and click Open Anyway next to HNMO. You do this once.</li>
      </ol>
      <p class="season-note" data-i18n="macNeeds">Needs an Intel or Apple silicon Mac running macOS 15 or later.</p>
    </div>
"""
            : string.Empty;
        var safeStartFileHref = selection.SeasonId is { Length: > 0 }
            ? $"/download/host-start.exe?season={Uri.EscapeDataString(selection.SeasonId)}"
            : "/download/host-start.exe";
        var hostStartButtonHtml = hostStartAvailable
            ? $"\n      <a id=\"hostStartDownloadLink\" class=\"btn secondary\" href=\"{safeStartFileHref}\" data-i18n=\"btnDownloadHostStart\">Download host start (.exe)</a>"
            : string.Empty;
        var hostStartNoteHtml = hostStartAvailable
            ? "\n    <p class=\"os-note\" id=\"hostStartSmartScreenNote\" data-i18n=\"hostStartSmartScreenNote\">Windows note: Your browser or Windows may show an \"Unknown publisher\" prompt for the customized host start file. Our official HNMO.exe is verified with Ed25519 before starting.</p>"
            : string.Empty;
        var actionsHtml = clientEnabled
            ? $"""
    <div class="actions">
      <a id="clientDownloadLink" class="btn primary" href="{safeClientUrl}" rel="noopener" data-i18n="btnDownloadClient">Download HNMO-client.zip</a>{macosButtonHtml}{hostStartButtonHtml}
      <a id="profileDownloadLink" class="btn secondary" href="{safeProfileHref}" download="hnmo-server.json" data-i18n="btnDownloadProfile">Download hnmo-server.json</a>
    </div>{hostStartNoteHtml}
"""
            : $"""
    <div class="notice paused" role="status" data-client-paused="true">
      <p><strong>Desktop game client download is temporarily paused.</strong> Please try again later or play directly in your browser.</p>
      <p><strong>Tải bản game cho máy tính tạm thời đang tạm dừng.</strong> Vui lòng thử lại sau hoặc chơi ngay trên trình duyệt.</p>
    </div>
    <div class="actions">
      <a class="btn primary" href="/account.html?play=1">Play in browser / Chơi trên trình duyệt</a>
      <a id="profileDownloadLink" class="btn secondary" href="{safeProfileHref}" download="hnmo-server.json" data-i18n="btnDownloadProfile">Download hnmo-server.json</a>
    </div>
""";

        return $$"""
<!doctype html>
<html lang="en"{{htmlThemeAttr}}>
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>{{safeName}} — Desktop client</title>
  <link rel="stylesheet" href="/website-themes.css">
  <style>
    body { margin: 0; min-height: 100vh; min-height: 100dvh; display: flex; flex-direction: column; align-items: center; justify-content: center; padding: 20px; background: radial-gradient(circle at top, var(--bg-2, #171d2e), var(--bg, #0d1017) 70%); color: var(--text, #eef1f7); font: 15px/1.6 system-ui, -apple-system, "Segoe UI", sans-serif; }
    main { width: min(680px, 100%); background: var(--panel, rgba(20,25,38,.94)); border: 1px solid var(--line, rgba(255,255,255,.14)); border-radius: var(--theme-radius, 12px); padding: 26px; box-shadow: 0 20px 50px rgba(0,0,0,.35); }
    .top-bar { display: flex; align-items: flex-start; justify-content: space-between; gap: 14px; flex-wrap: wrap; }
    .brand { display: flex; align-items: center; gap: 12px; min-width: 0; }
    .brand-logo { width: 44px; height: 44px; border-radius: 8px; object-fit: cover; border: 1px solid var(--line, rgba(255,255,255,.14)); background: var(--panel-strong, rgba(255,255,255,.04)); flex: none; }
    .brand-logo[hidden] { display: none; }
    h1 { margin: 0; font-size: 22px; color: var(--gold, #c9a24a); line-height: 1.25; }
    .subtitle { margin: 4px 0 0; color: var(--muted, #9aa3b2); font-size: 13px; }
    .os-note { margin: 12px 0 0; color: var(--text, #eef1f7); font-size: 13px; background: var(--gold-soft, rgba(201,162,74,.10)); border: 1px solid var(--gold, #c9a24a); border-radius: 8px; padding: 8px 12px; }
    .notice.paused { background: var(--gold-soft, rgba(201,162,74,.12)); border: 1px solid var(--gold, #c9a24a); border-radius: 8px; padding: 12px 14px; margin: 14px 0; font-size: 14px; }
    .notice.paused p { margin: 0 0 6px; }
    .notice.paused p:last-child { margin-bottom: 0; }
    .lang-toggle { display: inline-flex; gap: 4px; background: var(--panel-strong, rgba(255,255,255,.04)); border: 1px solid var(--line, rgba(255,255,255,.14)); border-radius: 999px; padding: 3px; }
    .lang-toggle button { appearance: none; border: 0; background: transparent; color: var(--muted, #9aa3b2); padding: 4px 10px; border-radius: 999px; font-size: 12px; font-weight: 600; cursor: pointer; }
    .lang-toggle button[aria-pressed="true"] { background: var(--gold, #c9a24a); color: #191308; }
    .meta-row { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; margin: 14px 0 6px; color: var(--muted, #9aa3b2); font-size: 14px; }
    .season-pill { display: inline-flex; align-items: center; padding: 2px 10px; border-radius: 999px; background: var(--gold-soft, rgba(201,162,74,.14)); border: 1px solid var(--gold, #c9a24a); color: var(--gold, #c9a24a); font-size: 12px; font-weight: 600; }
    .season-pill[hidden] { display: none; }
    .season-links { display: flex; flex-wrap: wrap; gap: 8px; margin: 10px 0 0; }
    .season-links a { display: inline-flex; align-items: center; padding: 4px 10px; border-radius: 999px; border: 1px solid var(--line, rgba(255,255,255,.14)); color: var(--muted, #9aa3b2); text-decoration: none; font-size: 12px; font-weight: 600; }
    .season-links a[aria-current="page"] { border-color: var(--gold, #c9a24a); color: var(--gold, #c9a24a); background: var(--gold-soft, rgba(201,162,74,.14)); }
    .actions { display: flex; flex-wrap: wrap; gap: 10px; margin: 18px 0; }
    a.btn { display: inline-flex; align-items: center; justify-content: center; padding: 10px 16px; border-radius: 8px; text-decoration: none; font-weight: 600; border: 1px solid var(--gold, #c9a24a); }
    a.primary { background: var(--gold, #c9a24a); color: #191308; }
    :root[data-website-theme="parchment"] a.primary, :root[data-website-theme="parchment"] .lang-toggle button[aria-pressed="true"] { color: #fffaf0; }
    a.secondary { background: var(--gold-soft, rgba(201,162,74,.14)); color: var(--text, #eef1f7); }
    .box { background: var(--panel-strong, rgba(0,0,0,.22)); border: 1px solid var(--line, rgba(255,255,255,.14)); border-radius: 8px; padding: 14px 16px; margin-top: 14px; }
    .box h2 { margin: 0 0 8px; font-size: 14px; color: var(--gold, #c9a24a); text-transform: uppercase; letter-spacing: .04em; }
    ol { margin: 0; padding-left: 20px; }
    .season-note { margin: 10px 0 0; font-size: 13px; color: var(--muted, #9aa3b2); }
    code { background: var(--panel, rgba(255,255,255,.08)); border: 1px solid var(--line, rgba(255,255,255,.12)); padding: 1px 6px; border-radius: 4px; font-size: 13px; }
    .back { margin-top: 18px; display: inline-block; color: var(--muted, #9aa3b2); text-decoration: none; font-size: 13px; }
    .back:hover { color: var(--text, #eef1f7); }
    footer { margin-top: 14px; color: var(--muted, #9aa3b2); font-size: 12px; text-align: center; }
    #hnmo-dev-credit,
    .hnmo-dev-credit {
      display: block !important;
      visibility: visible !important;
      opacity: 1 !important;
      margin-top: 18px !important;
      padding: 6px 10px !important;
      font: 500 12px/1.5 system-ui, -apple-system, "Segoe UI", sans-serif !important;
      text-align: center !important;
      color: #eef1f7 !important;
      background: rgba(12, 16, 24, 0.88) !important;
      border: 1px solid rgba(212, 166, 74, 0.35) !important;
      border-radius: 6px !important;
    }
  </style>
</head>
<body data-website-page="download">
  <main id="downloadCard"
        data-game-name="{{safeName}}"
        data-host="{{safeHost}}"
        data-port="{{selection.Port}}"
        data-web-url="{{safeWebUrl}}"
        data-season="{{safeSeasonAttr}}"
        data-season-name="{{safeSeasonLabel}}">
    <div class="top-bar">
      <div class="brand">
        {{safeLogoHtml}}
        <div>
          <h1 id="gameTitle">{{safeName}}</h1>
          <p class="subtitle" data-i18n="pageSubtitle">Desktop client (Windows x64)</p>
        </div>
      </div>
      <div class="lang-toggle" role="group" aria-label="Language">
        <button type="button" id="langEn" data-lang="en" aria-pressed="true">EN</button>
        <button type="button" id="langVi" data-lang="vi" aria-pressed="false">VI</button>
      </div>
    </div>
    <div class="meta-row">
      <span><span data-i18n="serverLabel">Server</span>: <code id="serverEndpoint">{{safeHost}}:{{selection.Port}}</code></span>
      {{seasonBadgeHtml}}
    </div>
    {{splitEndpointsHtml}}{{seasonSwitcherHtml}}{{macosNoteHtml}}
{{actionsHtml}}
    <div class="box">
      <h2 data-i18n="guideTitle">How to play</h2>
      <ol>
        <li data-i18n="step1">Download and extract HNMO-client.zip to its own separate writable folder (for example &lt;system-drive&gt;\HNMO-Client) — never inside your HNMO-Server folder.</li>
        <li data-i18n="step2">Open HNMO.exe and add this server: use the join link on its website, or type its address in the server list. (hnmo-server.json next to the launcher still works.)</li>
        <li data-i18n="step3">Pick your season in the launcher and press Play.</li>
      </ol>
      <p id="seasonNote" class="season-note"{{seasonNoteHidden}}>{{seasonNoteInitial}}</p>
    </div>{{macosGuideHtml}}
    <a id="backHomeLink" class="back" href="{{safeBackHref}}" data-i18n="backHome">← Back to home</a>
  </main>
  <footer>
    <small id="hnmo-dev-credit" class="hnmo-dev-credit website-powered-by" data-i18n="devCredit" style="display:block;visibility:visible;opacity:1;margin-top:18px;padding:6px 10px;font:500 12px/1.5 system-ui,-apple-system,&quot;Segoe UI&quot;,sans-serif;text-align:center;color:#eef1f7;background:rgba(12,16,24,0.88);border:1px solid rgba(212,166,74,0.35);border-radius:6px;">Powered by HNMO, developed by HenryN</small>
  </footer>
  <script type="module" src="/js/websiteThemeEntry.js"></script>
  <script>{{BuildDownloadClientScript(clientEnabled)}}</script>
</body>
</html>
""";
    }

    private static string BuildSeasonSwitcherHtml(IReadOnlyList<ClientDownloadSeason>? seasons, string? activeSeason)
    {
        if (seasons is null || seasons.Count <= 1)
        {
            return string.Empty;
        }

        var links = new List<string>();
        foreach (var entry in seasons)
        {
            var id = NormalizeSeasonId(entry.Id);
            if (id is null)
            {
                continue;
            }

            var label = CleanDisplayText(entry.Name);
            if (label.Length == 0)
            {
                label = DefaultSeasonLabel(id);
            }

            var currentAttr = string.Equals(id, activeSeason, StringComparison.Ordinal)
                ? " aria-current=\"page\""
                : string.Empty;
            var href = WebUtility.HtmlEncode($"/download/client?season={Uri.EscapeDataString(id)}");
            links.Add($"<a href=\"{href}\"{currentAttr}>{WebUtility.HtmlEncode(label)}</a>");
        }

        return links.Count > 1
            ? $"<nav id=\"seasonSwitcher\" class=\"season-links\" aria-label=\"Season\">{string.Join("", links)}</nav>"
            : string.Empty;
    }

    private static string? NormalizeSeasonId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var normalized = raw.Trim().ToLowerInvariant();
        return SafeSeasonIdPattern.IsMatch(normalized) ? normalized : null;
    }

    internal static int FallbackSeasonPort(string seasonId, int basePort) => seasonId switch
    {
        "s9" => basePort + HnmoSeasonInstance.SeasonNinePortOffset <= 65535 ? basePort + HnmoSeasonInstance.SeasonNinePortOffset : 44506,
        "arena" => basePort + HnmoSeasonInstance.ArenaPortOffset <= 65535 ? basePort + HnmoSeasonInstance.ArenaPortOffset : 44606,
        "classic" => basePort + HnmoSeasonInstance.ClassicPortOffset <= 65535 ? basePort + HnmoSeasonInstance.ClassicPortOffset : 44706,
        _ => basePort,
    };

    private static string DefaultSeasonLabel(string seasonId) => seasonId switch
    {
        "s6" => "Season 6.3",
        "s9" => "Season 9",
        "arena" => "Arena",
        "classic" => "Classic 0.97d",
        _ => seasonId.ToUpperInvariant(),
    };

    private static string CleanDisplayText(string? value)
        => new string((value ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();

    private static string FormatSeasonDisplayName(string baseName, string seasonLabel)
    {
        if (string.IsNullOrWhiteSpace(seasonLabel)
            || baseName.Contains(seasonLabel, StringComparison.OrdinalIgnoreCase))
        {
            return baseName.Length > MaxDisplayNameLength ? baseName[..MaxDisplayNameLength] : baseName;
        }

        var suffix = $" ({seasonLabel})";
        if (baseName.Length + suffix.Length <= MaxDisplayNameLength)
        {
            return baseName + suffix;
        }

        var maxBase = Math.Max(1, MaxDisplayNameLength - suffix.Length);
        var clipped = baseName[..maxBase].TrimEnd();
        return (clipped.Length > 0 ? clipped : baseName[..1]) + suffix;
    }

    private static string SanitizeClientUrl(string? clientUrl)
    {
        if (!string.IsNullOrWhiteSpace(clientUrl)
            && Uri.TryCreate(clientUrl.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            return uri.AbsoluteUri;
        }

        return FallbackClientUrl(null);
    }

    private static async Task<string?> TryFetchStringAsync(HttpClient http, Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            using var resp = await http.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            return resp.IsSuccessStatusCode
                ? await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    private static string BuildDownloadClientScript(bool clientEnabled)
        => DownloadClientScriptTemplate
            .Replace(
                "      /*__BTN_DOWNLOAD_CLIENT_EN__*/",
                clientEnabled ? "      btnDownloadClient: 'Download HNMO-client.zip'," : string.Empty,
                StringComparison.Ordinal)
            .Replace(
                "      /*__BTN_DOWNLOAD_CLIENT_VI__*/",
                clientEnabled ? "      btnDownloadClient: 'Tải HNMO-client.zip'," : string.Empty,
                StringComparison.Ordinal);

    private const string DownloadClientScriptTemplate = """
(() => {
  const card = document.getElementById('downloadCard');
  if (!card) return;
  const COPY = {
    en: {
      docTitleSuffix: 'Desktop client',
      pageSubtitle: 'Desktop client (Windows x64)',
      serverLabel: 'Server',
      webUrlLabel: 'Web URL',
      tcpAddressLabel: 'Game TCP (ServerIP)',
      splitEndpointNote: 'Website & realm list use HTTPS ({webUrl}); desktop game client connects via TCP to {host}:{port}.',
      /*__BTN_DOWNLOAD_CLIENT_EN__*/
      btnDownloadMacosClient: 'Download HNMO-client-macos.zip',
      btnDownloadProfile: 'Download hnmo-server.json',
      btnDownloadHostStart: 'Download host start (.exe)',
      hostStartSmartScreenNote: 'Windows note: Your browser or Windows may show an "Unknown publisher" prompt for the customized host start file. Our official HNMO.exe is verified with Ed25519 before starting.',
      guideTitle: 'How to play',
      step1: 'Download and extract HNMO-client.zip to its own separate writable folder (e.g. HNMO-Client) — never inside your HNMO-Server folder.',
      step2: 'Open HNMO.exe and add this server: use the join link on its website, or type its address in the server list. (hnmo-server.json next to the launcher still works.)',
      step3: 'Pick your season in the launcher and press Play.',
      macGuideTitle: 'On a Mac',
      macStep1: 'Download and extract the macOS client zip (HNMO-client-macos-x64.zip for Intel or HNMO-client-macos-arm64.zip for Apple silicon), then drag HNMO.app to the Applications folder.',
      macStep2: 'Download hnmo-server.json and place it next to HNMO.app.',
      macStep3: 'Open HNMO.app. The first time, macOS says it cannot check the app, because HNMO is not registered with Apple. Close that message.',
      macStep4: 'Open System Settings, then Privacy & Security, scroll down to Security and click Open Anyway next to HNMO. You do this once.',
      macNeeds: 'Needs an Intel or Apple silicon Mac running macOS 15 or later.',
      backHome: '← Back to home',
      devCredit: 'Powered by HNMO, developed by HenryN',
      seasonNote: 'ConnectServer profile targets {season} ({host}:{port}). Pick the matching world in the launcher.'
    },
    vi: {
      docTitleSuffix: 'Bản tải PC',
      pageSubtitle: 'Phiên bản máy tính (Windows x64)',
      serverLabel: 'Server',
      webUrlLabel: 'URL Web',
      tcpAddressLabel: 'TCP Game (ServerIP)',
      splitEndpointNote: 'Website & danh sách season dùng HTTPS ({webUrl}); game cài trên máy kết nối TCP tới {host}:{port}.',
      /*__BTN_DOWNLOAD_CLIENT_VI__*/
      btnDownloadMacosClient: 'Tải HNMO-client-macos.zip',
      btnDownloadProfile: 'Tải hnmo-server.json',
      btnDownloadHostStart: 'Tải tệp khởi động (.exe)',
      hostStartSmartScreenNote: 'Lưu ý Windows: Trình duyệt hoặc Windows có thể hiện cảnh báo "Unknown publisher" cho tệp khởi động riêng của server. Tệp HNMO.exe chính thức luôn được xác minh Ed25519 trước khi chạy.',
      guideTitle: 'Hướng dẫn cài đặt',
      step1: 'Tải và giải nén HNMO-client.zip vào một thư mục riêng có quyền ghi (ví dụ HNMO-Client) — tuyệt đối không giải nén chung vào thư mục HNMO-Server.',
      step2: 'Mở HNMO.exe và thêm server này: dùng liên kết tham gia trên trang web của server, hoặc nhập địa chỉ vào danh sách server. (Vẫn có thể đặt tệp hnmo-server.json cạnh launcher.)',
      step3: 'Chọn season trong launcher và bấm Play.',
      macGuideTitle: 'Trên máy Mac',
      macStep1: 'Tải và giải nén tệp game cho máy Mac (HNMO-client-macos-x64.zip cho Intel hoặc HNMO-client-macos-arm64.zip cho Apple silicon), rồi kéo HNMO.app vào thư mục Ứng dụng (Applications).',
      macStep2: 'Tải tệp hnmo-server.json và đặt cạnh HNMO.app.',
      macStep3: 'Mở HNMO.app. Lần đầu, macOS sẽ báo không kiểm tra được ứng dụng vì HNMO chưa đăng ký với Apple. Hãy đóng thông báo đó.',
      macStep4: 'Mở Cài đặt hệ thống, vào Quyền riêng tư & Bảo mật, kéo xuống phần Bảo mật rồi bấm Vẫn mở bên cạnh HNMO. Bạn chỉ cần làm một lần.',
      macNeeds: 'Cần máy Mac chip Intel hoặc Apple (M1 trở lên) chạy macOS 15 trở lên.',
      backHome: '← Quay lại trang chủ',
      devCredit: 'Vận hành bởi HNMO, phát triển bởi HenryN',
      seasonNote: 'Hồ sơ ConnectServer chọn sẵn {season} ({host}:{port}). Hãy chọn đúng server tương ứng trong launcher.'
    }
  };
  let lang = 'en';
  try {
    const saved = localStorage.getItem('hnmo.language') || localStorage.getItem('website-language');
    if (saved === 'vi') lang = 'vi';
  } catch {}
  function isSafeLogo(raw) {
    if (typeof raw !== 'string') return false;
    const t = raw.trim();
    if (!t || t.length > 500 || /[\s\\]/.test(t)) return false;
    if (t.startsWith('/') && !t.startsWith('//')) return true;
    try {
      const u = new URL(t);
      return u.protocol === 'https:' || (u.protocol === 'http:' && (u.hostname === 'localhost' || u.hostname === '127.0.0.1'));
    } catch { return false; }
  }
  function applyLang(next) {
    lang = next === 'vi' ? 'vi' : 'en';
    document.documentElement.lang = lang;
    try { localStorage.setItem('hnmo.language', lang); } catch {}
    const dict = COPY[lang];
    for (const el of document.querySelectorAll('[data-i18n]')) {
      const key = el.getAttribute('data-i18n');
      if (key && dict[key]) el.textContent = dict[key];
    }
    const enBtn = document.getElementById('langEn');
    const viBtn = document.getElementById('langVi');
    if (enBtn) enBtn.setAttribute('aria-pressed', String(lang === 'en'));
    if (viBtn) viBtn.setAttribute('aria-pressed', String(lang === 'vi'));
    const gameName = card.dataset.gameName || 'HNMO';
    document.title = gameName + ' — ' + dict.docTitleSuffix;
    const note = document.getElementById('seasonNote');
    const seasonName = card.dataset.seasonName || '';
    if (note && seasonName) {
      note.hidden = false;
      note.textContent = dict.seasonNote
        .replace('{season}', seasonName)
        .replace('{host}', card.dataset.host || '127.0.0.1')
        .replace('{port}', card.dataset.port || '44406');
    }
    const splitNote = document.getElementById('splitEndpointNote');
    const webUrl = card.dataset.webUrl || '';
    if (splitNote && webUrl) {
      splitNote.textContent = dict.splitEndpointNote
        .replace('{webUrl}', webUrl)
        .replace('{host}', card.dataset.host || '127.0.0.1')
        .replace('{port}', card.dataset.port || '44406');
    }
  }
  document.getElementById('langEn')?.addEventListener('click', () => applyLang('en'));
  document.getElementById('langVi')?.addEventListener('click', () => applyLang('vi'));
  applyLang(lang);
  fetch('/api/website/launcher-info', { cache: 'no-store' })
    .then((r) => (r.ok ? r.json() : null))
    .then((info) => {
      if (!info || typeof info !== 'object') return;
      if (typeof info.name === 'string' && info.name.trim()) {
        const cleanName = info.name.replace(/[\u0000-\u001F\u007F]/g, '').trim();
        if (cleanName) {
          card.dataset.gameName = cleanName;
          const titleEl = document.getElementById('gameTitle');
          if (titleEl) titleEl.textContent = cleanName;
        }
      }
      const logo = document.getElementById('brandLogo');
      if (logo instanceof HTMLImageElement && isSafeLogo(info.logoUrl)) {
        logo.src = info.logoUrl.trim();
        logo.hidden = false;
      }
      const activeSeason = (card.dataset.season || '').toLowerCase();
      if (activeSeason && Array.isArray(info.seasons)) {
        const matched = info.seasons.find((s) => s && typeof s.id === 'string' && s.id.toLowerCase() === activeSeason);
        if (matched) {
          if (typeof matched.name === 'string' && matched.name.trim()) {
            const label = matched.name.replace(/[\u0000-\u001F\u007F]/g, '').trim();
            if (label) {
              card.dataset.seasonName = label;
              const badge = document.getElementById('seasonBadge');
              if (badge) { badge.textContent = label; badge.hidden = false; }
            }
          }
          if (typeof matched.port === 'number' && Number.isInteger(matched.port) && matched.port >= 1 && matched.port <= 65535) {
            card.dataset.port = String(matched.port);
            const ep = document.getElementById('serverEndpoint');
            if (ep) ep.textContent = (card.dataset.host || '127.0.0.1') + ':' + String(matched.port);
          }
        }
      }
      applyLang(lang);
    })
    .catch(() => {});
})();
""";
}
