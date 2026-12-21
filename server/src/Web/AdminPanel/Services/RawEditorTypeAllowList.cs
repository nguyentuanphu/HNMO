// <copyright file="RawEditorTypeAllowList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections.Frozen;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;

/// <summary>
/// Explicit allow-list of types that may be opened in the generic raw editors (<c>edit-config</c> and <c>edit-config-grid</c>).
/// </summary>
/// <remarks>
/// Contains only the 39 explicitly linked types: the 36 unique non-<c>Character</c> types from <c>ConfigNavMenu</c>,
/// plus <see cref="Guild"/> (<c>Guild.razor</c>), <see cref="GameServerDefinition"/>, and <see cref="ChatServerDefinition"/>
/// (<c>ServerItem.razor</c>). Player-owned <see cref="Character"/> and <see cref="Item"/> entities stay scoped to
/// <c>edit-account</c> so K3 gift detection and host authority cannot be bypassed.
/// </remarks>
internal static class RawEditorTypeAllowList
{
    /// <summary>
    /// Gets the exact set of types allowed in the generic raw editors.
    /// </summary>
    internal static IReadOnlySet<Type> AllowedTypes { get; } = new HashSet<Type>
    {
        // Skills & classes (ConfigNavMenu.SkillAndClassEntries)
        typeof(Skill),
        typeof(MasterSkillRoot),
        typeof(MagicEffectDefinition),
        typeof(CharacterClass),

        // Player data (ConfigNavMenu.PlayerDataEntries; Character stays scoped to edit-account for K3 gift checks)
        typeof(LetterBody),
        typeof(GensMember),
        typeof(CashShopStorageItem),
        typeof(CastleSiegeData),
        typeof(CrywolfData),

        // Shops
        typeof(CashShopConfiguration),

        // Events
        typeof(MiniGameDefinition),
        typeof(CastleSiegeConfiguration),

        // Rules
        typeof(GameConfiguration),
        typeof(DuelConfiguration),

        // Items
        typeof(ItemDefinition),
        typeof(ItemOptionDefinition),
        typeof(ItemOptionType),
        typeof(ItemSetGroup),
        typeof(ItemOptionCombinationBonus),
        typeof(ItemLevelBonusTable),
        typeof(ItemStatProfile),
        typeof(ItemPriceDefinition),
        typeof(ItemSlotType),
        typeof(JewelMix),
        typeof(ItemCrafting),
        typeof(DropItemGroup),

        // World
        typeof(GameMapDefinition),
        typeof(MonsterDefinition),
        typeof(WarpInfo),
        typeof(QuestDefinition),

        // System
        typeof(SystemConfiguration),
        typeof(AttributeDefinition),
        typeof(GameClientDefinition),
        typeof(GameServerConfiguration),
        typeof(AttributeRelationship),
        typeof(ConstValueAttribute),

        // Explicitly linked from Guild.razor and ServerItem.razor
        typeof(Guild),
        typeof(GameServerDefinition),
        typeof(ChatServerDefinition),
    }.ToFrozenSet();

    /// <summary>
    /// Determines whether <paramref name="type"/> is explicitly allowed in <c>edit-config</c> and <c>edit-config-grid</c>.
    /// </summary>
    /// <param name="type">The resolved CLR type, or <see langword="null"/> when unknown.</param>
    /// <returns><see langword="true"/> when explicitly allow-listed; otherwise, <see langword="false"/>.</returns>
    internal static bool IsAllowed(Type? type) => type is not null && AllowedTypes.Contains(type);
}
