// <copyright file="HubCommunityLinksService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using HNMO.GameLogic;

/// <summary>
/// Loads, validates, caches, and serves Hub-configured community links (Discord, Zalo, official site, support)
/// for the Admin Panel in accordance with <c>community-links.schema.json</c>.
/// </summary>
public sealed partial class HubCommunityLinksService
{
    /// <summary>Target surface identifier for the Admin Panel.</summary>
    public const string AdminPanelSurfaceId = "admin-panel";

    private const int SupportedSchemaVersion = 1;
    private const int MaxLinksCount = 12;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
    };

    private static readonly HashSet<string> AllowedKinds = new(StringComparer.Ordinal)
    {
        "discord",
        "zalo",
        "official-site",
        "support",
    };

    private static readonly HashSet<string> AllowedSurfaces = new(StringComparer.Ordinal)
    {
        "launcher",
        AdminPanelSurfaceId,
        "web-portal",
    };

    private static readonly HashSet<string> AllowedSources = new(StringComparer.Ordinal)
    {
        "hub-push",
        "hub-cdn-fetch",
        "local-cache",
    };

    private readonly string _cacheFilePath;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly HttpClient? _httpClient;
    private readonly object _sync = new();
    private CommunityLinksCacheEnvelope? _cachedEnvelope;

    /// <summary>
    /// Initializes a new instance of the <see cref="HubCommunityLinksService"/> class.
    /// </summary>
    /// <param name="cacheFilePath">Optional local cache file path; defaults next to <see cref="DeveloperHub.StateFile"/>.</param>
    /// <param name="httpClient">Optional HTTP client for Hub CDN fetches.</param>
    /// <param name="utcNow">Optional UTC clock provider for deterministic tests.</param>
    public HubCommunityLinksService(
        string? cacheFilePath = null,
        HttpClient? httpClient = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        this._cacheFilePath = string.IsNullOrWhiteSpace(cacheFilePath)
            ? ResolveDefaultCachePath()
            : cacheFilePath;
        this._httpClient = httpClient;
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Occurs when the cached community links configuration changes.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Creates a default singleton instance using <c>save/hub-community-links.json</c>.
    /// </summary>
    /// <returns>A configured <see cref="HubCommunityLinksService"/>.</returns>
    public static HubCommunityLinksService CreateDefault() => new();

    /// <summary>
    /// Returns the localized display label for a community link entry (EN/VI only).
    /// </summary>
    /// <param name="entry">The validated link entry.</param>
    /// <param name="culture">Optional culture; defaults to <see cref="CultureInfo.CurrentUICulture"/>.</param>
    /// <returns>The localized label.</returns>
    public static string GetLocalizedLabel(CommunityLinkEntry entry, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var uiCulture = culture ?? CultureInfo.CurrentUICulture;
        return string.Equals(uiCulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase)
            ? entry.Label.Vi
            : entry.Label.En;
    }

    /// <summary>
    /// Validates whether <paramref name="url"/> is a strict HTTPS-only public community URL with zero GitHub/GitLab hosts.
    /// </summary>
    /// <param name="url">The candidate URL.</param>
    /// <param name="kind">Optional link kind for kind-specific domain rules (<c>discord</c> or <c>zalo</c>).</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool IsSafeCommunityUrl(string? url, string? kind = null)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length is < 12 or > 512)
        {
            return false;
        }

        if (!SafeHttpsUrlRegex().IsMatch(url) || ContainsDeniedHostOrScheme(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        if (string.Equals(kind, "discord", StringComparison.Ordinal))
        {
            return DiscordUrlRegex().IsMatch(url);
        }

        if (string.Equals(kind, "zalo", StringComparison.Ordinal))
        {
            return ZaloUrlRegex().IsMatch(url);
        }

        return true;
    }

    /// <summary>
    /// Validates whether <paramref name="text"/> is a non-empty localized label (1..60 chars) free of GitHub/GitLab references.
    /// </summary>
    /// <param name="text">The candidate text.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool IsSafeLabelText(string? text)
        => !string.IsNullOrWhiteSpace(text)
        && text.Length is >= 1 and <= 60
        && !ContainsDeniedHostOrScheme(text);

    /// <summary>
    /// Validates and applies a Hub community links JSON payload (either a raw config or a cache envelope).
    /// Rejects unknown schema versions, invalid URLs/labels, and older revisions (anti-rollback).
    /// </summary>
    /// <param name="json">The JSON payload.</param>
    /// <param name="source">Provenance (<c>hub-push</c>, <c>hub-cdn-fetch</c>, or <c>local-cache</c>).</param>
    /// <returns><c>true</c> if accepted and cached; otherwise <c>false</c>.</returns>
    public bool TryApplyPayload(string? json, string source = "hub-push")
    {
        if (string.IsNullOrWhiteSpace(json) || !AllowedSources.Contains(source))
        {
            return false;
        }

        CommunityLinksCacheEnvelope? envelope;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (doc.RootElement.TryGetProperty("config", out _))
            {
                envelope = JsonSerializer.Deserialize<CommunityLinksCacheEnvelope>(json, JsonOptions);
                if (envelope is null || !ValidateEnvelope(envelope))
                {
                    return false;
                }
            }
            else
            {
                var config = JsonSerializer.Deserialize<HubCommunityLinksConfig>(json, JsonOptions);
                if (config is null || !ValidateConfig(config))
                {
                    return false;
                }

                envelope = new CommunityLinksCacheEnvelope
                {
                    SchemaVersion = SupportedSchemaVersion,
                    Source = source,
                    FetchedAtUtc = this._utcNow().ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    ConfigSha256 = ComputeConfigSha256(config),
                    SignatureVerified = false,
                    ManifestKeyId = null,
                    Config = config,
                };
            }
        }
        catch (JsonException)
        {
            return false;
        }

        lock (this._sync)
        {
            var existing = this.LoadCachedEnvelopeUnsafe();
            if (existing is not null && envelope.Config.Revision < existing.Config.Revision)
            {
                return false;
            }

            this._cachedEnvelope = envelope;
            this.PersistEnvelopeUnsafe(envelope);
        }

        this.Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Returns the ordered list of community links visible in the Admin Panel, respecting the Hub
    /// <c>masterEnabled</c> kill-switch, per-link <c>enabled</c>, surface targeting, and offline cache max-age.
    /// </summary>
    /// <returns>The ordered visible links, or an empty list when disabled, unconfigured, or expired.</returns>
    public IReadOnlyList<CommunityLinkEntry> GetAdminPanelLinks()
    {
        CommunityLinksCacheEnvelope? envelope;
        lock (this._sync)
        {
            envelope = this.LoadCachedEnvelopeUnsafe();
        }

        if (envelope is null || !ValidateEnvelope(envelope))
        {
            return [];
        }

        if (!envelope.Config.MasterEnabled)
        {
            return [];
        }

        if (!TryParseUtcTimestamp(envelope.FetchedAtUtc, out var fetchedAt))
        {
            return [];
        }

        var maxAge = TimeSpan.FromDays(envelope.Config.OfflineFallbackMaxAgeDays);
        if (this._utcNow() - fetchedAt > maxAge)
        {
            return [];
        }

        return envelope.Config.Links
            .Where(link => link.Enabled
                && link.Surfaces.Contains(AdminPanelSurfaceId, StringComparer.Ordinal)
                && ValidateLink(link, envelope.Config.Revision))
            .OrderBy(link => link.Order)
            .ThenBy(link => link.Id, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Attempts to refresh community links from the configured Hub endpoint, falling back silently to the
    /// local cache when offline or unreachable.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if a fresh Hub payload was applied; otherwise <c>false</c>.</returns>
    public async Task<bool> RefreshFromHubAsync(CancellationToken cancellationToken = default)
    {
        var baseUrl = DeveloperHub.Url;
        if (this._httpClient is null || string.IsNullOrWhiteSpace(baseUrl))
        {
            return false;
        }

        var endpoint = baseUrl.TrimEnd('/') + "/api/community-links";
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            using var response = await this._httpClient.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return this.TryApplyPayload(payload, "hub-cdn-fetch");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return false;
        }
    }

    private static string ResolveDefaultCachePath()
    {
        var stateFile = DeveloperHub.StateFile;
        var directory = !string.IsNullOrWhiteSpace(stateFile)
            ? Path.GetDirectoryName(stateFile)
            : null;
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(AppContext.BaseDirectory, "save");
        }

        return Path.Combine(directory, "hub-community-links.json");
    }

    private static bool ValidateEnvelope(CommunityLinksCacheEnvelope envelope)
    {
        if (envelope.SchemaVersion != SupportedSchemaVersion
            || string.IsNullOrWhiteSpace(envelope.Source)
            || !AllowedSources.Contains(envelope.Source)
            || !TryParseUtcTimestamp(envelope.FetchedAtUtc, out _)
            || string.IsNullOrWhiteSpace(envelope.ConfigSha256)
            || !Sha256HexRegex().IsMatch(envelope.ConfigSha256)
            || envelope.Config is null)
        {
            return false;
        }

        if (envelope.ManifestKeyId is not null && !ManifestKeyIdRegex().IsMatch(envelope.ManifestKeyId))
        {
            return false;
        }

        return ValidateConfig(envelope.Config);
    }

    private static bool ValidateConfig(HubCommunityLinksConfig config)
    {
        if (config.SchemaVersion != SupportedSchemaVersion
            || config.Revision < 1
            || !TryParseUtcTimestamp(config.UpdatedAtUtc, out _)
            || config.OfflineFallbackMaxAgeDays is < 1 or > 365
            || config.SupportedLocales is not { Count: 2 }
            || !string.Equals(config.SupportedLocales[0], "en", StringComparison.Ordinal)
            || !string.Equals(config.SupportedLocales[1], "vi", StringComparison.Ordinal)
            || config.Links is null
            || config.Links.Count > MaxLinksCount)
        {
            return false;
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var link in config.Links)
        {
            if (!ValidateLink(link, config.Revision) || !seenIds.Add(link.Id))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ValidateLink(CommunityLinkEntry link, long parentRevision)
    {
        if (link is null
            || string.IsNullOrWhiteSpace(link.Id)
            || !LinkIdRegex().IsMatch(link.Id)
            || string.IsNullOrWhiteSpace(link.Kind)
            || !AllowedKinds.Contains(link.Kind)
            || !IsSafeCommunityUrl(link.Url, link.Kind)
            || link.Label is null
            || !IsSafeLabelText(link.Label.En)
            || !IsSafeLabelText(link.Label.Vi)
            || link.Surfaces is null
            || link.Surfaces.Count is < 1 or > 3
            || link.Order is < 0 or > 999
            || !TryParseUtcTimestamp(link.UpdatedAtUtc, out _)
            || link.Revision < 1
            || link.Revision > parentRevision)
        {
            return false;
        }

        var uniqueSurfaces = new HashSet<string>(StringComparer.Ordinal);
        foreach (var surface in link.Surfaces)
        {
            if (!AllowedSurfaces.Contains(surface) || !uniqueSurfaces.Add(surface))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsDeniedHostOrScheme(string value)
        => DeniedHostOrSchemeRegex().IsMatch(value);

    private static bool TryParseUtcTimestamp(string? value, out DateTimeOffset timestamp)
    {
        if (string.IsNullOrWhiteSpace(value) || !UtcTimestampRegex().IsMatch(value))
        {
            timestamp = default;
            return false;
        }

        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out timestamp);
    }

    private static string ComputeConfigSha256(HubCommunityLinksConfig config)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(config, JsonOptions);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexStringLower(hash);
    }

    private CommunityLinksCacheEnvelope? LoadCachedEnvelopeUnsafe()
    {
        if (this._cachedEnvelope is not null)
        {
            return this._cachedEnvelope;
        }

        if (!File.Exists(this._cacheFilePath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(this._cacheFilePath, Encoding.UTF8);
            var envelope = JsonSerializer.Deserialize<CommunityLinksCacheEnvelope>(json, JsonOptions);
            if (envelope is not null && ValidateEnvelope(envelope))
            {
                this._cachedEnvelope = envelope;
                return envelope;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Fail closed on corrupt or unreadable cache.
        }

        return null;
    }

    private void PersistEnvelopeUnsafe(CommunityLinksCacheEnvelope envelope)
    {
        try
        {
            var directory = Path.GetDirectoryName(this._cacheFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(envelope, JsonOptions);
            File.WriteAllText(this._cacheFilePath, json, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep in-memory state if cache file cannot be written.
        }
    }

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,3})?Z$")]
    private static partial Regex UtcTimestampRegex();

    [GeneratedRegex(@"^[a-z][a-z0-9-]{1,31}$")]
    private static partial Regex LinkIdRegex();

    [GeneratedRegex(@"^[0-9a-f]{64}$")]
    private static partial Regex Sha256HexRegex();

    [GeneratedRegex(@"^[0-9a-f]{16}$")]
    private static partial Regex ManifestKeyIdRegex();

    [GeneratedRegex(@"^https://[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)+(:[0-9]{1,5})?(/[^\s<>""']*)?$")]
    private static partial Regex SafeHttpsUrlRegex();

    [GeneratedRegex(@"^https://(([dD][iI][sS][cC][oO][rR][dD]\.[gG][gG]/[A-Za-z0-9-]+)|(([wW]{3}\.|[pP][tT][bB]\.|[cC][aA][nN][aA][rR][yY]\.)?[dD][iI][sS][cC][oO][rR][dD]\.[cC][oO][mM]/[iI][nN][vV][iI][tT][eE]/[A-Za-z0-9-]+))([?#][^\s<>""']*)?$")]
    private static partial Regex DiscordUrlRegex();

    [GeneratedRegex(@"^https://([zZ][aA][lL][oO]\.[mM][eE]|([wW]{3}\.|[oO][aA]\.)?[zZ][aA][lL][oO][aA][pP][pP]\.[cC][oO][mM])/[A-Za-z0-9._~/?=&%-]+$")]
    private static partial Regex ZaloUrlRegex();

    [GeneratedRegex(@"([gG][iI][tT][hH][uU][bB]\.[cC][oO][mM]|[gG][iI][tT][hH][uU][bB]\.[iI][oO]|[gG][iI][tT][hH][uU][bB][uU][sS][eE][rR][cC][oO][nN][tT][eE][nN][tT]\.[cC][oO][mM]|[gG][iI][sS][tT]\.[gG][iI][tT][hH][uU][bB]\.[cC][oO][mM]|[gG][iI][tT][hH][uU][bB]\.[dD][eE][vV]|[gG][iI][tT]\.[iI][oO]|[gG][iI][tT][lL][aA][bB]\.[cC][oO][mM]|^https://[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+([/:?#]|$)|^https://[lL][oO][cC][aA][lL][hH][oO][sS][tT]([/:?#]|$)|^https://[^/]*\.([lL][oO][cC][aA][lL]|[iI][nN][vV][aA][lL][iI][dD])([/:?#]|$)|[jJ][aA][vV][aA][sS][cC][rR][iI][pP][tT]:|[dD][aA][tT][aA]:)")]
    private static partial Regex DeniedHostOrSchemeRegex();

    /// <summary>Root Hub community links configuration (<c>HubCommunityLinksConfigV1</c>).</summary>
    public sealed class HubCommunityLinksConfig
    {
        /// <summary>Gets or sets the schema version (must be 1).</summary>
        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; }

        /// <summary>Gets or sets a value indicating whether community links are globally enabled by the Hub.</summary>
        [JsonPropertyName("masterEnabled")]
        public bool MasterEnabled { get; set; }

        /// <summary>Gets or sets the monotonic revision number.</summary>
        [JsonPropertyName("revision")]
        public long Revision { get; set; }

        /// <summary>Gets or sets the UTC timestamp when this revision was published.</summary>
        [JsonPropertyName("updatedAtUtc")]
        public string UpdatedAtUtc { get; set; } = string.Empty;

        /// <summary>Gets or sets the maximum number of days an offline local cache remains valid.</summary>
        [JsonPropertyName("offlineFallbackMaxAgeDays")]
        public int OfflineFallbackMaxAgeDays { get; set; }

        /// <summary>Gets or sets the supported locales (must be <c>["en", "vi"]</c>).</summary>
        [JsonPropertyName("supportedLocales")]
        public List<string> SupportedLocales { get; set; } = [];

        /// <summary>Gets or sets the configured community links.</summary>
        [JsonPropertyName("links")]
        public List<CommunityLinkEntry> Links { get; set; } = [];
    }

    /// <summary>A single Hub-configured community link entry.</summary>
    public sealed class CommunityLinkEntry
    {
        /// <summary>Gets or sets the stable lowercase slug identifier.</summary>
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets the link category (<c>discord</c>, <c>zalo</c>, <c>official-site</c>, or <c>support</c>).</summary>
        [JsonPropertyName("kind")]
        public string Kind { get; set; } = string.Empty;

        /// <summary>Gets or sets a value indicating whether this link is enabled.</summary>
        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the strict HTTPS URL.</summary>
        [JsonPropertyName("url")]
        public string Url { get; set; } = string.Empty;

        /// <summary>Gets or sets the localized EN/VI button labels.</summary>
        [JsonPropertyName("label")]
        public LocalizedLabel Label { get; set; } = new();

        /// <summary>Gets or sets the permitted UI surfaces.</summary>
        [JsonPropertyName("surfaces")]
        public List<string> Surfaces { get; set; } = [];

        /// <summary>Gets or sets the ascending sort order.</summary>
        [JsonPropertyName("order")]
        public int Order { get; set; }

        /// <summary>Gets or sets the UTC timestamp when this link was updated.</summary>
        [JsonPropertyName("updatedAtUtc")]
        public string UpdatedAtUtc { get; set; } = string.Empty;

        /// <summary>Gets or sets the per-link revision.</summary>
        [JsonPropertyName("revision")]
        public long Revision { get; set; }

        /// <summary>Gets or sets whether the link opens externally.</summary>
        [JsonPropertyName("openExternally")]
        public bool? OpenExternally { get; set; }
    }

    /// <summary>EN/VI localized label pair.</summary>
    public sealed class LocalizedLabel
    {
        /// <summary>Gets or sets the English label.</summary>
        [JsonPropertyName("en")]
        public string En { get; set; } = string.Empty;

        /// <summary>Gets or sets the Vietnamese label.</summary>
        [JsonPropertyName("vi")]
        public string Vi { get; set; } = string.Empty;
    }

    /// <summary>Local cache envelope wrapping a <see cref="HubCommunityLinksConfig"/>.</summary>
    public sealed class CommunityLinksCacheEnvelope
    {
        /// <summary>Gets or sets the envelope schema version (must be 1).</summary>
        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; }

        /// <summary>Gets or sets the payload provenance.</summary>
        [JsonPropertyName("source")]
        public string Source { get; set; } = string.Empty;

        /// <summary>Gets or sets the UTC timestamp when the payload was fetched/cached.</summary>
        [JsonPropertyName("fetchedAtUtc")]
        public string FetchedAtUtc { get; set; } = string.Empty;

        /// <summary>Gets or sets the lowercase SHA-256 hex digest of the config.</summary>
        [JsonPropertyName("configSha256")]
        public string ConfigSha256 { get; set; } = string.Empty;

        /// <summary>Gets or sets whether the enclosing manifest signature was verified.</summary>
        [JsonPropertyName("signatureVerified")]
        public bool SignatureVerified { get; set; }

        /// <summary>Gets or sets the 16-hex Ed25519 key identifier, or null.</summary>
        [JsonPropertyName("manifestKeyId")]
        public string? ManifestKeyId { get; set; }

        /// <summary>Gets or sets the community links configuration.</summary>
        [JsonPropertyName("config")]
        public HubCommunityLinksConfig Config { get; set; } = new();
    }
}
