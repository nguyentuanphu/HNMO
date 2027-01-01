// <copyright file="MapStudioHostContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MapStudio;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;

/// <summary>
/// Shared pack-directory and verification-context resolver used by both the web API
/// (<c>MapStudioEndpoints</c>) and running game servers (<c>MapStudioTileSyncPlugIn</c>) so both
/// evaluate the exact same <c>studio-packs</c> folder and policy/signature context.
/// </summary>
public static class MapStudioHostContext
{
    /// <summary>
    /// Resolves the <c>studio-packs</c> directory from <paramref name="settingsFilePath"/> (or the default host settings path).
    /// </summary>
    /// <param name="settingsFilePath">Optional host settings file path.</param>
    /// <returns>The full path to the <c>studio-packs</c> directory.</returns>
    public static string ResolveStudioPacksDirectory(string? settingsFilePath = null)
    {
        var basePath = !string.IsNullOrWhiteSpace(settingsFilePath)
            ? settingsFilePath
            : HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var saveDir = Path.GetDirectoryName(Path.GetFullPath(basePath))
            ?? Path.Combine(AppContext.BaseDirectory, "save");
        return Path.Combine(saveDir, "studio-packs");
    }

    /// <summary>
    /// Builds the embedded trusted Ed25519 document/signing keys dictionary.
    /// </summary>
    /// <returns>Trusted keys keyed by key ID.</returns>
    public static Dictionary<string, byte[]> BuildTrustedKeys()
    {
        var trustedKeys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        AddTrustedKey(trustedKeys, IntegrityVerifier.LoadEmbeddedLicenceKeyPem());
        AddTrustedKey(trustedKeys, IntegrityVerifier.LoadEmbeddedPublicKeyPem());
        return trustedKeys;
    }

    /// <summary>
    /// Resolves the 16-hex host identifier used to verify host-bound Map Studio packs.
    /// </summary>
    /// <returns>The 16-hex host ID.</returns>
    public static string ResolveHostId()
    {
        foreach (var candidate in new[]
        {
            DeveloperHub.MachineId,
            DeveloperHub.LegacyMachineId,
            HostMachineIdentity.MachineId,
            HostMachineIdentity.LegacyMachineId,
        })
        {
            if (IsHex16(candidate))
            {
                return candidate!.Trim();
            }
        }

        return HostMachineIdentity.LegacyMachineId;
    }

    /// <summary>
    /// Normalizes a season/realm alias to the canonical Map Studio realm key (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>).
    /// </summary>
    /// <param name="value">The raw realm or season string.</param>
    /// <returns>The normalized realm key.</returns>
    public static string NormalizeRealmAlias(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "s6";
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "s6" or "season6" or "season-6" or "seasonsix" or "s6.3" or "season6.3" or "season-6.3" or "s63" => "s6",
            "s9" or "season9" or "season-9" or "seasonnine" or "s9.2" => "s9",
            "classic" or "classic097d" or "classic-097d" or "097d" or "0.97d" => "classic",
            "arena" => "arena",
            _ => "s6",
        };
    }

    /// <summary>
    /// Normalizes a season code string relative to <paramref name="effectiveRealm"/>.
    /// </summary>
    /// <param name="season">The raw season string.</param>
    /// <param name="effectiveRealm">The normalized realm key.</param>
    /// <returns>The normalized season code.</returns>
    public static string NormalizeSeasonCode(string? season, string effectiveRealm)
    {
        if (string.IsNullOrWhiteSpace(season))
        {
            return effectiveRealm;
        }

        return season.Trim().ToLowerInvariant() switch
        {
            "classic097d" or "classic-097d" or "097d" or "0.97d" => "classic",
            var s => s,
        };
    }

    /// <summary>
    /// Builds the <see cref="SignedPackVerificationContext"/> for the current host and season,
    /// or returns <c>null</c> when the <c>map-studio:enabled</c> Hub policy switch is not active.
    /// </summary>
    /// <param name="realm">Optional realm override (defaults to <see cref="HnmoSeasonInstance.Current"/>).</param>
    /// <param name="season">Optional season override.</param>
    /// <returns>A valid verification context, or <c>null</c> when disabled by policy.</returns>
    public static SignedPackVerificationContext? CreateVerificationContext(string? realm = null, string? season = null)
    {
        var rawRealm = string.IsNullOrWhiteSpace(realm)
            ? (string.IsNullOrWhiteSpace(season) ? HnmoSeasonInstance.Current : season)
            : realm;
        var effectiveRealm = NormalizeRealmAlias(rawRealm);
        var effectiveSeason = NormalizeSeasonCode(season, effectiveRealm);

        var policy = DeveloperHub.EvaluateFeaturePolicy();
        var isEnabled = policy.IsVerified
            && policy.Status == FeaturePolicyStatus.Valid
            && policy.IsFeatureAllowed("map-studio:enabled")
            && policy.EnabledFeatures.Contains("map-studio:enabled", StringComparer.OrdinalIgnoreCase);

        if (!isEnabled)
        {
            return null;
        }

        var verifiedSwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["map-studio:enabled"] = true,
        };
        foreach (var feature in policy.EnabledFeatures)
        {
            verifiedSwitches[feature] = true;
        }

        return new SignedPackVerificationContext
        {
            HostId = ResolveHostId(),
            RealmKey = effectiveRealm,
            SeasonCode = effectiveSeason,
            NowUtc = DateTimeOffset.UtcNow,
            TrustedKeysByKid = BuildTrustedKeys(),
            VerifiedPolicySwitches = verifiedSwitches,
        };
    }

    private static void AddTrustedKey(Dictionary<string, byte[]> trustedKeys, byte[]? pem)
    {
        if (pem is { Length: > 0 } && Ed25519Verifier.ComputeKeyId(pem) is { Length: > 0 } kid)
        {
            trustedKeys[kid] = pem;
        }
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
}
