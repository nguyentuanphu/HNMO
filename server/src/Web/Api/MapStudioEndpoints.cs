// <copyright file="MapStudioEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.GameLogic;
using HNMO.GameLogic.MapStudio;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Maps <c>GET /api/client/maps/{mapId}/override.json</c> serving server-verified
/// <c>HNMO-MAP-OVERRIDE-V1</c> payloads (or clean vanilla fallback) with <c>ETag</c>/<c>304</c>.
/// </summary>
public static class MapStudioEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
    /// <summary>
    /// Registers <see cref="MapOverridePackStore"/> in DI.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddMapStudioServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(sp => new MapOverridePackStore(ResolveStudioPacksDirectory(sp)));
        return services;
    }

    internal static string ResolveStudioPacksDirectory(IServiceProvider sp)
    {
        var settings = sp.GetService<IHostSettingsService>();
        var saveDir = (settings is not null && !string.IsNullOrWhiteSpace(settings.SettingsFilePath))
            ? (Path.GetDirectoryName(Path.GetFullPath(settings.SettingsFilePath))
                ?? Path.Combine(AppContext.BaseDirectory, "save"))
            : (Path.GetDirectoryName(Path.GetFullPath(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)))
                ?? Path.Combine(AppContext.BaseDirectory, "save"));
        return Path.Combine(saveDir, "studio-packs");
    }

    internal static Dictionary<string, byte[]> BuildTrustedKeys()
    {
        var trustedKeys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        AddTrustedKey(trustedKeys, IntegrityVerifier.LoadEmbeddedLicenceKeyPem());
        AddTrustedKey(trustedKeys, IntegrityVerifier.LoadEmbeddedPublicKeyPem());
        return trustedKeys;
    }

    /// <summary>
    /// Maps <c>/api/client/maps/{mapId:int}/override.json</c>.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapMapStudioEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/client/maps/{mapId:int}/override.json", HandleGetOverride)
            .AllowAnonymous();
        return endpoints;
    }

    /// <summary>Handles <c>GET /api/client/maps/{mapId}/override.json?realm={realmKey}</c>.</summary>
    public static IResult HandleGetOverride(
        HttpContext httpContext,
        MapOverridePackStore store,
        int mapId,
        string? realm = null,
        string? season = null)
    {
        var effectiveRealm = NormalizeRealmAlias(
            string.IsNullOrWhiteSpace(realm) ? season : realm);
        var effectiveSeason = NormalizeSeasonCode(season, effectiveRealm);

        var policy = DeveloperHub.EvaluateFeaturePolicy();
        var isEnabled = policy.IsVerified
            && policy.Status == FeaturePolicyStatus.Valid
            && policy.IsFeatureAllowed("map-studio:enabled")
            && policy.EnabledFeatures.Contains("map-studio:enabled", StringComparer.OrdinalIgnoreCase);

        if (!isEnabled)
        {
            return Results.Json(new
            {
                schemaVersion = 1,
                domain = SignedStudioDomains.MapOverrideDomain,
                mapId,
                revision = 0,
                isVanilla = true,
                enabled = false,
                tileOverrides = Array.Empty<object>(),
                objectOverrides = Array.Empty<object>(),
            }, JsonOptions);
        }

        var trustedKeys = BuildTrustedKeys();

        var verifiedSwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["map-studio:enabled"] = true,
        };
        foreach (var feature in policy.EnabledFeatures)
        {
            verifiedSwitches[feature] = true;
        }

        var hostId = ResolveHostId();

        var context = new SignedPackVerificationContext
        {
            HostId = hostId,
            RealmKey = effectiveRealm,
            SeasonCode = effectiveSeason,
            NowUtc = DateTimeOffset.UtcNow,
            TrustedKeysByKid = trustedKeys,
            VerifiedPolicySwitches = verifiedSwitches,
        };

        var snapshot = store.GetOrLoadFromDisk(mapId, context);
        if (snapshot.IsVanilla || snapshot.Payload is null)
        {
            return Results.Json(new
            {
                schemaVersion = 1,
                domain = SignedStudioDomains.MapOverrideDomain,
                mapId,
                revision = 0,
                isVanilla = true,
                enabled = true,
                tileOverrides = Array.Empty<object>(),
                objectOverrides = Array.Empty<object>(),
            }, JsonOptions);
        }

        var payload = snapshot.Payload;
        var etagSeed = $"{effectiveRealm}:{mapId}:{payload.Revision}:{payload.Sha256}";
        var etag = $"\"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(etagSeed)))[..16]}\"";
        httpContext.Response.Headers.ETag = etag;
        var ifNoneMatch = httpContext.Request.Headers.IfNoneMatch.ToString();
        if (!string.IsNullOrWhiteSpace(ifNoneMatch)
            && (ifNoneMatch.Trim() == "*"
                || ifNoneMatch.Split(',').Any(tag => string.Equals(tag.Trim(), etag, StringComparison.Ordinal))))
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        return Results.Json(new
        {
            schemaVersion = 1,
            domain = SignedStudioDomains.MapOverrideDomain,
            mapId = payload.MapId,
            revision = payload.Revision,
            seasonCode = payload.SeasonCode,
            presetId = payload.PresetId,
            sha256 = payload.Sha256,
            isVanilla = false,
            enabled = true,
            tileOverrides = payload.TileOverrides,
            objectOverrides = payload.ObjectOverrides,
        }, JsonOptions);
    }

    private static void AddTrustedKey(Dictionary<string, byte[]> trustedKeys, byte[]? pem)
    {
        if (pem is { Length: > 0 } && Ed25519Verifier.ComputeKeyId(pem) is { Length: > 0 } kid)
        {
            trustedKeys[kid] = pem;
        }
    }

    private static string ResolveHostId()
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

    private static string NormalizeSeasonCode(string? season, string effectiveRealm)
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

    private static string NormalizeRealmAlias(string? value)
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
}
