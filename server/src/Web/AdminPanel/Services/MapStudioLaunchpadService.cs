// <copyright file="MapStudioLaunchpadService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.MapStudio;
using HNMO.Integrity;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;

/// <summary>
/// Manages the fail-closed Hub-Hosted Map Studio launchpad (<c>MS-AS-01</c>):
/// deep-link URL generation, live synced pack status, and <c>Sync Now</c> / <c>Restore Original</c> state.
/// Zero editor, brush, or preset authoring logic lives in HNMO.
/// </summary>
public sealed class MapStudioLaunchpadService
{
    /// <summary>Hub feature switch key for Map Studio (DEFAULT OFF).</summary>
    public const string FeatureId = "map-studio:enabled";

    /// <summary>Default Hub Studio base URL.</summary>
    public const string DefaultHubStudioBaseUrl = "https://hnmo.au/studio/map";

    /// <summary>Maximum allowed size for a signed Map Studio pack (32 KB).</summary>
    public const int MaxSignedPackBytes = 32 * 1024;

    private static readonly HttpClient DefaultHttpClient = new() { Timeout = TimeSpan.FromSeconds(10) };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _statusFilePath;
    private readonly string? _legacyStatusFilePath;
    private readonly Func<EffectiveFeaturePolicyState?> _policyProvider;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<MapStudioPackStatus?>? _defaultPullCallback;
    private readonly Func<bool, CancellationToken, Task<HubFetchResult>>? _defaultAsyncPullCallback;
    private readonly string? _studioPacksDirectory;
    private readonly string? _realmKey;
    private readonly object _gate = new();
    private bool _legacyLoaded;

    /// <summary>Initializes a new instance of the <see cref="MapStudioLaunchpadService"/> class.</summary>
    /// <param name="statusFilePath">Optional path to the local synced pack status JSON file.</param>
    /// <param name="policyProvider">Optional provider for the current verified Hub feature policy.</param>
    /// <param name="clock">Optional UTC clock for deterministic tests.</param>
    /// <param name="defaultPullCallback">Optional default callback when Sync Now is clicked without a component callback override.</param>
    /// <param name="defaultAsyncPullCallback">Optional async Hub fetch callback returning status or a localized error.</param>
    /// <param name="studioPacksDirectory">Optional folder of the stored packs, which the web game and the game servers read.</param>
    /// <param name="realmKey">The season whose packs <see cref="RestoreOriginal"/> puts aside.</param>
    /// <param name="legacyStatusFilePath">Optional legacy single-file <c>map-studio-status.json</c> path to read once when no per-season file exists yet.</param>
    public MapStudioLaunchpadService(
        string? statusFilePath = null,
        Func<EffectiveFeaturePolicyState?>? policyProvider = null,
        Func<DateTimeOffset>? clock = null,
        Func<MapStudioPackStatus?>? defaultPullCallback = null,
        Func<bool, CancellationToken, Task<HubFetchResult>>? defaultAsyncPullCallback = null,
        string? studioPacksDirectory = null,
        string? realmKey = null,
        string? legacyStatusFilePath = null)
    {
        this._statusFilePath = string.IsNullOrWhiteSpace(statusFilePath)
            ? ResolveDefaultPath()
            : statusFilePath;
        this._legacyStatusFilePath = !string.IsNullOrWhiteSpace(legacyStatusFilePath)
            ? legacyStatusFilePath
            : DeriveLegacyStatusPath(this._statusFilePath);
        this._policyProvider = policyProvider ?? new Func<EffectiveFeaturePolicyState?>(() => HubFeatureGate.Default.CurrentPolicy);
        this._clock = clock ?? (() => DateTimeOffset.UtcNow);
        this._defaultPullCallback = defaultPullCallback;
        this._defaultAsyncPullCallback = defaultAsyncPullCallback;
        this._studioPacksDirectory = studioPacksDirectory;
        this._realmKey = realmKey;
    }

    /// <summary>Resolves the per-season status file path (<c>map-studio-status.&lt;season&gt;.json</c>).</summary>
    /// <param name="directory">Save directory.</param>
    /// <param name="seasonKey">Season key (defaults to <see cref="HNMO.Interfaces.HnmoSeasonInstance.Current"/>).</param>
    /// <returns>The per-season status file path.</returns>
    public static string ResolveSeasonStatusPath(string directory, string? seasonKey = null)
    {
        var raw = string.IsNullOrWhiteSpace(seasonKey) ? HNMO.Interfaces.HnmoSeasonInstance.Current : seasonKey.Trim().ToLowerInvariant();
        var safeSeason = string.IsNullOrWhiteSpace(raw) ? "s6" : raw;
        return Path.Combine(directory, $"map-studio-status.{safeSeason}.json");
    }

    private static string? DeriveLegacyStatusPath(string statusFilePath)
    {
        var fileName = Path.GetFileName(statusFilePath);
        if (string.Equals(fileName, "map-studio-status.json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var dir = Path.GetDirectoryName(statusFilePath);
        return string.IsNullOrWhiteSpace(dir) ? null : Path.Combine(dir, "map-studio-status.json");
    }

    private static string ResolveDefaultPath()
    {
        var stateFile = DeveloperHub.StateFile;
        var directory = !string.IsNullOrWhiteSpace(stateFile) ? Path.GetDirectoryName(stateFile) : null;
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(AppContext.BaseDirectory, "save");
        }

        return ResolveSeasonStatusPath(directory);
    }

    /// <summary>Creates the default singleton instance for DI.</summary>
    /// <returns>A configured <see cref="MapStudioLaunchpadService"/>.</returns>
    public static MapStudioLaunchpadService CreateDefault() => new();

    /// <summary>Result of fetching and verifying a signed Map Studio pack from Hub.</summary>
    /// <param name="Ok">Whether a valid signed pack was fetched, verified, and stored.</param>
    /// <param name="Status">Verified pack status when <paramref name="Ok"/> is <see langword="true"/>.</param>
    /// <param name="Error">Localized error message when <paramref name="Ok"/> is <see langword="false"/>.</param>
    public sealed record HubFetchResult(bool Ok, MapStudioPackStatus? Status, string? Error);

    /// <summary>Represents the locally synced Hub-signed Map Studio pack status.</summary>
    public sealed class MapStudioPackStatus
    {
        /// <summary>Gets or sets a value indicating whether an override pack is currently active.</summary>
        public bool IsActive { get; set; }

        /// <summary>Gets or sets the target map ID.</summary>
        public int MapId { get; set; }

        /// <summary>Gets or sets the preset identifier applied on Hub.</summary>
        public string PresetId { get; set; } = string.Empty;

        /// <summary>Gets or sets the signed pack revision.</summary>
        public int Revision { get; set; }

        /// <summary>Gets or sets when the pack expires (UTC).</summary>
        public DateTimeOffset? ExpiresAtUtc { get; set; }

        /// <summary>Gets or sets when the pack was last synced locally (UTC).</summary>
        public DateTimeOffset? LastSyncedAtUtc { get; set; }
    }

    /// <summary>View model for <c>MapStudioLaunchpad.razor</c>.</summary>
    public sealed class MapStudioViewModel
    {
        /// <summary>Gets or sets a value indicating whether <c>map-studio:enabled</c> is active on Hub.</summary>
        public bool HubEnabled { get; set; }

        /// <summary>Gets or sets the safe Hub deep-link URL (zero secrets/tokens).</summary>
        public string HubStudioUrl { get; set; } = DefaultHubStudioBaseUrl;

        /// <summary>Gets or sets the current synced pack status.</summary>
        public MapStudioPackStatus PackStatus { get; set; } = new();
    }

    /// <summary>Evaluates whether <c>map-studio:enabled</c> is active under fail-closed policy rules.</summary>
    /// <param name="policy">Current Hub policy.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns><see langword="true"/> only when the policy is valid, verified, not expired, and explicitly enables <c>map-studio:enabled</c>.</returns>
    public static bool IsHubEnabled(EffectiveFeaturePolicyState? policy, DateTimeOffset nowUtc)
    {
        if (policy is null || !policy.IsVerified || policy.Status != FeaturePolicyStatus.Valid)
        {
            return false;
        }

        if (policy.ExpiresAt is { } exp && exp <= nowUtc)
        {
            return false;
        }

        return !policy.GlobalDisable.Contains("map-studio:", StringComparer.OrdinalIgnoreCase)
            && !policy.DisabledFeatures.Contains(FeatureId, StringComparer.OrdinalIgnoreCase)
            && policy.EnabledFeatures.Contains(FeatureId, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Builds the opaque Hub Map Studio deep-link URL with zero secrets or credentials.</summary>
    /// <param name="hostId">Opaque host identifier.</param>
    /// <param name="realmKey">Realm key.</param>
    /// <param name="seasonCode">Season code.</param>
    /// <returns>Sanitized HTTPS URL.</returns>
    public static string BuildHubStudioUrl(string? hostId, string? realmKey, string? seasonCode)
    {
        var h = Uri.EscapeDataString(string.IsNullOrWhiteSpace(hostId) ? "default" : hostId.Trim());
        var r = Uri.EscapeDataString(string.IsNullOrWhiteSpace(realmKey) ? "main" : realmKey.Trim());
        var s = Uri.EscapeDataString(string.IsNullOrWhiteSpace(seasonCode) ? "s6.3" : seasonCode.Trim());
        return $"{DefaultHubStudioBaseUrl}?hostId={h}&realmKey={r}&seasonCode={s}";
    }

    /// <summary>Loads the current view model.</summary>
    /// <param name="hostId">Optional opaque host ID.</param>
    /// <param name="realmKey">Optional realm key.</param>
    /// <param name="seasonCode">Optional season code.</param>
    /// <returns>The view model.</returns>
    public MapStudioViewModel LoadViewModel(string? hostId = null, string? realmKey = null, string? seasonCode = null)
    {
        var now = this._clock();
        return new MapStudioViewModel
        {
            HubEnabled = IsHubEnabled(this._policyProvider(), now),
            HubStudioUrl = BuildHubStudioUrl(hostId, realmKey, seasonCode),
            PackStatus = this.LoadPackStatus(),
        };
    }

    /// <summary>Loads the persisted pack status from disk.</summary>
    /// <returns>The status (defaults to inactive vanilla).</returns>
    public MapStudioPackStatus LoadPackStatus()
    {
        lock (this._gate)
        {
            if (File.Exists(this._statusFilePath))
            {
                try
                {
                    var json = File.ReadAllText(this._statusFilePath);
                    return JsonSerializer.Deserialize<MapStudioPackStatus>(json, JsonOptions) ?? new MapStudioPackStatus();
                }
                catch
                {
                    return new MapStudioPackStatus();
                }
            }

            if (!this._legacyLoaded
                && !string.IsNullOrWhiteSpace(this._legacyStatusFilePath)
                && File.Exists(this._legacyStatusFilePath))
            {
                this._legacyLoaded = true;
                try
                {
                    var json = File.ReadAllText(this._legacyStatusFilePath);
                    var legacy = JsonSerializer.Deserialize<MapStudioPackStatus>(json, JsonOptions);
                    if (legacy is not null)
                    {
                        this.SavePackStatus(legacy);
                        return legacy;
                    }
                }
                catch
                {
                    // Ignore malformed legacy file and fall back to default inactive status.
                }
            }

            return new MapStudioPackStatus();
        }
    }

    /// <summary>Runs an on-demand sync using the supplied pull callback (fails closed if Hub is OFF).</summary>
    /// <param name="pullCallback">Optional callback fetching the latest verified pack metadata from Hub.</param>
    /// <param name="error">Error message if rejected.</param>
    /// <returns><see langword="true"/> if sync succeeded; otherwise <see langword="false"/>.</returns>
    public bool TrySyncNow(Func<MapStudioPackStatus?>? pullCallback, out string? error, bool isVi = false)
    {
        var now = this._clock();
        if (!IsHubEnabled(this._policyProvider(), now))
        {
            error = isVi ? "Map Studio đang tắt trên Hub." : "Map Studio is disabled on Hub.";
            return false;
        }

        var pulled = pullCallback?.Invoke();
        if (pulled is null)
        {
            error = isVi ? "Chưa có gói Map Studio đã ký từ Hub." : "No signed Map Studio pack available from Hub.";
            return false;
        }

        pulled.LastSyncedAtUtc = now;
        this.SavePackStatus(pulled);
        error = null;
        return true;
    }

    /// <summary>Runs an on-demand sync using the supplied pull callback or configured async Hub fetch (fails closed if Hub is OFF).</summary>
    /// <param name="pullCallback">Optional callback fetching the latest verified pack metadata from Hub.</param>
    /// <param name="isVi">Whether to return Vietnamese error messages.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Success flag and localized error message if rejected.</returns>
    public async Task<(bool Ok, string? Error)> TrySyncNowAsync(
        Func<MapStudioPackStatus?>? pullCallback,
        bool isVi = false,
        CancellationToken cancellationToken = default)
    {
        var now = this._clock();
        if (!IsHubEnabled(this._policyProvider(), now))
        {
            return (false, isVi ? "Map Studio đang tắt trên Hub." : "Map Studio is disabled on Hub.");
        }

        if (pullCallback is not null)
        {
            var pulled = pullCallback();
            if (pulled is null)
            {
                return (false, isVi ? "Chưa có gói Map Studio đã ký từ Hub." : "No signed Map Studio pack available from Hub.");
            }

            pulled.LastSyncedAtUtc = now;
            this.SavePackStatus(pulled);
            return (true, null);
        }

        if (this._defaultAsyncPullCallback is not null)
        {
            var fetched = await this._defaultAsyncPullCallback(isVi, cancellationToken).ConfigureAwait(false);
            if (!fetched.Ok || fetched.Status is null)
            {
                return (false, fetched.Error ?? (isVi ? "Không thể đồng bộ gói Map Studio từ Hub." : "Failed to sync Map Studio pack from Hub."));
            }

            fetched.Status.LastSyncedAtUtc = now;
            this.SavePackStatus(fetched.Status);
            return (true, null);
        }

        if (this._defaultPullCallback is not null)
        {
            var pulled = this._defaultPullCallback();
            if (pulled is null)
            {
                return (false, isVi ? "Chưa có gói Map Studio đã ký từ Hub." : "No signed Map Studio pack available from Hub.");
            }

            pulled.LastSyncedAtUtc = now;
            this.SavePackStatus(pulled);
            return (true, null);
        }

        return (false, isVi ? "Chưa có gói Map Studio đã ký từ Hub." : "No signed Map Studio pack available from Hub.");
    }

    /// <summary>
    /// Fetches a signed Map Studio pack (<c>GET /api/studio-signed-pack?hostId=&lt;hex16&gt;&amp;kind=map[&amp;realmKey=...]</c>),
    /// enforces the 32 KB limit and Ed25519 signature verification via <see cref="SignedMapPackVerifier"/>,
    /// and atomically stores valid packs in <c>{studioPacksDirectory}/{realmKey}/map-{mapId}.json</c>.
    /// On any error, existing pack files are left untouched.
    /// </summary>
    public static async Task<HubFetchResult> FetchSignedMapPackFromHubAsync(
        string studioPacksDirectory,
        string? hostId,
        string? realmKey,
        string? hubBaseUrl,
        string? accountToken,
        EffectiveFeaturePolicyState? policy,
        DateTimeOffset nowUtc,
        bool isVi = false,
        HttpClient? httpClient = null,
        IReadOnlyDictionary<string, byte[]>? trustedKeysByKid = null,
        SignedMapPackVerifier? verifier = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsHubEnabled(policy, nowUtc))
        {
            return new HubFetchResult(false, null, isVi ? "Map Studio đang tắt trên Hub." : "Map Studio is disabled on Hub.");
        }

        if (!IsHex16(hostId))
        {
            return new HubFetchResult(false, null, isVi ? "Mã server (hostId) không hợp lệ." : "Invalid host identifier (expected 16 hex characters).");
        }

        if (string.IsNullOrWhiteSpace(accountToken))
        {
            return new HubFetchResult(
                false,
                null,
                isVi ? "Cần đăng nhập tài khoản chủ server HNMO Hub trước khi đồng bộ." : "Host sign-in is required on HNMO Hub before syncing.");
        }

        if (string.IsNullOrWhiteSpace(hubBaseUrl))
        {
            return new HubFetchResult(
                false,
                null,
                isVi ? "Chưa cấu hình địa chỉ HNMO Hub." : "HNMO Hub URL is not configured.");
        }

        var cleanHost = hostId!.Trim().ToLowerInvariant();
        var cleanRealm = string.IsNullOrWhiteSpace(realmKey) ? null : realmKey.Trim();
        var baseUrl = hubBaseUrl.TrimEnd('/');
        var requestUrl = $"{baseUrl}/api/studio-signed-pack?hostId={Uri.EscapeDataString(cleanHost)}&kind=map";
        if (!string.IsNullOrEmpty(cleanRealm))
        {
            requestUrl += $"&realmKey={Uri.EscapeDataString(cleanRealm)}";
        }

        byte[] rawBytes;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, requestUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accountToken.Trim());
            request.Headers.Add("X-HNMO-Account", "1");

            using var response = await (httpClient ?? DefaultHttpClient)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return new HubFetchResult(
                    false,
                    null,
                    isVi ? "Hub từ chối xác thực chủ server (401). Hãy đăng nhập lại tài khoản chủ server." : "Hub rejected host sign-in (401). Sign in as the host again.");
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new HubFetchResult(
                    false,
                    null,
                    isVi ? "Hub từ chối quyền truy cập (403). Hãy kiểm tra quyền Map Studio của server." : "Access forbidden by Hub (403). Check Map Studio access for this host.");
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new HubFetchResult(
                    false,
                    null,
                    isVi ? "Chưa có gói Map Studio đã ký trên Hub (404)." : "No signed Map Studio pack found on Hub (404).");
            }

            if (!response.IsSuccessStatusCode)
            {
                var code = (int)response.StatusCode;
                return new HubFetchResult(
                    false,
                    null,
                    isVi ? $"Hub trả về lỗi HTTP {code}." : $"HNMO Hub returned HTTP {code}.");
            }

            if (response.Content.Headers.ContentLength is { } len && len > MaxSignedPackBytes)
            {
                return new HubFetchResult(
                    false,
                    null,
                    isVi ? "Gói Map Studio đã ký vượt quá giới hạn 32 KB." : "Signed Map Studio pack exceeds the 32 KB limit.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            rawBytes = await ReadLimitedBytesAsync(stream, MaxSignedPackBytes, cancellationToken).ConfigureAwait(false);
            if (rawBytes.Length > MaxSignedPackBytes)
            {
                return new HubFetchResult(
                    false,
                    null,
                    isVi ? "Gói Map Studio đã ký vượt quá giới hạn 32 KB." : "Signed Map Studio pack exceeds the 32 KB limit.");
            }
        }
        catch (HttpRequestException)
        {
            return new HubFetchResult(
                false,
                null,
                isVi ? "Không nhận được phản hồi từ HNMO Hub. Hãy kiểm tra kết nối và thử lại." : "No answer from HNMO Hub. Check your connection and try again.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new HubFetchResult(
                false,
                null,
                isVi ? "HNMO Hub không phản hồi (hết thời gian chờ)." : "No answer from HNMO Hub (request timed out).");
        }

        var effectiveRealm = cleanRealm ?? "s6";
        var keys = trustedKeysByKid ?? BuildTrustedDocumentKeys();
        var effectiveSeason = TryReadPayloadText(rawBytes, "seasonCode") ?? NormalizeSeasonCode(effectiveRealm);
        var ctx = new SignedPackVerificationContext
        {
            HostId = cleanHost,
            RealmKey = effectiveRealm,
            SeasonCode = effectiveSeason,
            NowUtc = nowUtc,
            TrustedKeysByKid = keys,
            VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                [FeatureId] = true,
            },
        };

        var result = (verifier ?? new SignedMapPackVerifier()).Verify(rawBytes, ctx);
        if (!result.IsValid || result.Payload is not { } payload)
        {
            return new HubFetchResult(false, null, isVi ? result.MessageVi : result.MessageEn);
        }

        var targetRealm = string.IsNullOrWhiteSpace(payload.RealmKey) ? effectiveRealm : payload.RealmKey;
        var realmDir = Path.Combine(studioPacksDirectory, NormalizeRealmSegment(targetRealm));
        Directory.CreateDirectory(realmDir);
        var outPath = Path.Combine(realmDir, $"map-{Math.Max(0, payload.MapId)}.json");
        var tempPath = Path.Combine(realmDir, $"{Path.GetFileName(outPath)}.{Guid.NewGuid():N}.tmp");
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

        return new HubFetchResult(
            true,
            new MapStudioPackStatus
            {
                IsActive = true,
                MapId = payload.MapId,
                PresetId = payload.PresetId ?? string.Empty,
                Revision = checked((int)Math.Min(int.MaxValue, payload.Revision)),
                ExpiresAtUtc = payload.ExpiresAtUtc,
                LastSyncedAtUtc = nowUtc,
            },
            null);
    }

    private static async Task<byte[]> ReadLimitedBytesAsync(Stream stream, int maxBytes, CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[4096];
        var total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                return new byte[maxBytes + 1];
            }

            await ms.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return ms.ToArray();
    }

    private static Dictionary<string, byte[]> BuildTrustedDocumentKeys()
    {
        var keys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var pem in SecurityKeys.Documents)
        {
            if (pem is { Length: > 0 } && Ed25519Verifier.ComputeKeyId(pem) is { Length: > 0 } kid)
            {
                keys[kid] = pem;
            }
        }

        var embedded = IntegrityVerifier.LoadEmbeddedPublicKeyPem();
        if (embedded is { Length: > 0 } && Ed25519Verifier.ComputeKeyId(embedded) is { Length: > 0 } embeddedKid)
        {
            keys.TryAdd(embeddedKid, embedded);
        }

        return keys;
    }

    private static bool IsHex16(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Length != 16)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static string? TryReadPayloadText(byte[] rawBytes, string propertyName)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawBytes);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("payload", out var payloadEl)
                && payloadEl.ValueKind == JsonValueKind.Object
                && payloadEl.TryGetProperty(propertyName, out var textEl)
                && textEl.ValueKind == JsonValueKind.String)
            {
                return textEl.GetString();
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static string NormalizeSeasonCode(string realmKey)
        => realmKey.Trim().ToLowerInvariant() switch
        {
            "classic097d" or "classic-097d" or "097d" or "0.97d" => "classic",
            var s => s,
        };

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

    /// <summary>
    /// Clears any active local map override back to 100% vanilla. The stored packs of this season are put aside first
    /// (renamed to <c>*.json.off</c>), because the web game and the game servers go by these files and not by the status.
    /// </summary>
    /// <returns>The cleared status.</returns>
    /// <exception cref="IOException">A stored pack could not be put aside; the status is left as it was.</exception>
    public MapStudioPackStatus RestoreOriginal()
    {
        this.PutStoredPacksAside();
        var cleared = new MapStudioPackStatus
        {
            IsActive = false,
            MapId = 0,
            PresetId = string.Empty,
            Revision = 0,
            ExpiresAtUtc = null,
            LastSyncedAtUtc = this._clock(),
        };
        this.SavePackStatus(cleared);
        return cleared;
    }

    private void PutStoredPacksAside()
    {
        if (string.IsNullOrWhiteSpace(this._studioPacksDirectory) || string.IsNullOrWhiteSpace(this._realmKey))
        {
            return;
        }

        var realmDir = Path.Combine(this._studioPacksDirectory, NormalizeRealmSegment(this._realmKey));
        if (Directory.Exists(realmDir))
        {
            foreach (var pack in Directory.GetFiles(realmDir, "map-*.json"))
            {
                File.Move(pack, pack + ".off", overwrite: true);
            }
        }

        // One file can also stand for all maps; it belongs to the season which is written in it.
        var sharedPack = Path.Combine(this._studioPacksDirectory, "map-override.json");
        if (File.Exists(sharedPack)
            && string.Equals(TryReadPayloadText(File.ReadAllBytes(sharedPack), "realmKey")?.Trim(), this._realmKey.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            File.Move(sharedPack, sharedPack + ".off", overwrite: true);
        }
    }

    private void SavePackStatus(MapStudioPackStatus status)
    {
        lock (this._gate)
        {
            var dir = Path.GetDirectoryName(this._statusFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(this._statusFilePath, JsonSerializer.Serialize(status, JsonOptions));
        }
    }
}
