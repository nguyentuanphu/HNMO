// <copyright file="RawEditorRecommendations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;

/// <summary>
/// Maps raw data editor model types to safer, purpose-built AdminPanel pages across all four realms.
/// </summary>
internal static class RawEditorRecommendations
{
    private static readonly IReadOnlyDictionary<Type, Recommendation> ByType = new Dictionary<Type, Recommendation>
    {
        // Players
        [typeof(Character)] = new("character-tools", "Character Tools", "Công cụ nhân vật"),
        [typeof(CastleSiegeData)] = new("castle-siege", "Castle Siege Management", "Quản lý Công Thành Chiến"),

        // Shops
        [typeof(CashShopConfiguration)] = new("cash-shop-catalog", "Cash Shop Catalog", "Danh mục Cash Shop"),

        // Events
        [typeof(MiniGameDefinition)] = new("timetable", "Timetable", "Lịch sự kiện"),
        [typeof(CastleSiegeConfiguration)] = new("castle-siege", "Castle Siege Management", "Quản lý Công Thành Chiến"),

        // Rules
        [typeof(GameConfiguration)] = new("servers", "Servers & Rates", "Server & Tỉ lệ"),

        // Skills
        [typeof(Skill)] = new("config-helper", "Skill & Drop Config Helper", "Trợ lý cấu hình Kỹ năng & Tỉ lệ rơi"),

        // Items
        [typeof(ItemDefinition)] = new("item-definitions", "Item Definitions", "Định nghĩa vật phẩm"),
        [typeof(ItemCrafting)] = new("vault-chaos-rewards", "Chaos Machine & Rewards", "Máy Chaos & Thưởng sự kiện"),
        [typeof(SimpleCraftingSettings)] = new("config-helper", "Skill, Drop, Chaos & Monster Helper", "Trợ lý Kỹ năng, Rơi đồ, Chaos & Quái"),
        [typeof(DropItemGroup)] = new("edit-item-drops", "Item Drops", "Tỉ lệ rớt vật phẩm"),

        // World
        [typeof(GameMapDefinition)] = new("map-editor", "Map Spawn Editor", "Chỉnh sửa quái bản đồ"),
        [typeof(MonsterDefinition)] = new("monster-strength", "Monster Strength", "Sức mạnh quái vật"),
        [typeof(MonsterAttribute)] = new("config-helper", "Skill, Drop, Chaos & Monster Helper", "Trợ lý Kỹ năng, Rơi đồ, Chaos & Quái"),

        // System
        [typeof(SystemConfiguration)] = new("host-settings", "Host & Server Settings", "Cài đặt Host & Server"),
        [typeof(GameServerConfiguration)] = new("servers", "Servers & Rates", "Server & Tỉ lệ"),

        // Outside root types reachable from EditConfig links
        [typeof(Guild)] = new("guilds", "Guilds", "Bang hội"),
        [typeof(GameServerDefinition)] = new("servers", "Servers & Rates", "Server & Tỉ lệ"),
        [typeof(ChatServerDefinition)] = new("servers", "Servers & Rates", "Server & Tỉ lệ"),
    };

    /// <summary>
    /// Gets the full audited recommendation map (used by tests and documentation checks).
    /// </summary>
    internal static IReadOnlyDictionary<Type, Recommendation> All => ByType;

    /// <summary>
    /// Resolves the best purpose-built page link for <paramref name="modelType"/> in the active <paramref name="season"/>,
    /// returning <see langword="null"/> when no dedicated page exists or the page is unavailable on this realm/host.
    /// </summary>
    /// <param name="modelType">The model type being edited.</param>
    /// <param name="season">The active panel season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="featureGate">Optional runtime Hub feature gate.</param>
    /// <param name="entityId">Optional entity ID for pages that accept a direct detail URL (e.g. map editor, guild detail).</param>
    /// <returns>The resolved recommendation link, or <see langword="null"/>.</returns>
    internal static RecommendationLink? ForType(
        Type? modelType,
        string season,
        IHubFeatureGate? featureGate = null,
        Guid entityId = default)
    {
        if (modelType is null)
        {
            return null;
        }

        Recommendation? match = null;
        for (var current = modelType; current is not null && current != typeof(object); current = current.BaseType)
        {
            if (ByType.TryGetValue(current, out match))
            {
                break;
            }
        }

        if (match is null)
        {
            return null;
        }

        if (!AdminNavAccess.ExistsHere(match.Route, networkAnalyzerAvailable: false))
        {
            return null;
        }

        if (AdminNavCatalog.FindByRoute(match.Route) is { } entry && !entry.IsShownIn(season))
        {
            return null;
        }

        if (!(featureGate ?? HubFeatureGate.Default).IsRouteAllowed(match.Route))
        {
            return null;
        }

        var href = match.Route switch
        {
            "map-editor" when entityId != Guid.Empty => $"map-editor/{entityId}",
            "guilds" when entityId != Guid.Empty => $"guild/{entityId}",
            _ => match.Route,
        };

        var title = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? match.TitleVi
            : match.TitleEn;

        return new RecommendationLink(href, title);
    }

    internal sealed record Recommendation(string Route, string TitleEn, string TitleVi);

    internal sealed record RecommendationLink(string Href, string LocalizedTitle);
}
