// <copyright file="ReputationFeedGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.HubBrain;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;

/// <summary>
/// Loads, syncs, and evaluates Hub-signed <c>HNMO-REPUTATION-FEED-V1</c> feeds against the host's
/// <see cref="ReputationEnforcementMode"/> (<c>off</c>, <c>warn_only</c>, <c>auto_block</c>). Fail-closed and OFF by default.
/// </summary>
public sealed class ReputationFeedGuard
{
    private const string FeatureSwitch = "hub-brain:anticheat-reputation-feed";
    private const string FeedRelativePath = "hub-brain/reputation-feed.json";
    private const string HubFeedEndpoint = "/api/hub-brain/reputation-feed";

    private readonly object _gate = new();
    private ReputationFeedPayload? _activeFeed;
    private HashSet<string> _activeFingerprints = new(StringComparer.OrdinalIgnoreCase);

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
    /// <returns>The verification result.</returns>
    public async Task<SignedPackVerificationResult<ReputationFeedPayload>> SyncFromHubAsync(
        HttpClient http,
        Uri hubBaseUrl,
        string saveDir,
        SignedPackVerificationContext context,
        CancellationToken cancellationToken = default)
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
            this.ApplyResult(disabled);
            return disabled;
        }

        byte[] rawBytes;
        try
        {
            using var response = await http.GetAsync(new Uri(hubBaseUrl, HubFeedEndpoint), cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return SignedPackVerificationResult<ReputationFeedPayload>.Fail(
                    SignedEnvelopeStatus.Malformed,
                    "REPUTATION_HUB_HTTP_ERROR",
                    $"Hub returned HTTP {(int)response.StatusCode}.",
                    $"Hub trả về lỗi HTTP {(int)response.StatusCode}.");
            }

            rawBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return SignedPackVerificationResult<ReputationFeedPayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "REPUTATION_HUB_UNREACHABLE",
                "Hub reputation feed endpoint could not be reached.",
                "Không thể kết nối tới máy chủ Hub để tải bảng tin chống gian lận.");
        }

        var result = BrandAndFeedVerifiers.VerifyReputationFeed(rawBytes, context);
        this.ApplyResult(result);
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

    private void ApplyResult(SignedPackVerificationResult<ReputationFeedPayload> result)
    {
        lock (this._gate)
        {
            if (!result.IsValid || result.Payload is null)
            {
                this._activeFeed = null;
                this._activeFingerprints.Clear();
                return;
            }

            this._activeFeed = result.Payload;
            this._activeFingerprints = result.Payload.Entries
                .Select(e => e.FingerprintHash.Trim())
                .Where(h => h.Length == 64)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }
}
