// <copyright file="DeveloperHub.HubFeatures.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Net;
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
using Microsoft.Extensions.Logging;

/// <summary>
/// On-demand server-side Hub synchronization for community links, player ratings, contests,
/// signed seasonal/studio packs, and per-server encyclopedia snapshots.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>Result of a Hub feature fetch or submission.</summary>
    /// <param name="Ok">Whether the Hub accepted or returned the payload.</param>
    /// <param name="StatusCode">HTTP status code (0 on network failure or unconfigured Hub).</param>
    /// <param name="Payload">Parsed JSON response payload, if any.</param>
    /// <param name="Error">Short error text on failure.</param>
    public sealed record HubSyncCallResult(bool Ok, int StatusCode, JsonNode? Payload, string Error = "");

    /// <summary>Returns the save folder derived from <see cref="StateFile"/>, or <see langword="null"/> if unset.</summary>
    public static string? SaveFolderFromStateFile()
        => StateFile is { } file && !string.IsNullOrWhiteSpace(file)
            ? Path.GetDirectoryName(Path.GetFullPath(file))
            : null;

    /// <summary>Fetches Discord/Zalo community links on demand from <c>GET /api/community-links</c>.</summary>
    public static Task<HubSyncCallResult> FetchCommunityLinksAsync(
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
        => SendHubGetAsync(hubBaseUrl, "/api/community-links", client, cancellationToken);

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

    /// <summary>Fetches active cross-server contests on demand from <c>GET /api/contests</c>.</summary>
    public static Task<HubSyncCallResult> FetchContestsAsync(
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
        => SendHubGetAsync(hubBaseUrl, "/api/contests", client, cancellationToken);

    /// <summary>
    /// Submits a host-attested, aggregate-only contest standing (no player names) to <c>POST /api/contests/submit</c>
    /// matching <c>hnmobug/netlify/functions/contests.mts</c>. Fails closed (sends nothing) unless <paramref name="enabled"/> is <see langword="true"/>.
    /// </summary>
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
        string? accountToken = null,
        bool enabled = false,
        string? machine = null,
        string? labelVi = null,
        string? badgeId = null)
    {
        if (!enabled)
        {
            return Task.FromResult(new HubSyncCallResult(false, 0, "disabled", string.Empty));
        }

        var body = new JsonObject
        {
            ["machine"] = (machine ?? string.Empty).Trim().ToLowerInvariant(),
            ["contestId"] = (contestId ?? string.Empty).Trim().ToLowerInvariant(),
            ["serverCode"] = (serverCode ?? string.Empty).Trim().ToLowerInvariant(),
            ["metricLabel"] = new JsonObject
            {
                ["en"] = (label ?? "Points").Trim(),
                ["vi"] = string.IsNullOrWhiteSpace(labelVi) ? (label ?? "Điểm").Trim() : labelVi.Trim(),
            },
            ["displayScore"] = Math.Max(0, score),
        };
        if (!string.IsNullOrWhiteSpace(badgeId))
        {
            body["badgeId"] = badgeId.Trim();
        }

        return SendHubPostAsync(hubBaseUrl, "/api/contests/submit", body, client, accountToken, cancellationToken);
    }

    /// <summary>
    /// Downloads a signed seasonal Map Studio or Custom Module pack from <c>GET /api/studio-signed-pack</c>
    /// only when the feature switch is enabled, verifies its Ed25519 signature, host binding, expiry, and
    /// monotonic revision via <see cref="SignedMapPackVerifier"/> / <see cref="SignedCustomPackVerifier"/>,
    /// and writes it atomically under <c>studio-packs/{realmKey}/</c>.
    /// </summary>
    public static Task<HubSyncCallResult> DownloadStudioSignedPackAsync(
        string hostId,
        string kind = "map",
        string? saveFolder = null,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
        => DownloadStudioSignedPackAsync(hostId, kind, saveFolder, hubBaseUrl, client, trustedKeysByKid: null, policySwitches: null, nowUtc: null, logger: null, cancellationToken);

    internal static async Task<HubSyncCallResult> DownloadStudioSignedPackAsync(
        string hostId,
        string kind,
        string? saveFolder,
        string? hubBaseUrl,
        HttpClient? client,
        IReadOnlyDictionary<string, byte[]>? trustedKeysByKid,
        IReadOnlyDictionary<string, bool>? policySwitches,
        DateTimeOffset? nowUtc,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Url))
        {
            return new HubSyncCallResult(false, 0, null, "hub_unconfigured");
        }

        var cleanHost = (hostId ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(cleanHost))
        {
            return new HubSyncCallResult(false, 0, null, "invalid_host_id");
        }

        var cleanKind = string.Equals(kind, "custom", StringComparison.OrdinalIgnoreCase) ? "custom" : "map";
        var switches = policySwitches ?? BuildVerifiedPolicySwitches();
        if (!IsPackSwitchEnabled(cleanKind, switches))
        {
            return new HubSyncCallResult(false, 0, null, "feature_disabled");
        }

        var baseUrl = string.IsNullOrWhiteSpace(hubBaseUrl) ? Url : hubBaseUrl.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(Url) || string.IsNullOrWhiteSpace(baseUrl))
        {
            return new HubSyncCallResult(false, 0, null, "hub_unconfigured");
        }

        byte[] rawBytes;
        int statusCode;
        try
        {
            using var response = await (client ?? DefaultClient)
                .GetAsync($"{baseUrl}/api/studio-signed-pack?hostId={Uri.EscapeDataString(cleanHost)}&kind={cleanKind}", cancellationToken)
                .ConfigureAwait(false);
            statusCode = (int)response.StatusCode;
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new HubSyncCallResult(false, 404, null, "not_found");
            }

            rawBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new HubSyncCallResult(false, statusCode, TryParse(rawBytes), System.Text.Encoding.UTF8.GetString(rawBytes));
            }
        }
        catch (HttpRequestException ex)
        {
            return new HubSyncCallResult(false, 0, null, ex.Message);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new HubSyncCallResult(false, 0, null, ex.Message);
        }

        if (!TryReadEnvelopeMetadata(rawBytes, out var realmKey, out var seasonCode, out var mapId, out var newRevision))
        {
            return new HubSyncCallResult(false, statusCode, null, "invalid_pack_envelope");
        }

        var targetFolder = !string.IsNullOrWhiteSpace(saveFolder) ? saveFolder : SaveFolderFromStateFile();
        var outPath = ResolveStudioPackPath(targetFolder, cleanKind, realmKey, mapId);
        var existingRevision = ReadExistingPackRevision(outPath, out var existingCorrupt);

        var keys = trustedKeysByKid ?? BuildTrustedDocumentKeys();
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
                if (existingCorrupt)
                {
                    QuarantineCorruptPackFile(outPath, logger);
                }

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

    private static bool IsPackSwitchEnabled(string cleanKind, IReadOnlyDictionary<string, bool> switches)
    {
        if (cleanKind == "map")
        {
            return switches.TryGetValue("map-studio:enabled", out var on) && on;
        }

        return (switches.TryGetValue("custom:titles-and-crest-glow", out var t) && t)
            || (switches.TryGetValue("custom:shader-tint-reskin", out var s) && s)
            || (switches.TryGetValue("custom:monster-invasion-builder", out var m) && m)
            || (switches.TryGetValue("custom:map-weather-festival", out var w) && w)
            || (switches.TryGetValue("custom:rank-badge-and-rings", out var r) && r);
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
        return new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["map-studio:enabled"] = policy.IsFeatureAllowed("map-studio:enabled"),
            ["custom:titles-and-crest-glow"] = policy.IsFeatureAllowed("custom:titles-and-crest-glow"),
            ["custom:shader-tint-reskin"] = policy.IsFeatureAllowed("custom:shader-tint-reskin"),
            ["custom:monster-invasion-builder"] = policy.IsFeatureAllowed("custom:monster-invasion-builder"),
            ["custom:map-weather-festival"] = policy.IsFeatureAllowed("custom:map-weather-festival"),
            ["custom:rank-badge-and-rings"] = policy.IsFeatureAllowed("custom:rank-badge-and-rings"),
        };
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

    private static long ReadExistingPackRevision(string? outPath, out bool isCorrupt)
    {
        isCorrupt = false;
        if (string.IsNullOrWhiteSpace(outPath) || !File.Exists(outPath))
        {
            return 0;
        }

        try
        {
            var bytes = File.ReadAllBytes(outPath);
            if (TryReadEnvelopeMetadata(bytes, out _, out _, out _, out var revision))
            {
                return revision;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        isCorrupt = true;
        return 0;
    }

    private static void QuarantineCorruptPackFile(string outPath, ILogger? logger)
    {
        if (!File.Exists(outPath))
        {
            return;
        }

        try
        {
            var backupPath = $"{outPath}.corrupt-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.bak";
            File.Move(outPath, backupPath, overwrite: true);
            logger?.LogWarning("HNMO developer hub: damaged signed pack {Path} moved to {BackupPath}.", outPath, backupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.LogWarning(ex, "HNMO developer hub: failed to move damaged signed pack {Path} aside.", outPath);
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
        var baseUrl = string.IsNullOrWhiteSpace(hubBaseUrl) ? Url : hubBaseUrl.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(Url) || string.IsNullOrWhiteSpace(baseUrl))
        {
            return new HubSyncCallResult(false, 0, null, "hub_unconfigured");
        }

        try
        {
            using var response = await (client ?? DefaultClient).GetAsync($"{baseUrl}{path}", cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new HubSyncCallResult(false, 404, null, "not_found");
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var text = System.Text.Encoding.UTF8.GetString(bytes);
            return new HubSyncCallResult(response.IsSuccessStatusCode, (int)response.StatusCode, TryParse(bytes), response.IsSuccessStatusCode ? string.Empty : text);
        }
        catch (HttpRequestException ex)
        {
            return new HubSyncCallResult(false, 0, null, ex.Message);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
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
        var baseUrl = string.IsNullOrWhiteSpace(hubBaseUrl) ? Url : hubBaseUrl.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(Url) || string.IsNullOrWhiteSpace(baseUrl))
        {
            return new HubSyncCallResult(false, 0, null, "hub_unconfigured");
        }

        var token = !string.IsNullOrWhiteSpace(accountToken) ? accountToken.Trim() : ReadState().HostAccountToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            return new HubSyncCallResult(false, 0, null, "host_sign_in_required");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}{path}") { Content = JsonContent.Create(payload) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("X-HNMO-Account", "1");
            using var response = await (client ?? DefaultClient).SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new HubSyncCallResult(false, 404, null, "not_found");
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var text = System.Text.Encoding.UTF8.GetString(bytes);
            return new HubSyncCallResult(response.IsSuccessStatusCode, (int)response.StatusCode, TryParse(bytes), response.IsSuccessStatusCode ? string.Empty : text);
        }
        catch (HttpRequestException ex)
        {
            return new HubSyncCallResult(false, 0, null, ex.Message);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new HubSyncCallResult(false, 0, null, ex.Message);
        }
    }
}
