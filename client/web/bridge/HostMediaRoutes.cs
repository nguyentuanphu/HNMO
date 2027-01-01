using System.Text;
using System.Text.Json;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Interfaces.SignedStudio;
using HNMO.Security.Core;

/// <summary>
/// Serves the verified Hub-hosted brand pack (<c>HNMO-BRAND-PACK-V1</c>, <c>hub-brain:cloud-brand-studio</c>)
/// to the website and web game client, fail-closed and OFF by default.
/// </summary>
internal static class HostMediaRoutes
{
    private const string BrandPackRoute = "/api/website/brand-pack";
    private const string BrandFeatureSwitch = "hub-brain:cloud-brand-studio";
    private const string BrandCdnPrefix = "https://download.hnmo.au/brand/";
    private const int MaximumEnvelopeBytes = 64 * 1024;
    private const long MaxTotalAssetBytes = 2L * 1024 * 1024;
    private static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);
    private static readonly HashSet<string> EligibleTiers = new(StringComparer.Ordinal)
    {
        "tier_1_brand", "tier_2_map_studio", "tier_3_custom_modules", "tier_4_verified_partner",
    };

    internal static Func<string, bool>? OverrideFeatureForTests { get; set; }

    internal static IReadOnlyList<byte[]>? OverrideTrustedKeysForTests { get; set; }

    internal static string? OverrideHostIdForTests { get; set; }

    internal static DateTimeOffset? OverrideNowUtcForTests { get; set; }

    public static void Map(WebApplication app, PortalOptions options, string readPolicy)
    {
        app.MapGet(BrandPackRoute, (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            var saveDir = ResolveSaveDir(options);
            if (!IsOptInFeatureEnabled(BrandFeatureSwitch, saveDir))
            {
                return Results.Json(new
                {
                    enabled = false,
                    serverName = string.Empty,
                    tagline = new { en = string.Empty, vi = string.Empty },
                    assets = Array.Empty<object>(),
                });
            }

            var brand = TryLoadVerifiedBrandPack(saveDir);
            if (brand is null)
            {
                return Results.Json(new
                {
                    enabled = true,
                    serverName = string.Empty,
                    tagline = new { en = string.Empty, vi = string.Empty },
                    assets = Array.Empty<object>(),
                });
            }

            return Results.Json(new
            {
                enabled = true,
                serverName = brand.Value.ServerName,
                tagline = brand.Value.Tagline,
                assets = brand.Value.Assets,
            });
        }).RequireRateLimiting(readPolicy);
    }

    private static bool IsOptInFeatureEnabled(string featureId, string saveDir)
    {
        if (OverrideFeatureForTests is { } testOverride)
        {
            return testOverride(featureId);
        }

        var nowUtc = OverrideNowUtcForTests ?? DateTimeOffset.UtcNow;
        var hubStatePath = Path.Combine(saveDir, HubFolderLimits.StateFileName);
        var policy = BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(
            hubStatePath,
            nowUtc,
            OverrideHostIdForTests ?? HostMachineIdentity.MachineId,
            HostMachineIdentity.LegacyMachineId);
        return policy.IsVerified
            && policy.Status == FeaturePolicyStatus.Valid
            && (policy.ExpiresAt is null || nowUtc <= policy.ExpiresAt)
            && policy.EnabledFeatures.Contains(featureId, StringComparer.OrdinalIgnoreCase)
            && !policy.DisabledFeatures.Contains(featureId, StringComparer.OrdinalIgnoreCase)
            && !policy.GlobalDisable.Contains(featureId, StringComparer.OrdinalIgnoreCase);
    }

    private static string ResolveSaveDir(PortalOptions options)
    {
        var settingsPath = !string.IsNullOrWhiteSpace(options.SettingsFilePath)
            ? options.SettingsFilePath
            : HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        return Path.GetDirectoryName(settingsPath) ?? Path.Combine(AppContext.BaseDirectory, "save");
    }

    private static Dictionary<string, byte[]> BuildTrustedKeysByKid()
    {
        var keysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        foreach (var key in OverrideTrustedKeysForTests ?? SecurityKeys.Documents)
        {
            if (Ed25519Verifier.TryParsePemPublicKey(key, rawKey, out var kid) && !string.IsNullOrWhiteSpace(kid))
            {
                keysByKid[kid] = key;
            }
        }

        return keysByKid;
    }

    private static (string ServerName, object Tagline, List<object> Assets)? TryLoadVerifiedBrandPack(string saveDir)
    {
        var path = Path.Combine(saveDir, "hub-brain", "brand-pack.json");
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaximumEnvelopeBytes)
            {
                return null;
            }

            var rawBytes = File.ReadAllBytes(path);
            using var doc = JsonDocument.Parse(rawBytes);
            var env = doc.RootElement;
            if (env.ValueKind != JsonValueKind.Object
                || !env.TryGetProperty("schemaVersion"u8, out var schemaProp) || !schemaProp.TryGetInt32(out var schemaVersion) || schemaVersion != 1
                || !env.TryGetProperty("domain"u8, out var domainProp) || !string.Equals(domainProp.GetString(), SignedStudioDomains.BrandPackDomain, StringComparison.Ordinal)
                || !env.TryGetProperty("kid"u8, out var kidProp) || kidProp.ValueKind != JsonValueKind.String
                || !env.TryGetProperty("signatureBase64Url"u8, out var sigProp) || sigProp.ValueKind != JsonValueKind.String
                || !env.TryGetProperty("payload"u8, out var payloadProp) || payloadProp.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var kid = kidProp.GetString() ?? string.Empty;
            var keysByKid = BuildTrustedKeysByKid();
            if (!keysByKid.TryGetValue(kid, out var publicKeyBytes) || publicKeyBytes.Length == 0)
            {
                return null;
            }

            if (!CanonicalJsonCodec.TryDecodeBase64Url(sigProp.GetString(), out var signatureBytes)
                || signatureBytes.Length != Ed25519Verifier.SignatureSize)
            {
                return null;
            }

            var domainPrefixBytes = Encoding.UTF8.GetBytes(SignedStudioDomains.BrandPackPrefix);
            var canonicalPayload = CanonicalJsonCodec.SerializeCanonical(payloadProp);
            var sigOk = publicKeyBytes.Length == Ed25519Verifier.PublicKeySize
                ? Ed25519Verifier.VerifyDomainSeparatedRaw(domainPrefixBytes, canonicalPayload, signatureBytes, publicKeyBytes)
                : Ed25519Verifier.VerifyDomainSeparatedPem(domainPrefixBytes, canonicalPayload, signatureBytes, publicKeyBytes);
            if (!sigOk)
            {
                return null;
            }

            var expectedHostId = (OverrideHostIdForTests ?? HostMachineIdentity.MachineId).Trim();
            var hostId = payloadProp.TryGetProperty("hostId", out var hostEl) && hostEl.ValueKind == JsonValueKind.String ? hostEl.GetString()?.Trim() : null;
            if (string.IsNullOrEmpty(hostId) || !string.Equals(hostId, expectedHostId, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var featureSwitch = payloadProp.TryGetProperty("featureSwitch", out var fsEl) && fsEl.ValueKind == JsonValueKind.String ? fsEl.GetString()?.Trim() : null;
            var tier = payloadProp.TryGetProperty("tier", out var tierEl) && tierEl.ValueKind == JsonValueKind.String ? tierEl.GetString()?.Trim() : null;
            if (!string.Equals(featureSwitch, BrandFeatureSwitch, StringComparison.Ordinal)
                || string.IsNullOrEmpty(tier)
                || !EligibleTiers.Contains(tier))
            {
                return null;
            }

            if (!payloadProp.TryGetProperty("revision", out var revEl) || !revEl.TryGetInt64(out var revision) || revision <= 0)
            {
                return null;
            }

            var revHighWaterPath = Path.Combine(saveDir, "hub-brain", "brand-pack.rev");
            if (File.Exists(revHighWaterPath)
                && long.TryParse(File.ReadAllText(revHighWaterPath).Trim(), out var lastRev)
                && revision < lastRev)
            {
                return null;
            }

            var nowUtc = OverrideNowUtcForTests ?? DateTimeOffset.UtcNow;
            if (!payloadProp.TryGetProperty("issuedAtUtc", out var issuedEl) || !issuedEl.TryGetDateTimeOffset(out var issuedAtUtc)
                || !payloadProp.TryGetProperty("expiresAtUtc", out var expiresEl) || !expiresEl.TryGetDateTimeOffset(out var expiresAtUtc)
                || expiresAtUtc <= issuedAtUtc
                || issuedAtUtc > nowUtc + MaxClockSkew
                || nowUtc >= expiresAtUtc)
            {
                return null;
            }

            var serverName = payloadProp.TryGetProperty("serverName", out var sn) && sn.ValueKind == JsonValueKind.String
                ? sn.GetString()?.Trim() ?? string.Empty
                : string.Empty;
            if (string.IsNullOrWhiteSpace(serverName) || serverName.Length > 40 || serverName.Contains('<') || serverName.Contains('>'))
            {
                return null;
            }

            var en = string.Empty;
            var vi = string.Empty;
            if (payloadProp.TryGetProperty("tagline", out var tl) && tl.ValueKind == JsonValueKind.Object)
            {
                en = tl.TryGetProperty("en", out var enEl) && enEl.ValueKind == JsonValueKind.String ? enEl.GetString() ?? string.Empty : string.Empty;
                vi = tl.TryGetProperty("vi", out var viEl) && viEl.ValueKind == JsonValueKind.String ? viEl.GetString() ?? string.Empty : string.Empty;
            }

            long totalBytes = 0;
            var assets = new List<object>();
            if (payloadProp.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in assetsEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        return null;
                    }

                    var slot = item.TryGetProperty("slot", out var slotEl) && slotEl.ValueKind == JsonValueKind.String ? slotEl.GetString() : null;
                    var url = item.TryGetProperty("url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String ? urlEl.GetString() : null;
                    var sha256 = item.TryGetProperty("sha256", out var shaEl) && shaEl.ValueKind == JsonValueKind.String ? shaEl.GetString() : null;
                    var bytes = item.TryGetProperty("bytes", out var bytesEl) && bytesEl.TryGetInt64(out var b) ? b : 0;
                    if (string.IsNullOrWhiteSpace(slot)
                        || !IsSafeBrandAssetUrl(url)
                        || string.IsNullOrWhiteSpace(sha256)
                        || sha256.Length != 64
                        || !sha256.All(Uri.IsHexDigit)
                        || bytes <= 0)
                    {
                        return null;
                    }

                    totalBytes += bytes;
                    if (totalBytes > MaxTotalAssetBytes)
                    {
                        return null;
                    }

                    assets.Add(new { slot, url, sha256 });
                }
            }

            if (File.Exists(revHighWaterPath)
                && long.TryParse(File.ReadAllText(revHighWaterPath).Trim(), out var prevRev))
            {
                if (revision > prevRev)
                {
                    File.WriteAllText(revHighWaterPath, revision.ToString());
                }
            }
            else
            {
                File.WriteAllText(revHighWaterPath, revision.ToString());
            }

            return (serverName, new { en, vi }, assets);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool IsSafeBrandAssetUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || url.Contains("..", StringComparison.Ordinal)
            || url.IndexOfAny(['?', '#', '\\', '<', '>', '"', '\'', '(', ')', ' ', '\t', '\r', '\n']) >= 0
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Host, "download.hnmo.au", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || !uri.AbsolutePath.StartsWith("/brand/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return uri.AbsolutePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            || uri.AbsolutePath.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
            || uri.AbsolutePath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase);
    }
}
