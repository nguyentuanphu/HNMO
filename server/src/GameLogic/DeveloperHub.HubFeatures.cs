// <copyright file="DeveloperHub.HubFeatures.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

/// <summary>
/// Server-side Hub synchronization for community links, player ratings, contests, settings presets,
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

    /// <summary>Fetches Discord/Zalo community links from <c>GET /api/community-links</c>.</summary>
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

    /// <summary>Submits a player rating to <c>POST /api/votes</c>.</summary>
    public static Task<HubSyncCallResult> SubmitServerVoteAsync(
        string serverCode,
        int stars,
        string comment,
        string challengeToken,
        string? voterSessionId = null,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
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

        return SendHubPostAsync(hubBaseUrl, "/api/votes", body, client, cancellationToken);
    }

    /// <summary>Fetches active cross-server contests from <c>GET /api/contests</c>.</summary>
    public static Task<HubSyncCallResult> FetchContestsAsync(
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
        => SendHubGetAsync(hubBaseUrl, "/api/contests", client, cancellationToken);

    /// <summary>Submits a host-attested contest standing to <c>POST /api/contests</c>.</summary>
    public static Task<HubSyncCallResult> SubmitContestStandingAsync(
        string contestId,
        string serverCode,
        string serverName,
        string season,
        int score,
        string label,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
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
        return SendHubPostAsync(hubBaseUrl, "/api/contests", body, client, cancellationToken);
    }

    /// <summary>Fetches public presets from <c>GET /api/presets</c>.</summary>
    public static Task<HubSyncCallResult> FetchPresetsAsync(
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
        => SendHubGetAsync(hubBaseUrl, "/api/presets", client, cancellationToken);

    /// <summary>Publishes a settings preset to <c>POST /api/presets</c>.</summary>
    public static Task<HubSyncCallResult> PublishPresetAsync(
        string presetId,
        string title,
        string season,
        JsonObject settings,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        var body = new JsonObject
        {
            ["presetId"] = (presetId ?? string.Empty).Trim().ToLowerInvariant(),
            ["title"] = (title ?? string.Empty).Trim(),
            ["season"] = (season ?? string.Empty).Trim().ToLowerInvariant(),
            ["settings"] = settings?.DeepClone() ?? new JsonObject(),
        };
        return SendHubPostAsync(hubBaseUrl, "/api/presets", body, client, cancellationToken);
    }

    /// <summary>
    /// Downloads a signed seasonal Map Studio or Custom Module pack from <c>GET /api/studio-signed-pack</c>
    /// and caches it locally when <paramref name="saveFolder"/> is provided.
    /// </summary>
    public static async Task<HubSyncCallResult> DownloadStudioSignedPackAsync(
        string hostId,
        string kind = "map",
        string? saveFolder = null,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        var cleanHost = (hostId ?? string.Empty).Trim().ToLowerInvariant();
        var cleanKind = string.Equals(kind, "custom", StringComparison.OrdinalIgnoreCase) ? "custom" : "map";
        var res = await SendHubGetAsync(
            hubBaseUrl,
            $"/api/studio-signed-pack?hostId={Uri.EscapeDataString(cleanHost)}&kind={cleanKind}",
            client,
            cancellationToken).ConfigureAwait(false);
        if (!res.Ok || res.Payload is not JsonObject obj)
        {
            return res;
        }

        var sig = obj["signatureBase64Url"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(sig))
        {
            return new HubSyncCallResult(false, res.StatusCode, obj, "missing_signature");
        }

        if (!string.IsNullOrWhiteSpace(saveFolder))
        {
            Directory.CreateDirectory(saveFolder);
            var outPath = Path.Combine(saveFolder, $"studio-pack-{cleanKind}.json");
            await File.WriteAllTextAsync(outPath, obj.ToJsonString(), cancellationToken).ConfigureAwait(false);
        }

        return res;
    }

    /// <summary>Uploads a server encyclopedia snapshot (items, monsters, maps) to <c>POST /api/encyclopedia/{code}</c>.</summary>
    public static Task<HubSyncCallResult> SyncEncyclopediaAsync(
        string serverCode,
        JsonObject payload,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        var clean = Uri.EscapeDataString((serverCode ?? string.Empty).Trim().ToLowerInvariant());
        return string.IsNullOrEmpty(clean)
            ? Task.FromResult(new HubSyncCallResult(false, 0, null, "invalid_server_code"))
            : SendHubPostAsync(hubBaseUrl, $"/api/encyclopedia/{clean}", payload ?? new JsonObject(), client, cancellationToken);
    }

    /// <summary>
    /// Periodic Hub sync called by <see cref="HNMO.Startup.DeveloperHubWeeklyService"/> to refresh
    /// community links, presets, contests, and signed seasonal packs.
    /// </summary>
    public static async Task SyncHubFeaturesOnceAsync(
        string hostId,
        string? saveFolder = null,
        string? hubBaseUrl = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        await FetchCommunityLinksAsync(hubBaseUrl, client, cancellationToken).ConfigureAwait(false);
        await FetchPresetsAsync(hubBaseUrl, client, cancellationToken).ConfigureAwait(false);
        await FetchContestsAsync(hubBaseUrl, client, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(hostId))
        {
            await DownloadStudioSignedPackAsync(hostId, "map", saveFolder, hubBaseUrl, client, cancellationToken).ConfigureAwait(false);
            await DownloadStudioSignedPackAsync(hostId, "custom", saveFolder, hubBaseUrl, client, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<HubSyncCallResult> SendHubGetAsync(
        string? hubBaseUrl,
        string path,
        HttpClient? client,
        CancellationToken cancellationToken)
    {
        var baseUrl = string.IsNullOrWhiteSpace(hubBaseUrl) ? Url : hubBaseUrl.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return new HubSyncCallResult(false, 0, null, "hub_unconfigured");
        }

        try
        {
            using var response = await (client ?? DefaultClient).GetAsync($"{baseUrl}{path}", cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new HubSyncCallResult(response.IsSuccessStatusCode, (int)response.StatusCode, TryParse(text), response.IsSuccessStatusCode ? string.Empty : text);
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
        CancellationToken cancellationToken)
    {
        var baseUrl = string.IsNullOrWhiteSpace(hubBaseUrl) ? Url : hubBaseUrl.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return new HubSyncCallResult(false, 0, null, "hub_unconfigured");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}{path}") { Content = JsonContent.Create(payload) };
            using var response = await (client ?? DefaultClient).SendAsync(request, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new HubSyncCallResult(response.IsSuccessStatusCode, (int)response.StatusCode, TryParse(text), response.IsSuccessStatusCode ? string.Empty : text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new HubSyncCallResult(false, 0, null, ex.Message);
        }
    }
}
