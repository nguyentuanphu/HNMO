// <copyright file="HubSignedPackSyncClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.CustomModules;
using HNMO.Interfaces.SignedStudio;

/// <summary>Cached Hub-signed pack entry (zero editor/preset source code shipped in HNMO).</summary>
public sealed record SignedPackCacheEntry(
    string PackKey,
    byte[] PayloadBytes,
    string ETag,
    string Sha256Hex,
    int Revision,
    DateTimeOffset ExpiresAtUtc,
    bool Enabled);

/// <summary>Read-only sync status telemetry for Hub-signed packs.</summary>
public sealed record SignedPackSyncStatus(
    string PackKey,
    bool Enabled,
    bool Expired,
    int Revision,
    int ByteSize,
    DateTimeOffset? ExpiresAtUtc,
    string? ETag);

/// <summary>
/// Outbound-only HTTPS pull client for Hub-signed <c>map-override.json</c> (&lt; 32 KB) and
/// custom pack slices (&lt; 5 KB). Zero tight polling; fail-closed on expiry, revoke, or oversize.
/// </summary>
public sealed class HubSignedPackSyncClient
{
    public const int MaxMapOverrideBytes = 32 * 1024;
    public const int MaxCustomSliceBytes = 5 * 1024;

    private static readonly string[] CustomSliceKeys =
    [
        "custom-titles",
        "custom-shader-tint",
        "custom-monster-invasion",
        "custom-map-weather",
        "custom-rank-badge",
    ];

    private readonly ConcurrentDictionary<string, SignedPackCacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private CustomModulesBundleConfig _activeCustomBundle = new();

    /// <summary>Gets the latest validated and normalized custom modules bundle (defaults to all-OFF).</summary>
    public CustomModulesBundleConfig ActiveCustomBundle => this._activeCustomBundle;

    /// <summary>Executes an on-demand outbound pull ("Sync Now") and stores the verified payload.</summary>
    public async Task<SignedPackSyncStatus> SyncNowAsync(
        string packKey,
        bool featureEnabled,
        int maxBytes,
        Func<CancellationToken, Task<(byte[]? Bytes, int Revision, DateTimeOffset ExpiresAtUtc, bool SignatureValid)>> fetchAsync,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        if (!featureEnabled)
        {
            this._cache.TryRemove(packKey, out _);
            return new SignedPackSyncStatus(packKey, Enabled: false, Expired: false, Revision: 0, ByteSize: 0, null, null);
        }

        var (bytes, revision, expiresAtUtc, sigValid) = await fetchAsync(cancellationToken).ConfigureAwait(false);
        if (!sigValid || bytes is null || bytes.Length == 0 || bytes.Length > maxBytes || expiresAtUtc <= nowUtc)
        {
            this._cache.TryRemove(packKey, out _);
            return new SignedPackSyncStatus(packKey, Enabled: false, Expired: expiresAtUtc <= nowUtc, Revision: revision, ByteSize: 0, expiresAtUtc, null);
        }

        string sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        string etag = $"\"{sha256[..16]}\"";
        var entry = new SignedPackCacheEntry(packKey, bytes, etag, sha256, revision, expiresAtUtc, Enabled: true);
        this._cache[packKey] = entry;

        return new SignedPackSyncStatus(packKey, Enabled: true, Expired: false, revision, bytes.Length, expiresAtUtc, etag);
    }

    /// <summary>Revokes a pack immediately (fail-closed) when Hub kill-switch flips OFF.</summary>
    public void Revoke(string packKey) => this._cache.TryRemove(packKey, out _);

    /// <summary>Tries to read a non-expired, enabled pack from cache.</summary>
    public bool TryGetActive(string packKey, DateTimeOffset nowUtc, out SignedPackCacheEntry? entry)
    {
        if (this._cache.TryGetValue(packKey, out var found) && found.Enabled && found.ExpiresAtUtc > nowUtc)
        {
            entry = found;
            return true;
        }

        entry = null;
        return false;
    }

    /// <summary>Reads status telemetry without returning editor/preset internals.</summary>
    public SignedPackSyncStatus GetStatus(string packKey, DateTimeOffset nowUtc)
    {
        if (this._cache.TryGetValue(packKey, out var found))
        {
            bool expired = found.ExpiresAtUtc <= nowUtc;
            return new SignedPackSyncStatus(
                packKey,
                Enabled: found.Enabled && !expired,
                Expired: expired,
                found.Revision,
                found.PayloadBytes.Length,
                found.ExpiresAtUtc,
                found.ETag);
        }

        return new SignedPackSyncStatus(packKey, Enabled: false, Expired: false, Revision: 0, ByteSize: 0, null, null);
    }

    /// <summary>
    /// Verifies a Hub-signed <c>HNMO-CUSTOM-PACK-V1</c> envelope with <see cref="SignedCustomPackVerifier"/>,
    /// normalizes via <see cref="CustomModulesValidator"/>, and caches each active client slice fail-closed.
    /// </summary>
    public SignedPackSyncStatus SyncVerifiedCustomPack(
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context,
        string seasonKey,
        bool featureEnabled,
        DateTimeOffset nowUtc,
        IReadOnlySet<int>? allowedClassicMonsterIds = null)
    {
        if (!featureEnabled)
        {
            this.RevokeAllCustomSlices();
            return new SignedPackSyncStatus("custom-bundle", Enabled: false, Expired: false, Revision: 0, ByteSize: 0, null, null);
        }

        var verifier = new SignedCustomPackVerifier();
        var verification = verifier.Verify(envelopeUtf8, context, allowedClassicMonsterIds);
        if (!verification.IsValid || verification.Payload is null)
        {
            this.RevokeAllCustomSlices();
            return new SignedPackSyncStatus(
                "custom-bundle",
                Enabled: false,
                Expired: verification.Status == SignedEnvelopeStatus.Expired,
                Revision: (int)Math.Clamp(verification.Payload?.Revision ?? 0, 0, int.MaxValue),
                ByteSize: 0,
                verification.Payload?.ExpiresAtUtc,
                null);
        }

        var payload = verification.Payload;
        int revision = (int)Math.Clamp(payload.Revision, 0, int.MaxValue);
        CustomModulesBundleConfig validated;
        try
        {
            var rawBundle = SignedCustomPackVerifier.ToBundleOrDefault(verification);
            validated = CustomModulesValidator.ValidateAndNormalize(rawBundle, seasonKey);
        }
        catch (InvalidOperationException)
        {
            this.RevokeAllCustomSlices();
            return new SignedPackSyncStatus("custom-bundle", Enabled: false, Expired: false, revision, 0, payload.ExpiresAtUtc, null);
        }

        this._activeCustomBundle = validated;
        this.StoreSliceIfActive("custom-titles", validated.CustomTitles.IsEffectiveEnabled(), validated.CustomTitles, revision, payload.ExpiresAtUtc);
        this.StoreSliceIfActive("custom-shader-tint", validated.ShaderTintReskin.IsEffectiveEnabled(), validated.ShaderTintReskin, revision, payload.ExpiresAtUtc);
        this.StoreSliceIfActive("custom-monster-invasion", validated.CustomMonsterInvasion.IsEffectiveEnabled(), validated.CustomMonsterInvasion, revision, payload.ExpiresAtUtc);
        this.StoreSliceIfActive("custom-map-weather", validated.MapWeatherFestival.IsEffectiveEnabled(), validated.MapWeatherFestival, revision, payload.ExpiresAtUtc);
        this.StoreSliceIfActive("custom-rank-badge", validated.RankBadgeAndTransform.IsEffectiveEnabled(), validated.RankBadgeAndTransform, revision, payload.ExpiresAtUtc);

        return new SignedPackSyncStatus(
            "custom-bundle",
            Enabled: true,
            Expired: payload.ExpiresAtUtc <= nowUtc,
            revision,
            envelopeUtf8.Length,
            payload.ExpiresAtUtc,
            null);
    }

    private void RevokeAllCustomSlices()
    {
        this._activeCustomBundle = new CustomModulesBundleConfig();
        foreach (var key in CustomSliceKeys)
        {
            this._cache.TryRemove(key, out _);
        }
    }

    private void StoreSliceIfActive<T>(string packKey, bool enabled, T sliceValue, int revision, DateTimeOffset expiresAtUtc)
    {
        if (!enabled)
        {
            this._cache.TryRemove(packKey, out _);
            return;
        }

        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(sliceValue);
        if (bytes.Length == 0 || bytes.Length > MaxCustomSliceBytes)
        {
            this._cache.TryRemove(packKey, out _);
            return;
        }

        string sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        string etag = $"\"{sha256[..16]}\"";
        this._cache[packKey] = new SignedPackCacheEntry(packKey, bytes, etag, sha256, revision, expiresAtUtc, Enabled: true);
    }
}
