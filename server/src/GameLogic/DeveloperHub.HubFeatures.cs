// <copyright file="DeveloperHub.HubFeatures.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.MapStudio;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;

/// <summary>
/// Server-side Hub synchronization for community links, player ratings, contests, settings presets,
/// signed seasonal/studio packs, and per-server encyclopedia snapshots.
/// </summary>
public static partial class DeveloperHub
{
    private static readonly Lock HubFeaturesLock = new();
    private static JsonNode? _latestCommunityLinks;
    private static JsonNode? _latestPresets;
    private static JsonNode? _latestContests;

    /// <summary>Result of a Hub feature fetch or submission.</summary>
    /// <param name="Ok">Whether the Hub accepted or returned the payload.</param>
    /// <param name="StatusCode">HTTP status code (0 on network failure or unconfigured Hub).</param>
    /// <param name="Payload">Parsed JSON response payload, if any.</param>
    /// <param name="Error">Short error text on failure.</param>
    public sealed record HubSyncCallResult(bool Ok, int StatusCode, JsonNode? Payload, string Error = "");

    /// <summary>Summary of a periodic Hub feature synchronization cycle.</summary>
    /// <param name="CommunityLinks">Community links fetch result.</param>
    /// <param name="Presets">Public presets fetch result.</param>
    /// <param name="Contests">Active contests fetch result.</param>
    /// <param name="MapPack">Signed Map Studio pack fetch/verification result.</param>
    /// <param name="CustomPack">Signed Custom Modules pack fetch/verification result.</param>
    public sealed record HubSyncSnapshot(
        HubSyncCallResult CommunityLinks,
        HubSyncCallResult Presets,
        HubSyncCallResult Contests,
        HubSyncCallResult? MapPack,
        HubSyncCallResult? CustomPack);

    /// <summary>Gets the most recently fetched community links snapshot, if any.</summary>
    public static JsonNode? LatestCommunityLinks
    {
        get { lock (HubFeaturesLock) { return _latestCommunityLinks?.DeepClone(); } }
    }

    /// <summary>Gets the most recently fetched public presets snapshot, if any.</summary>
    public static JsonNode? LatestPresets
    {
        get { lock (HubFeaturesLock) { return _latestPresets?.DeepClone(); } }
    }

    /// <summary>Gets the most recently fetched contests snapshot, if any.</summary>
    public static JsonNode? LatestContests
    {
        get { lock (HubFeaturesLock) { return _latestContests?.DeepClone(); } }
    }

    /// <summary>Returns the save folder derived from <see cref="StateFile"/>, or <see langword="null"/> if unset.</summary>
    public static string? SaveFolderFromStateFile()
        => StateFile is { } file && !string.IsNullOrWhiteSpace(file)
            ? Path.GetDirectoryName(Path.GetFullPath(file))
            : null;

    /// <summary>Fetches Discord/Zalo community links from <c>GET /api/community-links</c> and caches the snapshot.</summary>
    public static async Task<HubSyncCallResult> FetchCommunityLinksAsync(
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        var res = await SendHubGetAsync(hubBaseUrl, "/api/community-links", client, cancellationToken).ConfigureAwait(false);
        if (res.Ok && res.Payload is not null)
        {
            lock (HubFeaturesLock)
            {
                _latestCommunityLinks = res.Payload.DeepClone();
            }
        }

        return res;
    }

    /// <summary>Fetches rating summary for a server from <c>GET /api/votes/{code}</c>.</summary>
    public static Task<HubSyncCallResult> FetchServerRatingsAsync(
        string serverCode,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        var clean = Uri.EscapeDataString((serverCode ?? string.Empty).Trim().ToLowerInvariant());
        return string.IsNullOrEmpty(clean)
            ? Task.FromResult(new HubSyncCallResult(false, 0, null, "invalid_server_code"))
            : SendHubGetAsync(hubBaseUrl, $"/api/votes/{clean}", client, cancellationToken);
    }

    /// <summary>Submits a player rating to <c>POST /api/votes</c> (requires host sign-in).</summary>
    public static Task<HubSyncCallResult> SubmitServerVoteAsync(
        string serverCode,
        int stars,
        string comment,
        string challengeToken,
        string? voterSessionId = null,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default,
        string? accountToken = null)
    {
        var body = new JsonObject
        {
            ["serverCode"] = (serverCode ?? string.Empty).Trim().ToLowerInvariant(),
            ["stars"] = Math.Clamp(stars, 1, 5),
            ["comment"] = (comment ?? string.Empty).Trim(),
            ["challengeToken"] = (challengeToken ?? string.Empty).Trim(),
        };
        if (!string.IsNullOrWhiteSpace(voterSessionId))
        {
            body["voterSessionId"] = voterSessionId.Trim();
        }

        return SendHubPostAsync(hubBaseUrl, "/api/votes", body, client, accountToken, cancellationToken);
    }

    /// <summary>Fetches active cross-server contests from <c>GET /api/contests</c> and caches the snapshot.</summary>
    public static async Task<HubSyncCallResult> FetchContestsAsync(
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        var res = await SendHubGetAsync(hubBaseUrl, "/api/contests", client, cancellationToken).ConfigureAwait(false);
        if (res.Ok && res.Payload is not null)
        {
            lock (HubFeaturesLock)
            {
                _latestContests = res.Payload.DeepClone();
            }
        }

        return res;
    }

    /// <summary>Submits a host-attested contest standing to <c>POST /api/contests</c> (requires host sign-in).</summary>
    public static Task<HubSyncCallResult> SubmitContestStandingAsync(
        string contestId,
        string serverCode,
        string serverName,
        string season,
        int score,
        string label,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default,
        string? accountToken = null)
    {
        var body = new JsonObject
        {
            ["contestId"] = (contestId ?? string.Empty).Trim().ToLowerInvariant(),
            ["serverCode"] = (serverCode ?? string.Empty).Trim().ToLowerInvariant(),
            ["serverName"] = (serverName ?? string.Empty).Trim(),
            ["season"] = (season ?? string.Empty).Trim().ToLowerInvariant(),
            ["score"] = Math.Max(0, score),
            ["label"] = (label ?? string.Empty).Trim(),
        };
        return SendHubPostAsync(hubBaseUrl, "/api/contests", body, client, accountToken, cancellationToken);
    }

    /// <summary>Fetches public presets from <c>GET /api/presets</c> and caches the snapshot.</summary>
    public static async Task<HubSyncCallResult> FetchPresetsAsync(
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        var res = await SendHubGetAsync(hubBaseUrl, "/api/presets", client, cancellationToken).ConfigureAwait(false);
        if (res.Ok && res.Payload is not null)
        {
            lock (HubFeaturesLock)
            {
                _latestPresets = res.Payload.DeepClone();
            }
        }

        return res;
    }

    /// <summary>Publishes a settings preset to <c>POST /api/presets</c> (requires host sign-in).</summary>
    public static Task<HubSyncCallResult> PublishPresetAsync(
        string presetId,
        string title,
        string season,
        JsonObject settings,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default,
        string? accountToken = null)
    {
        var body = new JsonObject
        {
            ["presetId"] = (presetId ?? string.Empty).Trim().ToLowerInvariant(),
            ["title"] = (title ?? string.Empty).Trim(),
            ["season"] = (season ?? string.Empty).Trim().ToLowerInvariant(),
            ["settings"] = settings?.DeepClone() ?? new JsonObject(),
        };
        return SendHubPostAsync(hubBaseUrl, "/api/presets", body, client, accountToken, cancellationToken);
    }

    /// <summary>
    /// Downloads a signed seasonal Map Studio or Custom Module pack from <c>GET /api/studio-signed-pack</c>,
    /// verifies its Ed25519 signature, host binding, expiry, and monotonic revision using the existing
    /// <see cref="SignedMapPackVerifier"/> / <see cref="SignedCustomPackVerifier"/>, and caches it locally
    /// only when all checks pass.
    /// </summary>
    public static Task<HubSyncCallResult> DownloadStudioSignedPackAsync(
        string hostId,
        string kind = "map",
        string? saveFolder = null,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
        => DownloadStudioSignedPackAsync(hostId, kind, saveFolder, hubBaseUrl, client, trustedKeysByKid: null, policySwitches: null, nowUtc: null, cancellationToken);

    internal static async Task<HubSyncCallResult> DownloadStudioSignedPackAsync(
        string hostId,
        string kind,
        string? saveFolder,
        string? hubBaseUrl,
        HttpClient? client,
        IReadOnlyDictionary<string, byte[]>? trustedKeysByKid,
        IReadOnlyDictionary<string, bool>? policySwitches,
        DateTimeOffset? nowUtc,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Url))
        {
            return new HubSyncCallResult(false, 0, null, "hub_unconfigured");
        }

        var baseUrl = string.IsNullOrWhiteSpace(hubBaseUrl) ? Url : hubBaseUrl.TrimEnd('/');
        var cleanHost = (hostId ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(cleanHost))
        {
            return new HubSyncCallResult(false, 0, null, "invalid_host_id");
        }

        var cleanKind = string.Equals(kind, "custom", StringComparison.OrdinalIgnoreCase) ? "custom" : "map";
        byte[] rawBytes;
        int statusCode;
        try
        {
            using var response = await (client ?? DefaultClient)
                .GetAsync($"{baseUrl}/api/studio-signed-pack?hostId={Uri.EscapeDataString(cleanHost)}&kind={cleanKind}", cancellationToken)
                .ConfigureAwait(false);
            statusCode = (int)response.StatusCode;
            rawBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new HubSyncCallResult(false, statusCode, TryParse(rawBytes), System.Text.Encoding.UTF8.GetString(rawBytes));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new HubSyncCallResult(false, 0, null, ex.Message);
        }

        if (!TryReadEnvelopeMetadata(rawBytes, out var realmKey, out var seasonCode, out var mapId, out var newRevision))
        {
            return new HubSyncCallResult(false, statusCode, null, "invalid_pack_envelope");
        }

        var targetFolder = !string.IsNullOrWhiteSpace(saveFolder) ? saveFolder : SaveFolderFromStateFile();
        var outPath = ResolveStudioPackPath(targetFolder, cleanKind, realmKey, mapId);
        if (!TryReadExistingPackRevision(outPath, out var existingRevision))
        {
            return new HubSyncCallResult(false, statusCode, null, "existing_pack_unreadable");
        }
        var keys = trustedKeysByKid ?? BuildTrustedDocumentKeys();
        var switches = policySwitches ?? BuildVerifiedPolicySwitches();
        var context = new SignedPackVerificationContext
        {
            HostId = cleanHost,
            RealmKey = realmKey,
            SeasonCode = seasonCode,
            NowUtc = nowUtc ?? DateTimeOffset.UtcNow,
            TrustedKeysByKid = keys,
            VerifiedPolicySwitches = switches,
            LastAppliedRevision = existingRevision,
            AllowEqualRevisionOnReload = true,
        };

        var verified = cleanKind == "custom"
            ? VerifyCustomPack(rawBytes, context)
            : VerifyMapPack(rawBytes, context);
        if (!verified.Ok)
        {
            return new HubSyncCallResult(false, statusCode, null, verified.Error);
        }

        if (existingRevision > 0 && newRevision < existingRevision)
        {
            return new HubSyncCallResult(false, statusCode, null, "stale_revision");
        }

        if (outPath is not null && newRevision > existingRevision)
        {
            var dir = Path.GetDirectoryName(outPath)!;
            Directory.CreateDirectory(dir);
            var tempPath = Path.Combine(dir, $"{Path.GetFileName(outPath)}.{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllBytesAsync(tempPath, rawBytes, cancellationToken).ConfigureAwait(false);
                File.Move(tempPath, outPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch (IOException) { }
                }
            }
        }

        return new HubSyncCallResult(true, statusCode, TryParse(rawBytes));
    }

    /// <summary>Uploads a server encyclopedia snapshot (items, monsters, maps) to <c>POST /api/encyclopedia/{code}</c> (requires host sign-in).</summary>
    public static Task<HubSyncCallResult> SyncEncyclopediaAsync(
        string serverCode,
        JsonObject payload,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default,
        string? accountToken = null)
    {
        var clean = Uri.EscapeDataString((serverCode ?? string.Empty).Trim().ToLowerInvariant());
        return string.IsNullOrEmpty(clean)
            ? Task.FromResult(new HubSyncCallResult(false, 0, null, "invalid_server_code"))
            : SendHubPostAsync(hubBaseUrl, $"/api/encyclopedia/{clean}", payload ?? new JsonObject(), client, accountToken, cancellationToken);
    }

    /// <summary>
    /// Periodic Hub sync called by <see cref="HNMO.Startup.DeveloperHubWeeklyService"/> to refresh
    /// community links, presets, contests, and signed seasonal packs.
    /// </summary>
    public static async Task<HubSyncSnapshot> SyncHubFeaturesOnceAsync(
        string hostId,
        string? saveFolder = null,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        var targetFolder = !string.IsNullOrWhiteSpace(saveFolder) ? saveFolder : SaveFolderFromStateFile();
        var links = await FetchCommunityLinksAsync(hubBaseUrl, client, cancellationToken).ConfigureAwait(false);
        var presets = await FetchPresetsAsync(hubBaseUrl, client, cancellationToken).ConfigureAwait(false);
        var contests = await FetchContestsAsync(hubBaseUrl, client, cancellationToken).ConfigureAwait(false);
        HubSyncCallResult? mapPack = null;
        HubSyncCallResult? customPack = null;
        if (!string.IsNullOrWhiteSpace(hostId))
        {
            mapPack = await DownloadStudioSignedPackAsync(hostId, "map", targetFolder, hubBaseUrl, client, cancellationToken).ConfigureAwait(false);
            customPack = await DownloadStudioSignedPackAsync(hostId, "custom", targetFolder, hubBaseUrl, client, cancellationToken).ConfigureAwait(false);
        }

        return new HubSyncSnapshot(links, presets, contests, mapPack, customPack);
    }

    private static (bool Ok, string Error) VerifyMapPack(byte[] rawBytes, SignedPackVerificationContext context)
    {
        var res = new SignedMapPackVerifier().Verify(rawBytes, context);
        return res.IsValid ? (true, string.Empty) : (false, res.MessageEn);
    }

    private static (bool Ok, string Error) VerifyCustomPack(byte[] rawBytes, SignedPackVerificationContext context)
    {
        var res = new SignedCustomPackVerifier().Verify(rawBytes, context);
        return res.IsValid ? (true, string.Empty) : (false, res.MessageEn);
    }

    private static Dictionary<string, byte[]> BuildTrustedDocumentKeys()
    {
        var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var pem in SecurityKeys.Documents)
        {
            var raw = new byte[Ed25519Verifier.PublicKeySize];
            if (Ed25519Verifier.TryParsePemPublicKey(pem, raw, out var kid) && !string.IsNullOrEmpty(kid))
            {
                map[kid] = raw;
            }
        }

        return map;
    }

    private static Dictionary<string, bool> BuildVerifiedPolicySwitches()
    {
        var policy = EvaluateFeaturePolicy();
        var map = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["map-studio:enabled"] = policy.IsFeatureAllowed("map-studio:enabled"),
            ["custom:titles-and-crest-glow"] = policy.IsFeatureAllowed("custom:titles-and-crest-glow"),
            ["custom:shader-tint-reskin"] = policy.IsFeatureAllowed("custom:shader-tint-reskin"),
            ["custom:monster-invasion-builder"] = policy.IsFeatureAllowed("custom:monster-invasion-builder"),
            ["custom:map-weather-festival"] = policy.IsFeatureAllowed("custom:map-weather-festival"),
            ["custom:rank-badge-and-rings"] = policy.IsFeatureAllowed("custom:rank-badge-and-rings"),
        };
        return map;
    }

    private static string NormalizeRealmSegment(string? realmKey)
    {
        if (string.IsNullOrWhiteSpace(realmKey))
        {
            return "default";
        }

        var trimmed = realmKey.Trim().ToLowerInvariant();
        foreach (var ch in trimmed)
        {
            if (!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-' || ch == '_'))
            {
                return "default";
            }
        }

        return trimmed;
    }

    private static string? ResolveStudioPackPath(string? saveFolder, string cleanKind, string realmKey, int mapId)
    {
        if (string.IsNullOrWhiteSpace(saveFolder))
        {
            return null;
        }

        var realmDir = Path.Combine(saveFolder, "studio-packs", NormalizeRealmSegment(realmKey));
        return cleanKind == "custom"
            ? Path.Combine(realmDir, "custom.json")
            : Path.Combine(realmDir, $"map-{Math.Max(0, mapId)}.json");
    }

    private static bool TryReadEnvelopeMetadata(ReadOnlySpan<byte> rawBytes, out string realmKey, out string seasonCode, out int mapId, out long revision)
    {
        realmKey = string.Empty;
        seasonCode = string.Empty;
        mapId = 0;
        revision = 0;
        try
        {
            using var doc = JsonDocument.Parse(rawBytes.ToArray());
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("signatureBase64Url", out var sigEl) || sigEl.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(sigEl.GetString())
                || !doc.RootElement.TryGetProperty("payload", out var payloadEl) || payloadEl.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (payloadEl.TryGetProperty("realmKey", out var rk) && rk.ValueKind == JsonValueKind.String)
            {
                realmKey = rk.GetString() ?? string.Empty;
            }

            if (payloadEl.TryGetProperty("seasonCode", out var sc) && sc.ValueKind == JsonValueKind.String)
            {
                seasonCode = sc.GetString() ?? string.Empty;
            }

            if (payloadEl.TryGetProperty("mapId", out var mId) && mId.ValueKind == JsonValueKind.Number && mId.TryGetInt32(out var parsedMapId))
            {
                mapId = parsedMapId;
            }

            if (payloadEl.TryGetProperty("revision", out var rev) && rev.ValueKind == JsonValueKind.Number && rev.TryGetInt64(out var r))
            {
                revision = r;
            }

            return !string.IsNullOrWhiteSpace(realmKey) && !string.IsNullOrWhiteSpace(seasonCode) && revision > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryReadExistingPackRevision(string? outPath, out long revision)
    {
        revision = 0;
        if (string.IsNullOrWhiteSpace(outPath) || !File.Exists(outPath))
        {
            return true;
        }

        try
        {
            var bytes = File.ReadAllBytes(outPath);
            return TryReadEnvelopeMetadata(bytes, out _, out _, out _, out revision);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static JsonNode? TryParse(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(bytes);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<HubSyncCallResult> SendHubGetAsync(
        string? hubBaseUrl,
        string path,
        HttpClient? client,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Url))
        {
            return new HubSyncCallResult(false, 0, null, "hub_unconfigured");
        }

        var baseUrl = string.IsNullOrWhiteSpace(hubBaseUrl) ? Url : hubBaseUrl.TrimEnd('/');
        try
        {
            using var response = await (client ?? DefaultClient).GetAsync($"{baseUrl}{path}", cancellationToken).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var text = System.Text.Encoding.UTF8.GetString(bytes);
            return new HubSyncCallResult(response.IsSuccessStatusCode, (int)response.StatusCode, TryParse(bytes), response.IsSuccessStatusCode ? string.Empty : text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new HubSyncCallResult(false, 0, null, ex.Message);
        }
    }

    private static async Task<HubSyncCallResult> SendHubPostAsync(
        string? hubBaseUrl,
        string path,
        JsonObject payload,
        HttpClient? client,
        string? accountToken,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Url))
        {
            return new HubSyncCallResult(false, 0, null, "hub_unconfigured");
        }

        var token = !string.IsNullOrWhiteSpace(accountToken) ? accountToken.Trim() : ReadState().HostAccountToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            return new HubSyncCallResult(false, 0, null, "host_sign_in_required");
        }

        var baseUrl = string.IsNullOrWhiteSpace(hubBaseUrl) ? Url : hubBaseUrl.TrimEnd('/');
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}{path}") { Content = JsonContent.Create(payload) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("X-HNMO-Account", "1");
            using var response = await (client ?? DefaultClient).SendAsync(request, cancellationToken).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var text = System.Text.Encoding.UTF8.GetString(bytes);
            return new HubSyncCallResult(response.IsSuccessStatusCode, (int)response.StatusCode, TryParse(bytes), response.IsSuccessStatusCode ? string.Empty : text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new HubSyncCallResult(false, 0, null, ex.Message);
        }
    }
}
