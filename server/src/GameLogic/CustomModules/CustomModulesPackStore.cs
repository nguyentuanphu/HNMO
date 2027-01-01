// <copyright file="CustomModulesPackStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;

/// <summary>
/// Loads, syncs from Hub, and caches verified <c>HNMO-CUSTOM-PACK-V1</c> packs per realm/season.
/// Fail-closed and OFF by default.
/// </summary>
public sealed class CustomModulesPackStore
{
    private const string FeatureSwitch = "hub-brain:custom-modules";
    private const string HubCustomsEndpoint = "/api/studio-signed-pack";

    private readonly SignedCustomPackVerifier _verifier = new();
    private readonly object _gate = new();
    private readonly Dictionary<string, SignedCustomPackPayload> _packsByRealm = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the shared default <see cref="CustomModulesPackStore"/> instance.</summary>
    public static CustomModulesPackStore SharedDefault { get; } = new();

    /// <summary>Builds a verification context for <c>HNMO-CUSTOM-PACK-V1</c>.</summary>
    /// <param name="hostId">Bound 16-hex host ID.</param>
    /// <param name="realmKey">Target realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="seasonCode">Target season code.</param>
    /// <param name="switchEnabled">Whether <c>hub-brain:custom-modules</c> is enabled.</param>
    /// <param name="overrideTrustedKeys">Optional test public keys.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns>Configured <see cref="SignedPackVerificationContext"/>.</returns>
    public static SignedPackVerificationContext BuildContext(
        string hostId,
        string realmKey,
        string seasonCode,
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
            RealmKey = realmKey,
            SeasonCode = seasonCode,
            NowUtc = nowUtc ?? DateTimeOffset.UtcNow,
            AllowEqualRevisionOnReload = true,
            TrustedKeysByKid = keysByKid,
            VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                [FeatureSwitch] = switchEnabled,
                ["titles"] = switchEnabled,
                ["tints"] = switchEnabled,
                ["invasions"] = switchEnabled,
                ["weather"] = switchEnabled,
                ["ranks"] = switchEnabled,
                ["pets"] = switchEnabled,
                ["sets"] = switchEnabled,
                ["cards"] = switchEnabled,
                ["custom:titles-and-crest-glow"] = switchEnabled,
                ["custom:shader-tint-reskin"] = switchEnabled,
                ["custom:monster-invasion-builder"] = switchEnabled,
                ["custom:map-weather-festival"] = switchEnabled,
                ["custom:rank-badge-and-rings"] = switchEnabled,
            },
        };
    }

    /// <summary>Gets the active verified pack for <paramref name="realmKey"/>, or <c>null</c> when vanilla/off.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <returns>The active <see cref="SignedCustomPackPayload"/> or <c>null</c>.</returns>
    public SignedCustomPackPayload? GetActivePack(string realmKey)
    {
        lock (this._gate)
        {
            return this._packsByRealm.TryGetValue(realmKey, out var pack) ? pack : null;
        }
    }

    /// <summary>Returns whether a module switch (<c>titles</c>, <c>tints</c>, <c>weather</c>, <c>ranks_and_rings</c>, <c>invasions</c>) is enabled on the active pack.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="moduleKey">Module switch key.</param>
    /// <returns><c>true</c> only when a verified pack is active and explicitly enables <paramref name="moduleKey"/>.</returns>
    public bool IsModuleActive(string realmKey, string moduleKey)
    {
        lock (this._gate)
        {
            return this._packsByRealm.TryGetValue(realmKey, out var pack)
                && pack.Switches.TryGetValue(moduleKey, out var on)
                && on;
        }
    }

    /// <summary>Reloads and verifies <c>custom-modules/custom-pack-&lt;realmKey&gt;.json</c> from disk.</summary>
    /// <param name="saveDir">Host save/data directory.</param>
    /// <param name="context">Verification context.</param>
    /// <returns>The verification result.</returns>
    public SignedPackVerificationResult<SignedCustomPackPayload> ReloadFromSaveDir(
        string saveDir,
        SignedPackVerificationContext context)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDir);
        ArgumentNullException.ThrowIfNull(context);

        var filePath = PackFilePath(saveDir, context.RealmKey);
        var result = this._verifier.ReloadFromDisk(filePath, context, filePath + ".clock-hw.json");
        this.ApplyResult(context.RealmKey, result);
        return result;
    }

    /// <summary>Fetches a signed custom modules pack from Hub, verifies it, and saves only if valid.</summary>
    /// <param name="http">HTTP client.</param>
    /// <param name="hubBaseUrl">Hub base URL.</param>
    /// <param name="saveDir">Host save/data directory.</param>
    /// <param name="context">Verification context.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The verification result.</returns>
    public async Task<SignedPackVerificationResult<SignedCustomPackPayload>> SyncFromHubAsync(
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
            var disabled = SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "CUSTOM_MODULES_DISABLED",
                "Custom Modules are disabled by Hub policy.",
                "Module Tùy chỉnh đang tắt theo cấu hình Hub.");
            this.ApplyResult(context.RealmKey, disabled);
            return disabled;
        }

        byte[] rawBytes;
        try
        {
            var url = new Uri(hubBaseUrl, $"{HubCustomsEndpoint}?hostId={Uri.EscapeDataString(context.HostId)}&kind=custom&realmKey={Uri.EscapeDataString(context.RealmKey)}");
            using var response = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                    SignedEnvelopeStatus.Malformed,
                    "CUSTOM_MODULES_HTTP_ERROR",
                    $"Hub returned HTTP {(int)response.StatusCode}.",
                    $"Hub trả về lỗi HTTP {(int)response.StatusCode}.");
            }

            rawBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "CUSTOM_MODULES_HUB_UNREACHABLE",
                "Hub Custom Modules Studio could not be reached.",
                "Không thể kết nối tới Hub Studio Module Tùy chỉnh.");
        }

        var result = this._verifier.Verify(rawBytes, context);
        this.ApplyResult(context.RealmKey, result);
        if (result.IsValid)
        {
            var filePath = PackFilePath(saveDir, context.RealmKey);
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            await File.WriteAllBytesAsync(filePath, rawBytes, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private static string PackFilePath(string saveDir, string realmKey)
        => Path.Combine(saveDir, "custom-modules", $"custom-pack-{realmKey}.json");

    private void ApplyResult(string realmKey, SignedPackVerificationResult<SignedCustomPackPayload> result)
    {
        lock (this._gate)
        {
            if (result.IsValid && result.Payload is not null)
            {
                this._packsByRealm[realmKey] = result.Payload;
            }
            else
            {
                this._packsByRealm.Remove(realmKey);
            }
        }
    }
}
