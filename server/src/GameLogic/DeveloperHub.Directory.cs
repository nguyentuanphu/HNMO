// <copyright file="DeveloperHub.Directory.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    /// <param name="Seasons">Active seasons (for example <c>["s6"]</c>); an empty list means that no season is on, then the entry isn't renewed.</param>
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
    /// <param name="Status">Diagnostic status (<c>ok</c>, <c>off</c>, <c>not-opted-in</c>, <c>feature-disabled</c>, <c>no-request</c>, <c>invalid-url</c>, <c>no-season</c>, <c>settings-unreadable</c>, or HTTP/network error).</param>
    public sealed record DirectorySyncResult(
        bool Ok,
        bool Listed,
        string? Code = null,
        string? ShortUrl = null,
        string Status = "ok");

    /// <summary>Reads opt-in phone-reach / directory settings from the host-wide <c>save/hnmo-state.json</c>.</summary>
    /// <param name="hnmoStateFilePath">Path to <c>hnmo-state.json</c>.</param>
    /// <returns>The stored opt-in flag, tunnel URL, and label/code hint.</returns>
    public static (bool OptIn, string TunnelUrl, string Label) ReadDirectoryOptIn(string? hnmoStateFilePath)
        => ReadDirectoryOptIn(hnmoStateFilePath, out _);

    /// <summary>
    /// Reads opt-in phone-reach / directory settings from the host-wide <c>save/hnmo-state.json</c>: the file which
    /// the Host profile page writes in every realm, never the running realm's own one (<c>save/s9/</c>, <c>save/classic/</c>).
    /// It is read from disk each time, because another realm's program can have written it.
    /// </summary>
    /// <param name="hnmoStateFilePath">Path to <c>hnmo-state.json</c>.</param>
    /// <param name="unreadable">Whether the host's choice is unknown now, because the file couldn't be read.</param>
    /// <returns>The stored opt-in flag, tunnel URL, and label/code hint.</returns>
    public static (bool OptIn, string TunnelUrl, string Label) ReadDirectoryOptIn(string? hnmoStateFilePath, out bool unreadable)
    {
        unreadable = false;
        if (HnmoStateStore.ResolveSharedStateFilePath(hnmoStateFilePath) is not { } sharedPath)
        {
            return (false, string.Empty, string.Empty);
        }

        var sections = HnmoStateStore.TryReadSections(sharedPath, out unreadable);
        if (sections is null || !sections.TryGetValue(PhoneReachSection, out var section))
        {
            return (false, string.Empty, string.Empty);
        }

        try
        {
            var stored = section.Deserialize<PhoneReachSettingsRecord>(DirectoryJsonOptions);
            return stored is null
                ? (false, string.Empty, string.Empty)
                : (stored.PublicDirectoryOptIn, stored.TunnelUrl?.Trim() ?? string.Empty, stored.PublicDirectoryLabel?.Trim() ?? string.Empty);
        }
        catch (JsonException)
        {
            unreadable = true;
            return (false, string.Empty, string.Empty);
        }
    }

    /// <summary>
    /// Synchronizes (<c>POST /api/directory</c>) or delists (<c>DELETE /api/directory</c>) this host on the Hub directory.
    /// Makes zero network calls when <see cref="Url"/> is off, or when non-opted-in / <c>directory:listing</c> is disallowed
    /// and the host is not currently listed.
    /// </summary>
    /// <param name="input">Directory registration payload and opt-in status.</param>
    /// <param name="featureGate">Optional unified feature gate (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <param name="client">Optional <see cref="HttpClient"/> for tests.</param>
    /// <returns>Sync outcome.</returns>
    public static async Task<DirectorySyncResult> SyncDirectoryAsync(
        DirectorySyncInput input,
        IHubFeatureGate? featureGate = null,
        HttpClient? client = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        var hub = Url;
        if (hub.Length == 0)
        {
            return new DirectorySyncResult(false, false, Status: "off");
        }

        var gate = featureGate ?? HubFeatureGate.Default;
        var listingAllowed = gate.IsFeatureAllowed("directory:listing");
        var joinLinksAllowed = gate.IsFeatureAllowed("directory:join-links");
        var state = ReadState();

        if (!input.OptIn || !listingAllowed)
        {
            if (!state.DirectoryListed)
            {
                return new DirectorySyncResult(false, false, Status: !listingAllowed ? "feature-disabled" : "not-opted-in");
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

            var (delOk, _, _, _) = await SendDirectoryRequestAsync(HttpMethod.Delete, $"{hub}/api/directory", delistBody, client).ConfigureAwait(false);
            if (delOk)
            {
                ChangeState(s =>
                {
                    s.DirectoryListed = false;
                    s.DirectorySyncedUtc = DateTime.UtcNow;
                });
            }

            return new DirectorySyncResult(delOk, !delOk && state.DirectoryListed, Status: delOk ? "delisted" : "delist-failed");
        }

        if (input.Seasons is { Count: 0 })
        {
            return new DirectorySyncResult(false, state.DirectoryListed, Status: "no-season");
        }

        if (MachineId.Length == 0 || state.Request is not { Id.Length: > 0, Token.Length: > 0 } request)
        {
            return new DirectorySyncResult(false, false, Status: "no-request");
        }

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
        foreach (var season in (input.Seasons is { Count: > 0 } s ? s : ["s6"]).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            seasonsArray.Add(season.Trim().ToLowerInvariant());
        }

        var code = BuildDirectoryShortCode(input.Code, cleanName, MachineId);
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
            ["listed"] = true,
        };
        if (LegacyMachineId.Length > 0 && !string.Equals(LegacyMachineId, MachineId, StringComparison.OrdinalIgnoreCase))
        {
            message["legacyMachine"] = LegacyMachineId;
        }

        if (FolderCode.Length > 0)
        {
            message["folder"] = FolderCode;
        }

        var (ok, statusCode, answer, _) = await SendDirectoryRequestAsync(HttpMethod.Post, $"{hub}/api/directory", message, client).ConfigureAwait(false);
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
        var listed = answer?["listed"] is not JsonValue lv || !lv.TryGetValue<bool>(out var lval) || lval;
        ChangeState(s =>
        {
            s.DirectoryListed = listed;
            s.DirectorySyncedUtc = DateTime.UtcNow;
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
        HttpClient? client)
    {
        try
        {
            using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(payload) };
            using var response = await (client ?? DefaultClient).SendAsync(request).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var answer = TryParse(text);
            return (response.IsSuccessStatusCode, (int)response.StatusCode, answer, response.IsSuccessStatusCode ? string.Empty : text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, 0, null, ex.Message);
        }
    }

    private sealed record PhoneReachSettingsRecord(string? TunnelUrl, bool PublicDirectoryOptIn, string? PublicDirectoryLabel);
}
