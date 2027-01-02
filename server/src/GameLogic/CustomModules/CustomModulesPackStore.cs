// <copyright file="CustomModulesPackStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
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
    /// <param name="moduleSwitches">Optional per-module policy switch overrides.</param>
    /// <returns>Configured <see cref="SignedPackVerificationContext"/>.</returns>
    public static SignedPackVerificationContext BuildContext(
        string hostId,
        string realmKey,
        string seasonCode,
        bool switchEnabled,
        IReadOnlyList<byte[]>? overrideTrustedKeys = null,
        DateTimeOffset? nowUtc = null,
        IReadOnlyDictionary<string, bool>? moduleSwitches = null)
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

        IReadOnlyDictionary<string, bool>? effectiveSwitches = moduleSwitches;
        if (effectiveSwitches is null && !switchEnabled)
        {
            var policy = DeveloperHub.EvaluateFeaturePolicy(nowUtc?.UtcDateTime);
            if (policy.IsVerified && policy.Status == FeaturePolicyStatus.Valid)
            {
                effectiveSwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
                {
                    ["custom:titles-and-crest-glow"] = policy.EnabledFeatures.Contains("custom:titles-and-crest-glow", StringComparer.OrdinalIgnoreCase),
                    ["custom:shader-tint-reskin"] = policy.EnabledFeatures.Contains("custom:shader-tint-reskin", StringComparer.OrdinalIgnoreCase),
                    ["custom:monster-invasion-builder"] = policy.EnabledFeatures.Contains("custom:monster-invasion-builder", StringComparer.OrdinalIgnoreCase),
                    ["custom:map-weather-festival"] = policy.EnabledFeatures.Contains("custom:map-weather-festival", StringComparer.OrdinalIgnoreCase),
                    ["custom:rank-badge-and-rings"] = policy.EnabledFeatures.Contains("custom:rank-badge-and-rings", StringComparer.OrdinalIgnoreCase),
                };
            }
        }

        bool ResolveSwitch(string fullKey, string shortKey)
        {
            if (effectiveSwitches is null)
            {
                return switchEnabled;
            }

            if (effectiveSwitches.TryGetValue(fullKey, out var fullOn))
            {
                return switchEnabled || fullOn;
            }

            if (effectiveSwitches.TryGetValue(shortKey, out var shortOn))
            {
                return switchEnabled || shortOn;
            }

            return switchEnabled;
        }

        var titlesOn = ResolveSwitch("custom:titles-and-crest-glow", "titles");
        var tintsOn = ResolveSwitch("custom:shader-tint-reskin", "tints");
        var invasionsOn = ResolveSwitch("custom:monster-invasion-builder", "invasions");
        var weatherOn = ResolveSwitch("custom:map-weather-festival", "weather");
        var ranksOn = ResolveSwitch("custom:rank-badge-and-rings", "ranks_and_rings")
            || ResolveSwitch("custom:rank-badge-and-rings", "ranks");
        var anyModuleOn = switchEnabled || titlesOn || tintsOn || invasionsOn || weatherOn || ranksOn;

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
                [FeatureSwitch] = anyModuleOn,
                ["titles"] = titlesOn,
                ["tints"] = tintsOn,
                ["invasions"] = invasionsOn,
                ["weather"] = weatherOn,
                ["ranks"] = ranksOn,
                ["ranks_and_rings"] = ranksOn,
                ["pets"] = switchEnabled,
                ["sets"] = switchEnabled,
                ["cards"] = switchEnabled,
                ["custom:titles-and-crest-glow"] = titlesOn,
                ["custom:shader-tint-reskin"] = tintsOn,
                ["custom:monster-invasion-builder"] = invasionsOn,
                ["custom:map-weather-festival"] = weatherOn,
                ["custom:rank-badge-and-rings"] = ranksOn,
            },
        };
    }

    /// <summary>Gets the active verified pack for <paramref name="realmKey"/>, or <c>null</c> when vanilla/off/expired.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns>The active <see cref="SignedCustomPackPayload"/> or <c>null</c>.</returns>
    public SignedCustomPackPayload? GetActivePack(string realmKey, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this._gate)
        {
            return this._packsByRealm.TryGetValue(realmKey, out var pack)
                && (pack.ExpiresAtUtc == default || pack.ExpiresAtUtc > now)
                ? pack
                : null;
        }
    }

    /// <summary>Returns whether a module switch (<c>titles</c>, <c>tints</c>, <c>weather</c>, <c>ranks_and_rings</c>, <c>invasions</c>) is enabled on the active pack.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="moduleKey">Module switch key.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <returns><c>true</c> only when a verified, non-expired pack is active and explicitly enables <paramref name="moduleKey"/>.</returns>
    public bool IsModuleActive(string realmKey, string moduleKey, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (this._gate)
        {
            return this._packsByRealm.TryGetValue(realmKey, out var pack)
                && (pack.ExpiresAtUtc == default || pack.ExpiresAtUtc > now)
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
    /// <param name="accountToken">Optional host Hub account bearer token; falls back to <see cref="DeveloperHub.ReadState"/> when omitted.</param>
    /// <returns>The verification result.</returns>
    public async Task<SignedPackVerificationResult<SignedCustomPackPayload>> SyncFromHubAsync(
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
            var disabled = SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "CUSTOM_MODULES_DISABLED",
                "Custom Modules are disabled by Hub policy.",
                "Module Tùy chỉnh đang tắt theo cấu hình Hub.");
            this.ApplyResult(context.RealmKey, disabled, preserveGoodCopyOnFailure: false);
            return disabled;
        }

        byte[] rawBytes;
        try
        {
            var url = new Uri(hubBaseUrl, $"{HubCustomsEndpoint}?hostId={Uri.EscapeDataString(context.HostId)}&kind=custom&realmKey={Uri.EscapeDataString(context.RealmKey)}");
            var token = !string.IsNullOrWhiteSpace(accountToken) ? accountToken.Trim() : DeveloperHub.ReadState().HostAccountToken;
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add("X-HNMO-Account", "1");
            }

            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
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
        this.ApplyResult(context.RealmKey, result, preserveGoodCopyOnFailure: true);
        if (result.IsValid)
        {
            var filePath = PackFilePath(saveDir, context.RealmKey);
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            var tempPath = filePath + ".tmp";
            await File.WriteAllBytesAsync(tempPath, rawBytes, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, filePath, overwrite: true);
        }

        return result;
    }

    /// <summary>
    /// Builds a <see cref="SignedPackVerificationContext"/> taking the host ID and per-module switches
    /// from the verified <see cref="DeveloperHub.EvaluateFeaturePolicy"/> state.
    /// </summary>
    public static SignedPackVerificationContext BuildContextFromPolicy(
        string realmKey,
        string seasonCode,
        IReadOnlyList<byte[]>? overrideTrustedKeys = null,
        DateTimeOffset? nowUtc = null,
        IReadOnlyDictionary<string, bool>? overridePolicySwitches = null)
    {
        var hostId = (DeveloperHub.MachineId ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(hostId))
        {
            return BuildContext(string.Empty, realmKey, seasonCode, switchEnabled: false, overrideTrustedKeys, nowUtc, moduleSwitches: null);
        }

        Dictionary<string, bool> moduleSwitches;
        if (overridePolicySwitches is not null)
        {
            moduleSwitches = new Dictionary<string, bool>(overridePolicySwitches, StringComparer.Ordinal);
        }
        else
        {
            var policy = DeveloperHub.EvaluateFeaturePolicy(nowUtc?.UtcDateTime);
            moduleSwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
            {
                [FeatureSwitch] = policy.IsFeatureAllowed(FeatureSwitch),
                ["custom:titles-and-crest-glow"] = policy.IsFeatureAllowed("custom:titles-and-crest-glow"),
                ["custom:shader-tint-reskin"] = policy.IsFeatureAllowed("custom:shader-tint-reskin"),
                ["custom:monster-invasion-builder"] = policy.IsFeatureAllowed("custom:monster-invasion-builder"),
                ["custom:map-weather-festival"] = policy.IsFeatureAllowed("custom:map-weather-festival"),
                ["custom:rank-badge-and-rings"] = policy.IsFeatureAllowed("custom:rank-badge-and-rings"),
            };
        }

        var anyOn = moduleSwitches.Values.Any(v => v);
        return BuildContext(hostId, realmKey, seasonCode, anyOn, overrideTrustedKeys, nowUtc, moduleSwitches);
    }

    /// <summary>
    /// Loads and verifies the saved custom-modules pack for <paramref name="realmKey"/> at season start;
    /// fails closed (all modules off) and never throws on missing, expired, or invalid packs.
    /// </summary>
    public SignedPackVerificationResult<SignedCustomPackPayload>? LoadSavedForSeason(
        string saveDir,
        string realmKey,
        string seasonCode,
        IReadOnlyList<byte[]>? overrideTrustedKeys = null,
        DateTimeOffset? nowUtc = null,
        IReadOnlyDictionary<string, bool>? overridePolicySwitches = null)
    {
        if (string.IsNullOrWhiteSpace(saveDir) || string.IsNullOrWhiteSpace(realmKey))
        {
            return null;
        }

        try
        {
            var context = BuildContextFromPolicy(realmKey, seasonCode, overrideTrustedKeys, nowUtc, overridePolicySwitches);
            return this.ReloadFromSaveDir(saveDir, context);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            lock (this._gate)
            {
                this._packsByRealm.Remove(realmKey);
            }

            return null;
        }
    }

    /// <summary>
    /// Loads the saved pack for <paramref name="realmKey"/> and refreshes it from the Hub when configured;
    /// without Hub, or with an expired or invalid pack, everything stays off and the server starts normally.
    /// </summary>
    public async Task<SignedPackVerificationResult<SignedCustomPackPayload>?> InitializeForSeasonAsync(
        string saveDir,
        string realmKey,
        string seasonCode,
        HttpClient? http = null,
        Uri? hubBaseUrl = null,
        IReadOnlyList<byte[]>? overrideTrustedKeys = null,
        DateTimeOffset? nowUtc = null,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, bool>? overridePolicySwitches = null)
    {
        if (string.IsNullOrWhiteSpace(saveDir) || string.IsNullOrWhiteSpace(realmKey))
        {
            return null;
        }

        SignedPackVerificationResult<SignedCustomPackPayload>? localResult = null;
        if (this.GetActivePack(realmKey, nowUtc) is null)
        {
            localResult = this.LoadSavedForSeason(saveDir, realmKey, seasonCode, overrideTrustedKeys, nowUtc, overridePolicySwitches);
        }

        var context = BuildContextFromPolicy(realmKey, seasonCode, overrideTrustedKeys, nowUtc, overridePolicySwitches);
        if (string.IsNullOrWhiteSpace(context.HostId)
            || !context.VerifiedPolicySwitches.TryGetValue(FeatureSwitch, out var enabled)
            || !enabled)
        {
            var disabled = SignedPackVerificationResult<SignedCustomPackPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "CUSTOM_MODULES_DISABLED",
                "Custom Modules are disabled by Hub policy.",
                "Module Tùy chỉnh đang tắt theo cấu hình Hub.");
            this.ApplyResult(context.RealmKey, disabled, preserveGoodCopyOnFailure: false);
            return localResult ?? disabled;
        }

        var hubUri = hubBaseUrl ?? (Uri.TryCreate(DeveloperHub.Url, UriKind.Absolute, out var configured) ? configured : null);
        if (hubUri is null)
        {
            return localResult;
        }

        try
        {
            using var client = http is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(10) } : null;
            return await this.SyncFromHubAsync(http ?? client!, hubUri, saveDir, context, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException)
        {
            return localResult;
        }
    }

    private static string PackFilePath(string saveDir, string realmKey)
        => Path.Combine(saveDir, "custom-modules", $"custom-pack-{realmKey}.json");

    private void ApplyResult(
        string realmKey,
        SignedPackVerificationResult<SignedCustomPackPayload> result,
        bool preserveGoodCopyOnFailure = false)
    {
        lock (this._gate)
        {
            if (result.IsValid && result.Payload is not null)
            {
                this._packsByRealm[realmKey] = result.Payload;
            }
            else if (!preserveGoodCopyOnFailure || result.Status == SignedEnvelopeStatus.FeatureDisabled)
            {
                this._packsByRealm.Remove(realmKey);
            }
        }
    }
}
