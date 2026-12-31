using System.Text.Json;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Interfaces.SignedStudio;

/// <summary>
/// Serves verified Hub-hosted map overrides (<c>map-studio:enabled</c>) and brand studio pictures
/// (<c>hub-brain:cloud-brand-studio</c>) to the game client, fail-closed and OFF by default.
/// </summary>
internal static class HostMediaRoutes
{
    private const string MapOverrideRoute = "/api/website/map-override";
    private const string BrandPackRoute = "/api/website/brand-pack";
    private const string BrandCdnPrefix = "https://download.hnmo.au/brand/";
    private const int MaximumFileBytes = 64 * 1024;

    internal static Func<string, bool>? OverrideFeatureForTests { get; set; }

    public static void Map(WebApplication app, PortalOptions options, string readPolicy)
    {
        app.MapGet(MapOverrideRoute, (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            var saveDir = ResolveSaveDir(options);
            if (!IsOptInFeatureEnabled("map-studio:enabled", saveDir))
            {
                return Results.Json(new { enabled = false, isVanilla = true, payload = (object?)null });
            }

            if (!int.TryParse(context.Request.Query["mapId"].ToString(), out var mapId) || mapId < 0)
            {
                return Results.Json(new { enabled = true, isVanilla = true, payload = (object?)null });
            }

            var season = context.Request.Query["season"].ToString().Trim();
            if (string.IsNullOrEmpty(season))
            {
                season = "s6";
            }

            var payload = TryLoadMapOverride(saveDir, mapId, season);
            return payload is null
                ? Results.Json(new { enabled = true, isVanilla = true, payload = (object?)null })
                : Results.Json(new { enabled = true, isVanilla = false, payload = payload.Value });
        }).RequireRateLimiting(readPolicy);

        app.MapGet(BrandPackRoute, (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            var saveDir = ResolveSaveDir(options);
            if (!IsOptInFeatureEnabled("hub-brain:cloud-brand-studio", saveDir))
            {
                return Results.Json(new
                {
                    enabled = false,
                    serverName = string.Empty,
                    tagline = new { en = string.Empty, vi = string.Empty },
                    assets = Array.Empty<object>(),
                });
            }

            var brand = TryLoadBrandPack(saveDir);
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

        var hubStatePath = Path.Combine(saveDir, HubFolderLimits.StateFileName);
        var policy = BridgeRuntimeFeaturePolicy.EvaluatePersistedPolicy(
            hubStatePath,
            DateTimeOffset.UtcNow,
            HostMachineIdentity.MachineId,
            HostMachineIdentity.LegacyMachineId);
        return policy.IsVerified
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

    private static JsonElement? TryLoadMapOverride(string saveDir, int mapId, string season)
    {
        var safeSeason = new string(season.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        var folder = Path.Combine(saveDir, "map-studio");
        string[] candidates =
        [
            Path.Combine(folder, $"map-override-{safeSeason}-{mapId}.json"),
            Path.Combine(folder, $"map-override-{mapId}.json"),
            Path.Combine(folder, "map-override.json"),
        ];

        foreach (var path in candidates)
        {
            if (!TryReadJsonPayload(path, SignedStudioDomains.MapOverridePrefix, out var root))
            {
                continue;
            }

            if (root.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (root.TryGetProperty("domain", out var domainEl)
                && !string.Equals(domainEl.GetString(), SignedStudioDomains.MapOverrideDomain, StringComparison.Ordinal))
            {
                continue;
            }

            if (!root.TryGetProperty("mapId", out var mapIdEl)
                || !mapIdEl.TryGetInt32(out var payloadMapId)
                || payloadMapId != mapId)
            {
                continue;
            }

            if (root.TryGetProperty("seasonCode", out var seasonEl)
                && seasonEl.ValueKind == JsonValueKind.String
                && !string.Equals(seasonEl.GetString(), season, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return root.Clone();
        }

        return null;
    }

    private static (string ServerName, object Tagline, List<object> Assets)? TryLoadBrandPack(string saveDir)
    {
        var path = Path.Combine(saveDir, "hub-brain", "brand-pack.json");
        if (!TryReadJsonPayload(path, SignedStudioDomains.BrandPackPrefix, out var root)
            || root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var serverName = root.TryGetProperty("serverName", out var sn) && sn.ValueKind == JsonValueKind.String
            ? sn.GetString() ?? string.Empty
            : string.Empty;

        var en = string.Empty;
        var vi = string.Empty;
        if (root.TryGetProperty("tagline", out var tl) && tl.ValueKind == JsonValueKind.Object)
        {
            if (tl.TryGetProperty("en", out var enEl) && enEl.ValueKind == JsonValueKind.String)
            {
                en = enEl.GetString() ?? string.Empty;
            }

            if (tl.TryGetProperty("vi", out var viEl) && viEl.ValueKind == JsonValueKind.String)
            {
                vi = viEl.GetString() ?? string.Empty;
            }
        }

        var assets = new List<object>();
        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in assetsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var slot = item.TryGetProperty("slot", out var slotEl) && slotEl.ValueKind == JsonValueKind.String ? slotEl.GetString() : null;
                var url = item.TryGetProperty("url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String ? urlEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(slot) || string.IsNullOrWhiteSpace(url) || !url.StartsWith(BrandCdnPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                var sha256 = item.TryGetProperty("sha256", out var shaEl) && shaEl.ValueKind == JsonValueKind.String ? shaEl.GetString() ?? string.Empty : string.Empty;
                assets.Add(new { slot, url, sha256 });
            }
        }

        return (serverName, new { en, vi }, assets);
    }

    private static bool TryReadJsonPayload(string path, string envelopePrefix, out JsonElement root)
    {
        root = default;
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaximumFileBytes)
            {
                return false;
            }

            var text = File.ReadAllText(path);
            if (text.StartsWith(envelopePrefix, StringComparison.Ordinal))
            {
                text = text[envelopePrefix.Length..];
                var sigIndex = text.IndexOf("\n---SIG---", StringComparison.Ordinal);
                if (sigIndex >= 0)
                {
                    text = text[..sigIndex];
                }
            }

            using var doc = JsonDocument.Parse(text);
            root = doc.RootElement.Clone();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }
}
