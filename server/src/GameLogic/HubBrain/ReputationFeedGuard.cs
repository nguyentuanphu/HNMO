// <copyright file="ReputationFeedGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.HubBrain;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;

/// <summary>A host-local warning entry recorded when Reputation Feed mode is <c>warn_only</c>.</summary>
/// <param name="Username">The account username that matched the feed.</param>
/// <param name="Address">The client IP address if available.</param>
/// <param name="FingerprintHash">The 64-char SHA-256 fingerprint hash.</param>
/// <param name="RecordedAtUtc">UTC timestamp when the warning was recorded.</param>
public sealed record ReputationWarningEntry(string Username, string? Address, string FingerprintHash, DateTimeOffset RecordedAtUtc);

/// <summary>
/// Loads, syncs, and evaluates Hub-signed <c>HNMO-REPUTATION-FEED-V1</c> feeds against the host's
/// <see cref="ReputationEnforcementMode"/> (<c>off</c>, <c>warn_only</c>, <c>auto_block</c>). Fail-closed and OFF by default.
/// </summary>
public sealed class ReputationFeedGuard
{
    private const string FeatureSwitch = "hub-brain:anticheat-reputation-feed";
    private const string FeedRelativePath = "hub-brain/reputation-feed.json";
    private const string HubFeedEndpoint = "/api/hub-brain/reputation-feed";
    private const int MaxWarningsRetained = 200;

    private readonly object _gate = new();
    private readonly ConcurrentQueue<ReputationWarningEntry> _warnings = new();
    private ReputationFeedPayload? _activeFeed;
    private HashSet<string> _activeFingerprints = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset? _lastSyncUtc;
    private string? _lastFailureReason;

    /// <summary>Gets the shared default <see cref="ReputationFeedGuard"/> instance used by <c>LoginAction</c> and <c>AdminPanel</c>.</summary>
    public static ReputationFeedGuard SharedDefault { get; } = new();

    /// <summary>Gets or sets the live mode provider (<c>off</c>, <c>warn_only</c>, <c>auto_block</c>).</summary>
    public Func<ReputationEnforcementMode>? ModeProvider { get; set; }

    /// <summary>Parses a persisted mode string (<c>off</c>, <c>warn_only</c>, <c>auto_block</c>) safely.</summary>
    /// <param name="rawMode">Persisted mode string.</param>
    /// <returns>The parsed <see cref="ReputationEnforcementMode"/>; defaults to <see cref="ReputationEnforcementMode.Off"/>.</returns>
    public static ReputationEnforcementMode ParseMode(string? rawMode) => rawMode?.Trim().ToLowerInvariant() switch
    {
        "warn_only" => ReputationEnforcementMode.WarnOnly,
        "auto_block" => ReputationEnforcementMode.AutoBlock,
        _ => ReputationEnforcementMode.Off,
    };

    /// <summary>Builds a default verification context for <c>HNMO-REPUTATION-FEED-V1</c>.</summary>
    /// <param name="hostId">Bound 16-hex host ID.</param>
    /// <param name="switchEnabled">Whether <c>hub-brain:reputation-feed</c> is enabled by Hub policy.</param>
    /// <param name="overrideTrustedKeys">Optional trusted Ed25519 keys for tests.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns>A configured <see cref="SignedPackVerificationContext"/>.</returns>
    public static SignedPackVerificationContext BuildContext(
        string hostId,
        bool switchEnabled,
        IReadOnlyList<byte[]>? overrideTrustedKeys = null,
        DateTimeOffset? nowUtc = null)
    {
        var keysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        foreach (var key in overrideTrustedKeys ?? SecurityKeys.Documents)
        {
            if (Ed25519Verifier.TryParsePemPublicKey(key, rawKey, out var kid) && !string.IsNullOrWhiteSpace(kid))
            {
                keysByKid[kid] = key;
            }
        }

        return new SignedPackVerificationContext
        {
            HostId = hostId,
            NowUtc = nowUtc ?? DateTimeOffset.UtcNow,
            AllowEqualRevisionOnReload = true,
            TrustedKeysByKid = keysByKid,
            VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                [FeatureSwitch] = switchEnabled,
            },
        };
    }

    /// <summary>Gets the number of active verified entries currently loaded.</summary>
    public int ActiveEntryCount
    {
        get
        {
            lock (this._gate)
            {
                return this._activeFingerprints.Count;
            }
        }
    }

    /// <summary>Gets the UTC timestamp of the last sync/reload attempt, if any.</summary>
    public DateTimeOffset? LastSyncUtc
    {
        get
        {
            lock (this._gate)
            {
                return this._lastSyncUtc;
            }
        }
    }

    /// <summary>Gets the reason for the last failed sync/verification attempt, or <c>null</c> if the last attempt succeeded or none ran.</summary>
    public string? LastFailureReason
    {
        get
        {
            lock (this._gate)
            {
                return this._lastFailureReason;
            }
        }
    }

    /// <summary>Reloads and verifies <c>hub-brain/reputation-feed.json</c> from <paramref name="saveDir"/>.</summary>
    /// <param name="saveDir">The host save/data directory.</param>
    /// <param name="context">Verification context.</param>
    /// <returns>The verification result.</returns>
    public SignedPackVerificationResult<ReputationFeedPayload> ReloadFromSaveDir(
        string saveDir,
        SignedPackVerificationContext context)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDir);
        ArgumentNullException.ThrowIfNull(context);

        var filePath = Path.Combine(saveDir, FeedRelativePath.Replace('/', Path.DirectorySeparatorChar));
        var clockHwPath = filePath + ".clock-hw.json";
        var result = BrandAndFeedVerifiers.ReloadReputationFeedFromDisk(filePath, context, clockHwPath);
        this.ApplyResult(result);
        return result;
    }

    /// <summary>Fetches a signed reputation feed from <paramref name="hubBaseUrl"/>, verifies it, and saves only if valid.</summary>
    /// <param name="http">HTTP client.</param>
    /// <param name="hubBaseUrl">Hub base URL.</param>
    /// <param name="saveDir">Host save/data directory.</param>
    /// <param name="context">Verification context.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="accountToken">Optional host Hub account bearer token; falls back to <see cref="DeveloperHub.ReadState"/> when omitted.</param>
    /// <returns>The verification result.</returns>
    public async Task<SignedPackVerificationResult<ReputationFeedPayload>> SyncFromHubAsync(
        HttpClient http,
        Uri hubBaseUrl,
        string saveDir,
        SignedPackVerificationContext context,
        CancellationToken cancellationToken = default,
        string? accountToken = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(hubBaseUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDir);
        ArgumentNullException.ThrowIfNull(context);

        if (!context.VerifiedPolicySwitches.TryGetValue(FeatureSwitch, out var enabled) || !enabled)
        {
            var disabled = SignedPackVerificationResult<ReputationFeedPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "REPUTATION_FEATURE_DISABLED",
                "Reputation feed sync is disabled by Hub policy.",
                "Bảng tin chống gian lận đang tắt theo cấu hình Hub.");
            this.ApplyResult(disabled, preserveGoodCopyOnFailure: false);
            return disabled;
        }

        byte[] rawBytes;
        try
        {
            var token = !string.IsNullOrWhiteSpace(accountToken) ? accountToken.Trim() : DeveloperHub.ReadState().HostAccountToken;
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(hubBaseUrl, HubFeedEndpoint));
            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add("X-HNMO-Account", "1");
            }

            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var err = SignedPackVerificationResult<ReputationFeedPayload>.Fail(
                    SignedEnvelopeStatus.Malformed,
                    "REPUTATION_HUB_HTTP_ERROR",
                    $"Hub returned HTTP {(int)response.StatusCode}.",
                    $"Hub trả về lỗi HTTP {(int)response.StatusCode}.");
                this.RecordFailure(err.MessageEn);
                return err;
            }

            rawBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            var err = SignedPackVerificationResult<ReputationFeedPayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "REPUTATION_HUB_UNREACHABLE",
                "Hub reputation feed endpoint could not be reached.",
                "Không thể kết nối tới máy chủ Hub để tải bảng tin chống gian lận.");
            this.RecordFailure(err.MessageEn);
            return err;
        }

        var result = BrandAndFeedVerifiers.VerifyReputationFeed(rawBytes, context);
        this.ApplyResult(result, preserveGoodCopyOnFailure: true);
        if (result.IsValid)
        {
            var filePath = Path.Combine(saveDir, FeedRelativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            await File.WriteAllBytesAsync(filePath, rawBytes, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Evaluates a salted SHA-256 fingerprint against the active verified feed and mode.</summary>
    /// <param name="fingerprintHash">64-char hex fingerprint hash.</param>
    /// <param name="mode">Configured host enforcement mode.</param>
    /// <param name="nowUtc">Optional current UTC time for expiry enforcement.</param>
    /// <returns>The enforcement action (<c>None</c>, <c>Warn</c>, or <c>Block</c>).</returns>
    public ReputationEnforcementAction EvaluateFingerprint(
        string? fingerprintHash,
        ReputationEnforcementMode mode,
        DateTimeOffset? nowUtc = null)
    {
        if (mode == ReputationEnforcementMode.Off || string.IsNullOrWhiteSpace(fingerprintHash))
        {
            return ReputationEnforcementAction.None;
        }

        lock (this._gate)
        {
            if (this._activeFeed is null || (nowUtc ?? DateTimeOffset.UtcNow) >= this._activeFeed.ExpiresAtUtc)
            {
                return ReputationEnforcementAction.None;
            }

            if (!this._activeFingerprints.Contains(fingerprintHash.Trim()))
            {
                return ReputationEnforcementAction.None;
            }

            return mode == ReputationEnforcementMode.AutoBlock
                ? ReputationEnforcementAction.Block
                : ReputationEnforcementAction.Warn;
        }
    }

    /// <summary>Normalizes a raw client device ID or 64-hex fingerprint into a lowercase SHA-256 hex string.</summary>
    /// <param name="rawDeviceId">Raw device ID or 64-hex fingerprint.</param>
    /// <returns>64-char lowercase hex hash, or empty string when missing.</returns>
    public static string HashFingerprint(string? rawDeviceId)
    {
        if (string.IsNullOrWhiteSpace(rawDeviceId))
        {
            return string.Empty;
        }

        var trimmed = rawDeviceId.Trim();
        if (trimmed.Length == 64 && trimmed.All(Uri.IsHexDigit))
        {
            return trimmed.ToLowerInvariant();
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(trimmed));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>Evaluates a raw device ID or fingerprint against the active feed and <see cref="ModeProvider"/>.</summary>
    /// <param name="rawDeviceId">Raw device ID or 64-hex fingerprint.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns>The enforcement action.</returns>
    public ReputationEnforcementAction EvaluateCurrent(string? rawDeviceId, DateTimeOffset? nowUtc = null)
    {
        var mode = this.ModeProvider?.Invoke() ?? ReputationEnforcementMode.Off;
        var hash = HashFingerprint(rawDeviceId);
        return this.EvaluateFingerprint(hash, mode, nowUtc);
    }

    /// <summary>Records a host-local warning entry when <c>warn_only</c> triggers during login.</summary>
    /// <param name="username">Account login name.</param>
    /// <param name="address">Client IP address.</param>
    /// <param name="fingerprintHash">Normalized 64-hex fingerprint.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    public void RecordWarning(string username, string? address, string fingerprintHash, DateTimeOffset? nowUtc = null)
    {
        this._warnings.Enqueue(new ReputationWarningEntry(username, address, fingerprintHash, nowUtc ?? DateTimeOffset.UtcNow));
        while (this._warnings.Count > MaxWarningsRetained && this._warnings.TryDequeue(out _))
        {
        }
    }

    /// <summary>Returns a snapshot of host-local warnings recorded under <c>warn_only</c>.</summary>
    /// <returns>Read-only list of recorded warnings.</returns>
    public IReadOnlyList<ReputationWarningEntry> GetWarnings() => this._warnings.ToArray();

    private void RecordFailure(string? reason)
    {
        lock (this._gate)
        {
            this._lastSyncUtc = DateTimeOffset.UtcNow;
            this._lastFailureReason = string.IsNullOrWhiteSpace(reason) ? "Unknown error" : reason;
        }
    }

    private void ApplyResult(SignedPackVerificationResult<ReputationFeedPayload> result, bool preserveGoodCopyOnFailure = false)
    {
        lock (this._gate)
        {
            this._lastSyncUtc = DateTimeOffset.UtcNow;
            if (!result.IsValid || result.Payload is null)
            {
                if (!preserveGoodCopyOnFailure || result.Status == SignedEnvelopeStatus.FeatureDisabled || this._activeFeed is null)
                {
                    this._activeFeed = null;
                    this._activeFingerprints.Clear();
                }

                this._lastFailureReason = !string.IsNullOrWhiteSpace(result.MessageEn) ? result.MessageEn : result.Status.ToString();
                return;
            }

            this._lastFailureReason = null;
            this._activeFeed = result.Payload;
            this._activeFingerprints = result.Payload.Entries
                .Select(e => e.FingerprintHash.Trim())
                .Where(h => h.Length == 64)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }
}
