// <copyright file="FeatureGateCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.ObjectModel;
using HNMO.Security.Core;

/// <summary>
/// Canonical catalog of Hub commercial feature groups, sub-features, aliases, AdminPanel routes,
/// and administrative operations used for Layer 1 &amp; Layer 2 feature-gate enforcement.
/// </summary>
public static class FeatureGateCatalog
{
    /// <summary>All 7 canonical top-level Hub feature group identifiers.</summary>
    public static IReadOnlyList<string> AllGroupIds { get; } =
    [
        "payments-vip",
        "ultimate-autoplay",
        "studio-content",
        "scale-bots",
        "enterprise-security",
        "whitelabel-classic",
        "directory",
    ];

    /// <summary>Player-protection feature identifiers that stay enabled regardless of licence/policy state (unless killed by Hub policy).</summary>
    public static IReadOnlyList<string> AlwaysOnPlayerProtectionFeatureIds => FeaturePolicyClaims.AlwaysOnPlayerProtectionFeatureIds;

    /// <summary>Single list of sold add-on feature identifiers requiring a valid signed Hub entitlement.</summary>
    public static IReadOnlyList<string> PaidAddOnFeatureIds => FeaturePolicyClaims.PaidAddOnFeatureIds;

    /// <summary>Returns whether <paramref name="featureId"/> (canonicalized with aliases) is always-on player protection.</summary>
    /// <param name="featureId">Feature identifier or alias.</param>
    /// <returns><see langword="true"/> when always-on player protection; otherwise <see langword="false"/>.</returns>
    public static bool IsAlwaysOnPlayerProtectionFeature(string? featureId)
        => FeaturePolicyClaims.IsAlwaysOnPlayerProtectionFeature(NormalizeFeatureId(featureId));

    /// <summary>Returns whether <paramref name="featureId"/> (canonicalized with aliases) is a sold add-on requiring a signed entitlement.</summary>
    /// <param name="featureId">Feature identifier or alias.</param>
    /// <returns><see langword="true"/> when sold add-on; otherwise <see langword="false"/>.</returns>
    public static bool IsPaidAddOnFeature(string? featureId)
        => FeaturePolicyClaims.IsPaidAddOnFeature(NormalizeFeatureId(featureId));

    /// <summary>Canonical sub-feature identifiers indexed by top-level Hub group identifier.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> SubFeaturesByGroup { get; } =
        new ReadOnlyDictionary<string, IReadOnlyList<string>>(
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                ["payments-vip"] =
                [
                    "payments-vip:bank-topups",
                    "payments-vip:topup-milestones",
                    "payments-vip:stripe",
                    "payments-vip:test-topup",
                    "payments-vip:vip",
                    "payments-vip:cashshop",
                    "payments-vip:market",
                    "payments-vip:escrow",
                    "payments-vip:lucky-number",
                ],
                ["ultimate-autoplay"] =
                [
                    "ultimate-autoplay:plug-in",
                    "ultimate-autoplay:sparkle-guide",
                    "ultimate-autoplay:extras-town",
                    "ultimate-autoplay:mana-sd",
                    "ultimate-autoplay:jewel-deposit",
                    "ultimate-autoplay:target-priority",
                    "ultimate-autoplay:patrol",
                    "ultimate-autoplay:survival",
                    "ultimate-autoplay:boss-focus",
                    "ultimate-autoplay:presets-stats",
                    "ultimate-autoplay:offlevel",
                    "ultimate-autoplay:live-view",
                ],
                ["studio-content"] =
                [
                    "studio-content:world-editor",
                    "studio-content:map-editor",
                    "studio-content:terrain-editor",
                    "studio-content:item-defs",
                    "studio-content:mounts",
                    "studio-content:custom-ranks",
                    "studio-content:vault-chaos",
                    "studio-content:npcs",
                    "studio-content:rules-balance",
                    "studio-content:arena",
                    "studio-content:import-server",
                ],
                ["scale-bots"] =
                [
                    "scale-bots:ai-bots",
                    "scale-bots:test-bots",
                ],
                ["enterprise-security"] =
                [
                    "enterprise-security:anti-cheat",
                    "enterprise-security:duplicate-freeze",
                    "enterprise-security:item-trace",
                    "enterprise-security:account-safety",
                    "enterprise-security:banned-words",
                    "enterprise-security:connection-limits",
                    "enterprise-security:shield",
                    "enterprise-security:rbac-audit",
                    "enterprise-security:multi-world",
                ],
                ["whitelabel-classic"] =
                [
                    "whitelabel-classic:classic",
                    "whitelabel-classic:whitelabel-client",
                    "whitelabel-classic:auto-tunnel",
                ],
                ["directory"] =
                [
                    "directory:listing",
                    "directory:join-links",
                ],
            });

    /// <summary>Flattened list of all 48 canonical sub-feature identifiers across all 7 Hub groups.</summary>
    public static IReadOnlyList<string> AllSubFeatureIds { get; } =
        SubFeaturesByGroup.Values.SelectMany(items => items).ToList().AsReadOnly();

    /// <summary>All canonical Hub feature identifiers (7 group IDs plus all 48 sub-feature IDs).</summary>
    public static IReadOnlyList<string> AllCanonicalFeatureIds { get; } =
        AllGroupIds.Concat(AllSubFeatureIds).ToList().AsReadOnly();

    /// <summary>Alias mapping from legacy or alternate feature identifiers to canonical identifiers.</summary>
    public static IReadOnlyDictionary<string, string> Aliases { get; } =
        new ReadOnlyDictionary<string, string>(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ultimate-autoplay:boss-alerts"] = "ultimate-autoplay:boss-focus",
            });

    private static readonly HashSet<string> CanonicalSubFeatureSet =
        new(AllSubFeatureIds, StringComparer.Ordinal);

    private static readonly HashSet<string> CanonicalFeatureSet =
        new(AllCanonicalFeatureIds, StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, string> ExactRouteFeatures =
        new ReadOnlyDictionary<string, string>(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["bank-topups"] = "payments-vip:bank-topups",
                ["topup-milestones"] = "payments-vip:topup-milestones",
                ["stripe"] = "payments-vip:stripe",
                ["vip"] = "payments-vip:vip",
                ["cash-shop-catalog"] = "payments-vip:cashshop",
                ["market"] = "payments-vip:market",
                ["escrow-contracts"] = "payments-vip:escrow",
                ["lucky-number"] = "payments-vip:lucky-number",

                ["ultimate-autoplay"] = "ultimate-autoplay:plug-in",

                ["world-editor"] = "studio-content:world-editor",
                ["map-editor"] = "studio-content:map-editor",
                ["terrain-editor"] = "studio-content:terrain-editor",
                ["item-definitions"] = "studio-content:item-defs",
                ["mounts"] = "studio-content:mounts",
                ["custom-ranks"] = "studio-content:custom-ranks",
                ["vault-chaos-rewards"] = "studio-content:vault-chaos",
                ["merchants"] = "studio-content:npcs",
                ["buffer-npc"] = "studio-content:npcs",
                ["teleport-npc"] = "studio-content:npcs",
                ["difficulty"] = "studio-content:rules-balance",
                ["rate-tuning"] = "studio-content:rules-balance",
                ["gameplay-rules"] = "studio-content:rules-balance",
                ["catchup"] = "studio-content:rules-balance",
                ["resets-relife"] = "studio-content:rules-balance",
                ["stat-reset"] = "studio-content:rules-balance",
                ["party-options"] = "studio-content:rules-balance",
                ["qol-settings"] = "studio-content:rules-balance",
                ["rankings-settings"] = "studio-content:rules-balance",
                ["marriage"] = "studio-content:rules-balance",
                ["edit-item-drops"] = "studio-content:rules-balance",
                ["fixed-options"] = "studio-content:rules-balance",
                ["talismans"] = "studio-content:rules-balance",
                ["leftovers"] = "studio-content:rules-balance",
                ["jewel-bank"] = "studio-content:rules-balance",
                ["season-plan"] = "studio-content:rules-balance",
                ["monster-strength"] = "studio-content:rules-balance",
                ["arena"] = "studio-content:arena",
                ["cross-host-arena"] = "crossHostArena",
                ["import-server"] = "studio-content:import-server",

                ["bots"] = "scale-bots:ai-bots",
                ["test-tools"] = "scale-bots:test-bots",

                ["anti-cheat"] = "enterprise-security:anti-cheat",
                ["duplicate-items"] = "enterprise-security:duplicate-freeze",
                ["item-trace"] = "enterprise-security:item-trace",
                ["account-safety"] = "enterprise-security:account-safety",
                ["banned-words"] = "enterprise-security:banned-words",
                ["connection-limits"] = "enterprise-security:connection-limits",
                ["login-limits"] = "enterprise-security:connection-limits",
                ["team"] = "enterprise-security:rbac-audit",
                ["users"] = "enterprise-security:rbac-audit",
                ["api-keys"] = "enterprise-security:rbac-audit",
                ["audit"] = "enterprise-security:rbac-audit",
                ["worlds"] = "enterprise-security:multi-world",
                ["brand"] = "whitelabel-classic:whitelabel-client",
            });

    private static readonly IReadOnlyDictionary<string, string> ExactGroupKillRoutes =
        new ReadOnlyDictionary<string, string>(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                // Autoplay page also exposes Classic MU Helper (Z), so only gate it when the whole group is explicitly killed/paused.
                ["autoplay"] = "ultimate-autoplay",
            });

    private static readonly HashSet<string> AlwaysAllowedRoutes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            string.Empty,
            "host",
            "server-plan",
            "licence",
            "account/security",
            "login",
            "access-denied",
            "error",
            "not-found",
        };

    private static readonly IReadOnlyDictionary<string, string> ExactOperationFeatures =
        new ReadOnlyDictionary<string, string>(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["cashshop_grant"] = "payments-vip:cashshop",
                ["vip_grant"] = "payments-vip:vip",
                ["vip_remove"] = "payments-vip:vip",
                ["jewelbank.import"] = "studio-content:rules-balance",
                ["merchant_shop_save"] = "studio-content:npcs",
                ["world_upsert"] = "enterprise-security:multi-world",
                ["world_toggle_run"] = "enterprise-security:multi-world",
                ["world_create_template"] = "enterprise-security:multi-world",
                ["world_transfer_character"] = "enterprise-security:multi-world",
            });

    /// <summary>Mappings from AdminPanel navigation route stems to canonical Hub feature identifiers.</summary>
    public static IReadOnlyDictionary<string, string> RouteFeatureIds => ExactRouteFeatures;

    /// <summary>Mappings from audited operation names to canonical Hub feature identifiers.</summary>
    public static IReadOnlyDictionary<string, string> OperationFeatureIds => ExactOperationFeatures;

    /// <summary>Normalizes and canonicalizes a feature identifier (including aliases such as <c>ultimate-autoplay:boss-alerts</c>).</summary>
    /// <param name="featureId">Raw feature identifier.</param>
    /// <returns>Canonical normalized identifier, or <c>null</c> if invalid.</returns>
    public static string? NormalizeFeatureId(string? featureId)
    {
        var normalized = SecurityLicenseParser.NormalizeFeatureId(featureId);
        if (normalized is null)
        {
            return null;
        }

        return Aliases.TryGetValue(normalized, out var canonical) ? canonical : normalized;
    }

    /// <summary>Returns whether <paramref name="featureId"/> resolves to one of the 48 canonical sub-feature identifiers.</summary>
    /// <param name="featureId">Feature identifier or alias.</param>
    /// <returns><c>true</c> if it resolves to a catalog sub-feature; otherwise <c>false</c>.</returns>
    public static bool IsCanonicalSubFeatureId(string? featureId)
        => NormalizeFeatureId(featureId) is { } canonical && CanonicalSubFeatureSet.Contains(canonical);

    /// <summary>Returns whether <paramref name="featureId"/> resolves to a canonical group or sub-feature identifier.</summary>
    /// <param name="featureId">Feature identifier or alias.</param>
    /// <returns><c>true</c> if it resolves to a canonical catalog identifier; otherwise <c>false</c>.</returns>
    public static bool IsCanonicalFeatureId(string? featureId)
        => NormalizeFeatureId(featureId) is { } canonical && CanonicalFeatureSet.Contains(canonical);

    /// <summary>Extracts the canonical top-level group identifier for a group or sub-feature identifier.</summary>
    /// <param name="featureId">Feature identifier or alias.</param>
    /// <param name="groupId">The resolved group identifier when found.</param>
    /// <returns><c>true</c> when a group prefix exists; otherwise <c>false</c>.</returns>
    public static bool TryGetGroupId(string? featureId, out string groupId)
    {
        var canonical = NormalizeFeatureId(featureId);
        if (canonical is null)
        {
            groupId = string.Empty;
            return false;
        }

        var separator = canonical.IndexOf(':');
        groupId = separator > 0 ? canonical[..separator] : canonical;
        return groupId.Length > 0;
    }

    /// <summary>Normalizes an AdminPanel route or relative URL into a clean lowercase path without query or fragment.</summary>
    /// <param name="routeOrUrl">Raw route or URL.</param>
    /// <returns>Normalized route string (empty string for root dashboard).</returns>
    public static string NormalizeRoute(string? routeOrUrl)
    {
        if (string.IsNullOrWhiteSpace(routeOrUrl))
        {
            return string.Empty;
        }

        var path = routeOrUrl.Trim();
        var cut = path.IndexOfAny(['?', '#']);
        if (cut >= 0)
        {
            path = path[..cut];
        }

        return path.Trim('/').ToLowerInvariant();
    }

    /// <summary>
    /// Looks up the Hub feature identifier governing <paramref name="routeOrUrl"/>.
    /// Returns <see langword="false"/> for always-accessible recovery/login/plan/host routes.
    /// </summary>
    /// <param name="routeOrUrl">Route or URL.</param>
    /// <param name="featureId">Resolved canonical Hub feature identifier.</param>
    /// <returns><c>true</c> when the route is gated by a Hub feature; otherwise <c>false</c>.</returns>
    public static bool TryGetFeatureIdForRoute(string? routeOrUrl, out string featureId)
        => TryGetFeatureIdForRoute(routeOrUrl, out featureId, out _);

    /// <summary>
    /// Looks up the Hub feature identifier governing <paramref name="routeOrUrl"/> and whether gating requires explicit group kill/pause.
    /// </summary>
    /// <param name="routeOrUrl">Route or URL.</param>
    /// <param name="featureId">Resolved canonical Hub feature identifier.</param>
    /// <param name="requiresExplicitGroupDisable">
    /// <c>true</c> for shared configuration pages (such as <c>/autoplay</c>) that also manage non-gated base features
    /// and should only close when the parent group itself is explicitly disabled.
    /// </param>
    /// <returns><c>true</c> when the route has a feature mapping; otherwise <c>false</c>.</returns>
    public static bool TryGetFeatureIdForRoute(string? routeOrUrl, out string featureId, out bool requiresExplicitGroupDisable)
    {
        var route = NormalizeRoute(routeOrUrl);
        requiresExplicitGroupDisable = false;
        if (AlwaysAllowedRoutes.Contains(route))
        {
            featureId = string.Empty;
            return false;
        }

        if (ExactRouteFeatures.TryGetValue(route, out featureId!))
        {
            return true;
        }

        if (ExactGroupKillRoutes.TryGetValue(route, out featureId!))
        {
            requiresExplicitGroupDisable = true;
            return true;
        }

        if (route.StartsWith("world-editor/", StringComparison.Ordinal))
        {
            featureId = "studio-content:world-editor";
            return true;
        }

        if (route.StartsWith("merchants/", StringComparison.Ordinal))
        {
            featureId = "studio-content:npcs";
            return true;
        }

        if (route.StartsWith("accounts/", StringComparison.Ordinal)
            && route.EndsWith("/cash-shop", StringComparison.Ordinal))
        {
            featureId = "payments-vip:cashshop";
            return true;
        }

        featureId = string.Empty;
        return false;
    }

    /// <summary>Looks up the Hub feature identifier governing an administrative operation.</summary>
    /// <param name="operation">Operation identifier passed to <c>AdminOperationExecutor</c>.</param>
    /// <param name="featureId">Resolved canonical Hub feature identifier.</param>
    /// <returns><c>true</c> when the operation is gated by a Hub feature; otherwise <c>false</c>.</returns>
    public static bool TryGetFeatureIdForOperation(string? operation, out string featureId)
    {
        if (string.IsNullOrWhiteSpace(operation))
        {
            featureId = string.Empty;
            return false;
        }

        return ExactOperationFeatures.TryGetValue(operation.Trim(), out featureId!);
    }
}
