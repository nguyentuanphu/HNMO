// <copyright file="DeveloperHub.Directory.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic.PlugIns;

/// <summary>Opt-in Hub directory synchronization (<c>POST/DELETE /api/directory</c>) gated by <c>directory:*</c>.</summary>
public static partial class DeveloperHub
{
    private const string PhoneReachSection = "hostPhoneReach";

    private static readonly JsonSerializerOptions DirectoryJsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Inputs for synchronizing this host with the optional Hub public server directory.</summary>
    /// <param name="OptIn">Whether the host opted in to public directory listing.</param>
    /// <param name="Name">Server display name shown in the directory.</param>
    /// <param name="ConnectUrl">Public <c>https://</c> web game URL (tunnel URL or configured public domain).</param>
    /// <param name="Code">Preferred short join code slug.</param>
    /// <param name="Seasons">The seasons that run and take players now (for example <c>["s6"]</c>); none: the entry is hidden.</param>
    /// <param name="OnlinePlayers">Current online player count.</param>
    /// <param name="MaxPlayers">Configured player limit.</param>
    /// <param name="Region">Display region tag.</param>
    /// <param name="Description">Optional short server description.</param>
    public sealed record DirectorySyncInput(
        bool OptIn,
        string Name,
        string? ConnectUrl,
        string? Code = null,
        IReadOnlyList<string>? Seasons = null,
        int OnlinePlayers = 0,
        int MaxPlayers = 10,
        string Region = "Global",
        string Description = "");

    /// <summary>Outcome of a Hub directory sync attempt.</summary>
    /// <param name="Ok">Whether the Hub accepted the sync/delist call.</param>
    /// <param name="Listed">Whether the server is currently listed on the Hub.</param>
    /// <param name="Code">Assigned Hub short code, if any.</param>
    /// <param name="ShortUrl">Short join URL (<c>hnmo.au/j/&lt;code&gt;</c>), suppressed if <c>directory:join-links</c> is disabled.</param>
    /// <param name="Status">Diagnostic status (<c>ok</c>, <c>off</c>, <c>not-opted-in</c>, <c>feature-disabled</c>, <c>no-seasons</c>, <c>delisted</c>, <c>delist-failed</c>, <c>no-request</c>, <c>invalid-url</c>, or HTTP/network error).</param>
    public sealed record DirectorySyncResult(
        bool Ok,
        bool Listed,
        string? Code = null,
        string? ShortUrl = null,
        string Status = "ok");

    /// <summary>Reads opt-in phone-reach / directory settings from <c>save/hnmo-state.json</c>.</summary>
    /// <param name="hnmoStateFilePath">Path to <c>hnmo-state.json</c>.</param>
    /// <returns>The stored opt-in flag, tunnel URL, and label/code hint.</returns>
    public static (bool OptIn, string TunnelUrl, string Label) ReadDirectoryOptIn(string? hnmoStateFilePath)
    {
        if (string.IsNullOrWhiteSpace(hnmoStateFilePath))
        {
            return (false, string.Empty, string.Empty);
        }

        var brainOptIn = HNMO.GameLogic.HubBrain.HubBrainSettingsStore.TryLoad(
            HNMO.GameLogic.HubBrain.HubBrainSettingsStore.ResolvePathNextToStateFile(hnmoStateFilePath),
            out var brain) && brain.DirectoryOptIn;

        try
        {
            var stored = HnmoStateStore.OpenShared(hnmoStateFilePath)?.ReadSection<PhoneReachSettingsRecord>(PhoneReachSection, DirectoryJsonOptions);
            return stored is null
                ? (brainOptIn, string.Empty, string.Empty)
                : (stored.PublicDirectoryOptIn || brainOptIn, stored.TunnelUrl?.Trim() ?? string.Empty, stored.PublicDirectoryLabel?.Trim() ?? string.Empty);
        }
        catch (Exception ex) when (ex is System.IO.IOException or JsonException or System.IO.InvalidDataException or UnauthorizedAccessException)
        {
            return (brainOptIn, string.Empty, string.Empty);
        }
    }

    /// <summary>
    /// Reads the opt-in like <see cref="ReadDirectoryOptIn"/>, but says when it isn't known: the state file is there and
    /// can't be read, or its section is damaged. A caller must not take that for "opted out" (it would take a listed
    /// server off the list).
    /// </summary>
    /// <param name="hnmoStateFilePath">Path to <c>hnmo-state.json</c>.</param>
    /// <param name="settings">The stored opt-in flag, tunnel URL, and label/code hint.</param>
    /// <returns><c>false</c>, when the choice isn't known.</returns>
    public static bool TryReadDirectoryOptIn(string? hnmoStateFilePath, out (bool OptIn, string TunnelUrl, string Label) settings)
    {
        var brainOk = HNMO.GameLogic.HubBrain.HubBrainSettingsStore.TryLoad(
            HNMO.GameLogic.HubBrain.HubBrainSettingsStore.ResolvePathNextToStateFile(hnmoStateFilePath),
            out var brain);
        settings = ReadDirectoryOptIn(hnmoStateFilePath);
        if (!brainOk && !settings.OptIn)
        {
            return false;
        }

        if (settings.OptIn || HnmoStateStore.ResolveSharedStateFilePath(hnmoStateFilePath) is not { } file || !System.IO.File.Exists(file))
        {
            return true;
        }

        if (HnmoStateStore.TryReadSections(file) is not { } sections)
        {
            return false;
        }

        if (!sections.TryGetValue(PhoneReachSection, out var section) || section.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        try
        {
            return section.Deserialize<PhoneReachSettingsRecord>(DirectoryJsonOptions) is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Synchronizes (<c>POST /api/directory</c>) or deletes (<c>DELETE /api/directory</c>) this host's entry of the Hub directory.
    /// Deletes when the host isn't opted in or <c>directory:listing</c> is disallowed: that also gives up the host's short
    /// code. When no season runs, the entry is only hidden and keeps its code. Makes zero network calls when
    /// <see cref="Url"/> is off, or when there is no entry to delete or to hide.
    /// </summary>
    /// <param name="input">Directory registration payload and opt-in status.</param>
    /// <param name="featureGate">Optional unified feature gate (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <param name="client">Optional <see cref="HttpClient"/> for tests.</param>
    /// <param name="cancellationToken">Ends the request early (the program is stopping).</param>
    /// <param name="utcNow">The time now (UTC), for tests.</param>
    /// <returns>Sync outcome.</returns>
    public static async Task<DirectorySyncResult> SyncDirectoryAsync(
        DirectorySyncInput input,
        IHubFeatureGate? featureGate = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default,
        DateTime? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        var now = utcNow ?? DateTime.UtcNow;

        var hub = Url;
        if (hub.Length == 0)
        {
            return new DirectorySyncResult(false, false, Status: "off");
        }

        var gate = featureGate ?? HubFeatureGate.Default;
        var isDeveloperExempt = IsDeveloperMachineExempt(now);
        var listingAllowed = !isDeveloperExempt && gate.IsFeatureAllowed("directory:listing");
        var joinLinksAllowed = !isDeveloperExempt && gate.IsFeatureAllowed("directory:join-links");
        var state = ReadState();

        // Never a season as a stand-in: an entry without a running season is hidden.
        var seasons = (input.Seasons ?? [])
            .Where(season => !string.IsNullOrWhiteSpace(season))
            .Select(season => season.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var hasEntry = state.DirectoryListed || state.DirectoryHidden;
        if (!input.OptIn || !listingAllowed)
        {
            if (!hasEntry)
            {
                var status = isDeveloperExempt ? "developer-machine-hidden" : !listingAllowed ? "feature-disabled" : "not-opted-in";
                return new DirectorySyncResult(false, false, Status: status);
            }

            if (MachineId.Length == 0 || state.Request is not { Id.Length: > 0, Token.Length: > 0 } delistReq)
            {
                return new DirectorySyncResult(false, state.DirectoryListed, Status: "no-request");
            }

            var delistBody = new JsonObject
            {
                ["machine"] = MachineId,
                ["request"] = delistReq.Id,
                ["token"] = delistReq.Token,
            };
            if (LegacyMachineId.Length > 0 && !string.Equals(LegacyMachineId, MachineId, StringComparison.OrdinalIgnoreCase))
            {
                delistBody["legacyMachine"] = LegacyMachineId;
            }

            var (delOk, _, _, _) = await SendDirectoryRequestAsync(HttpMethod.Delete, $"{hub}/api/directory", delistBody, client, now, cancellationToken).ConfigureAwait(false);
            if (delOk)
            {
                ChangeState(s =>
                {
                    s.DirectoryListed = false;
                    s.DirectoryHidden = false;
                    s.DirectoryCode = null;
                    s.DirectorySeasons = [];
                    s.DirectorySyncedUtc = now;
                });
            }

            return new DirectorySyncResult(delOk, !delOk && state.DirectoryListed, Status: delOk ? "delisted" : "delist-failed");
        }

        if (seasons.Count == 0 && !hasEntry)
        {
            return new DirectorySyncResult(false, false, Status: "no-seasons");
        }

        if (MachineId.Length == 0 || state.Request is not { Id.Length: > 0, Token.Length: > 0 } request)
        {
            return new DirectorySyncResult(false, false, Status: "no-request");
        }

        // Also needed to hide the entry: without an address the hub would delete it, and the short code with it.
        if (!TryNormalizePublicHttpsUrl(input.ConnectUrl, out var connectUrl))
        {
            return new DirectorySyncResult(false, state.DirectoryListed, Status: "invalid-url");
        }

        var cleanName = string.IsNullOrWhiteSpace(input.Name) ? GameNameConfiguration.DefaultName : input.Name.Trim();
        if (cleanName.Length > 60)
        {
            cleanName = cleanName[..60];
        }

        var seasonsArray = new JsonArray();
        foreach (var season in seasons)
        {
            seasonsArray.Add(season);
        }

        var code = BuildDirectoryShortCode(string.IsNullOrWhiteSpace(input.Code) ? state.DirectoryCode : input.Code, cleanName, MachineId);
        var message = new JsonObject
        {
            ["machine"] = MachineId,
            ["request"] = request.Id,
            ["token"] = request.Token,
            ["code"] = code,
            ["name"] = cleanName,
            ["description"] = input.Description?.Trim() ?? string.Empty,
            ["connectUrl"] = connectUrl,
            ["region"] = string.IsNullOrWhiteSpace(input.Region) ? "Global" : input.Region.Trim(),
            ["seasons"] = seasonsArray,
            ["onlinePlayers"] = Math.Clamp(input.OnlinePlayers, 0, 100_000),
            ["maxPlayers"] = Math.Clamp(input.MaxPlayers, 1, 100_000),
            ["listed"] = seasons.Count > 0,
        };
        if (LegacyMachineId.Length > 0 && !string.Equals(LegacyMachineId, MachineId, StringComparison.OrdinalIgnoreCase))
        {
            message["legacyMachine"] = LegacyMachineId;
        }

        if (FolderCode.Length > 0)
        {
            message["folder"] = FolderCode;
        }

        var (ok, statusCode, answer, _) = await SendDirectoryRequestAsync(HttpMethod.Post, $"{hub}/api/directory", message, client, now, cancellationToken).ConfigureAwait(false);
        if (!ok)
        {
            var err = answer?["error"] is JsonValue ev && ev.TryGetValue<string>(out var codeText) ? codeText : $"http-{statusCode}";
            if (statusCode == 403 && string.Equals(err, "feature-disabled", StringComparison.OrdinalIgnoreCase))
            {
                ChangeState(s => s.DirectoryListed = false);
            }

            return new DirectorySyncResult(false, state.DirectoryListed, Status: err);
        }

        var returnedCode = answer?["code"] is JsonValue cv && cv.TryGetValue<string>(out var rc) ? rc : code;
        var rawShortUrl = answer?["shortUrl"] is JsonValue sv && sv.TryGetValue<string>(out var rs) ? rs : null;
        var shortUrl = joinLinksAllowed ? rawShortUrl : null;
        var listed = seasons.Count > 0 && (answer?["listed"] is not JsonValue lv || !lv.TryGetValue<bool>(out var lval) || lval);
        ChangeState(s =>
        {
            s.DirectoryListed = listed;
            s.DirectoryHidden = !listed;
            s.DirectoryCode = returnedCode;
            s.DirectorySeasons = seasons;
            s.DirectorySyncedUtc = now;
        });
        return new DirectorySyncResult(true, listed, returnedCode, shortUrl, "ok");
    }

    internal static string BuildDirectoryShortCode(string? preferredLabel, string? serverName, string machineId)
    {
        var source = !string.IsNullOrWhiteSpace(preferredLabel) ? preferredLabel : serverName;
        var sb = new StringBuilder(24);
        if (!string.IsNullOrWhiteSpace(source))
        {
            var prevHyphen = true;
            foreach (var raw in source.Trim().ToLowerInvariant())
            {
                if (sb.Length >= 24)
                {
                    break;
                }

                if (raw is >= 'a' and <= 'z' or >= '0' and <= '9')
                {
                    sb.Append(raw);
                    prevHyphen = false;
                }
                else if (!prevHyphen && sb.Length < 23)
                {
                    sb.Append('-');
                    prevHyphen = true;
                }
            }
        }

        var cleaned = sb.ToString().Trim('-');
        if (cleaned.Length >= 3)
        {
            return cleaned;
        }

        var suffix = new string(machineId.ToLowerInvariant().Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9').Take(8).ToArray());
        return suffix.Length >= 3 ? $"mu-{suffix}" : "hnmo-server";
    }

    private static bool TryNormalizePublicHttpsUrl(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length is < 10 or > 200 || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal) || host.EndsWith(".local", StringComparison.Ordinal))
        {
            return false;
        }

        normalized = uri.GetLeftPart(UriPartial.Path);
        if (normalized.Length > 1 && normalized.EndsWith('/'))
        {
            var rootLen = uri.GetLeftPart(UriPartial.Authority).Length + 1;
            if (normalized.Length > rootLen)
            {
                normalized = normalized.TrimEnd('/');
            }
        }

        return true;
    }

    private static async Task<(bool Ok, int StatusCode, JsonNode? Answer, string Error)> SendDirectoryRequestAsync(
        HttpMethod method,
        string url,
        JsonObject payload,
        HttpClient? client,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (method == HttpMethod.Post)
        {
            // The hub counts the reports of all programs of the folder, also those it refuses. It doesn't count a DELETE.
            ChangeState(s => s.DirectoryCallsUtc = [.. s.DirectoryCallsUtc.Where(t => t <= now && now - t < TimeSpan.FromHours(1)), now]);
        }

        try
        {
            using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(payload) };
            using var response = await (client ?? DefaultClient).SendAsync(request, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var answer = TryParse(text);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var wait = response.Headers.RetryAfter is { } header ? header.Delta ?? (header.Date - now) : null;
                var seconds = Math.Clamp(wait?.TotalSeconds ?? 3600, 60, TimeSpan.FromDays(1).TotalSeconds);
                ChangeState(s => s.DirectoryNextUtc = now.AddSeconds(seconds));
            }

            return (response.IsSuccessStatusCode, (int)response.StatusCode, answer, response.IsSuccessStatusCode ? string.Empty : text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, 0, null, ex.Message);
        }
    }

    private sealed record PhoneReachSettingsRecord(string? TunnelUrl, bool PublicDirectoryOptIn, string? PublicDirectoryLabel);
}
