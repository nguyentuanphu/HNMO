// <copyright file="ConfigNavMenu.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.Layout;

using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.Web.AdminPanel.Properties;
using Microsoft.AspNetCore.Components.Routing;

/// <summary>
/// The generic data-model grid and root configuration editors (Administrators only). All 38 entries live inside the
/// hidden-by-default "Advanced: raw data" menu group, organized under eight area sub-headings.
/// </summary>
public static class ConfigNavMenu
{
    /// <summary>
    /// Gets the eight raw-editor area sub-headings in display order.
    /// </summary>
    internal static IReadOnlyList<(string AreaId, string HeadingEn, string HeadingVi)> RawEditorAreas { get; } =
    [
        ("players", "Players", "Người chơi"),
        ("shops", "Shops", "Cửa hàng"),
        ("events", "Events", "Sự kiện"),
        ("rules", "Rules", "Luật chơi"),
        ("items", "Items", "Vật phẩm"),
        ("skills", "Skills", "Kỹ năng"),
        ("world", "World", "Thế giới"),
        ("system", "System", "Hệ thống"),
    ];
    /// <summary>
    /// Gets the editors of the Skills &amp; classes menu group (skills, master skills, magic effects, classes).
    /// They have no own page yet, so the menu links the generic grid editors (#506 Phase 2 menu order).
    /// </summary>
    internal static IReadOnlyList<NavEntry> SkillAndClassEntries { get; } =
    [
        new(Resources.Skills, Grid<Skill>(), "oi-bolt"),
        GridEntry<MasterSkillRoot>("oi-fork"),
        GridEntry<MagicEffectDefinition>("oi-aperture"),
        new(Resources.CharacterClasses, Grid<CharacterClass>(), "oi-people"),
    ];

    /// <summary>
    /// Gets the editors of the stored player data which has no own page, listed in the Players group.
    /// </summary>
    internal static IReadOnlyList<NavEntry> PlayerDataEntries { get; } =
    [
        GridEntry<Character>("oi-person"),
        GridEntry<LetterBody>("oi-envelope-closed"),
        GridEntry<GensMember>("oi-badge"),
        GridEntry<CashShopStorageItem>("oi-basket"),
        GridEntry<CastleSiegeData>("oi-shield"),
        GridEntry<CrywolfData>("oi-moon"),
    ];

    /// <summary>
    /// Gets the relative link to the generic grid editor of the type.
    /// </summary>
    /// <typeparam name="T">The edited type.</typeparam>
    /// <returns>The link.</returns>
    internal static string Grid<T>() => $"edit-config-grid/{typeof(T).FullName}/";

    /// <summary>
    /// Gets a link to the generic grid editor of the type, with its pluralized caption.
    /// </summary>
    /// <typeparam name="T">The edited type.</typeparam>
    /// <param name="icon">The icon class.</param>
    /// <returns>The link.</returns>
    internal static NavEntry GridEntry<T>(string icon) => new(typeof(T).GetPluralizedTypeCaption(), Grid<T>(), icon);

    /// <summary>
    /// Gets the raw data editors listed in a menu group.
    /// </summary>
    /// <param name="groupId">The id of the menu group (see <see cref="Services.AdminNavCatalog.Groups"/>).</param>
    /// <param name="gameConfigurationId">The id of the game configuration.</param>
    /// <returns>The editors of the group, empty when it has none.</returns>
    internal static IReadOnlyList<NavEntry> EntriesFor(string groupId, Guid gameConfigurationId) => groupId switch
    {
        "players" => PlayerDataEntries,
        "shops" =>
        [
            GridEntry<CashShopConfiguration>("oi-dollar"),
        ],
        "events" =>
        [
            new(Resources.MiniGames, Grid<MiniGameDefinition>(), "oi-timer"),
            GridEntry<CastleSiegeConfiguration>("oi-shield"),
        ],
        "rules" =>
        [
            new(Resources.General, $"edit-config/{typeof(GameConfiguration).FullName}/{gameConfigurationId}/hide-collections", "oi-dial"),
            GridEntry<DuelConfiguration>("oi-target"),
        ],
        "items" =>
        [
            new(Resources.Items, Grid<ItemDefinition>(), "oi-box"),
            GridEntry<ItemOptionDefinition>("oi-tag"),
            GridEntry<ItemOptionType>("oi-tags"),
            GridEntry<ItemSetGroup>("oi-layers"),
            GridEntry<ItemOptionCombinationBonus>("oi-plus"),
            GridEntry<ItemLevelBonusTable>("oi-graph"),
            GridEntry<ItemStatProfile>("oi-spreadsheet"),
            GridEntry<ItemPriceDefinition>("oi-dollar"),
            GridEntry<ItemSlotType>("oi-grid-three-up"),
            new(Resources.JewelMixes, Grid<JewelMix>(), "oi-beaker"),
            GridEntry<ItemCrafting>("oi-wrench"),
            new(Resources.DropItemGroups, Grid<DropItemGroup>(), "oi-random"),
        ],
        "skills" => SkillAndClassEntries,
        "world" =>
        [
            new(Resources.GameMaps, Grid<GameMapDefinition>(), "oi-map"),
            new(Resources.Monsters, Grid<MonsterDefinition>(), "oi-bug"),
            new(Resources.WarpList, Grid<WarpInfo>(), "oi-transfer"),
            GridEntry<QuestDefinition>("oi-book"),
        ],
        "system" =>
        [
            new(Resources.System, $"edit-config/{typeof(SystemConfiguration).FullName}/", "oi-cog"),
            GridEntry<AttributeDefinition>("oi-list-rich"),
            new(Resources.GameClients, Grid<GameClientDefinition>(), "oi-monitor"),
            GridEntry<GameServerConfiguration>("oi-hard-drive"),
            GridEntry<AttributeRelationship>("oi-link-intact"),
            GridEntry<ConstValueAttribute>("oi-pin"),
            new(Resources.FullConfiguration, $"edit-config/{typeof(GameConfiguration).FullName}/", "oi-document", NavLinkMatch.All),
        ],
        _ => [],
    };

    /// <summary>
    /// Gets the menu group which lists the raw data editor of a page, so that its group opens on that page.
    /// </summary>
    /// <param name="path">The normalized relative path of the page.</param>
    /// <param name="groupIds">The ids of the menu groups, in menu order.</param>
    /// <param name="gameConfigurationId">The id of the game configuration.</param>
    /// <returns>The id of the group, or <c>null</c> when no editor matches.</returns>
    internal static string? GroupOf(string path, IEnumerable<string> groupIds, Guid gameConfigurationId)
    {
        if (!path.StartsWith("edit-", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // The editors link the grid (edit-config-grid/{type}/) or the root object (edit-config/{type}/...);
        // an item opened from a grid has the same type in its path.
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var typeName = segments.Length > 1 ? $"/{segments[1]}/" : null;
        var ids = groupIds.ToList();
        foreach (var exact in new[] { true, false })
        {
            foreach (var groupId in ids)
            {
                foreach (var entry in EntriesFor(groupId, gameConfigurationId))
                {
                    var href = entry.Href.TrimEnd('/');
                    var matches = exact
                        ? path.StartsWith(href, StringComparison.OrdinalIgnoreCase)
                        : typeName is not null && entry.Href.Contains(typeName, StringComparison.OrdinalIgnoreCase);
                    if (matches)
                    {
                        return groupId;
                    }
                }
            }
        }

        return null;
    }
}
