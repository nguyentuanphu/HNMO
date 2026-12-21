// <copyright file="RawEditorTypeAllowList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections;
using System.Collections.Frozen;
using System.Reflection;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Explicit allow-list of types that may be opened in the generic raw editors (<c>edit-config</c> and <c>edit-config-grid</c>).
/// </summary>
/// <remarks>
/// Starts from the 39 explicitly linked root types (the 36 unique non-<c>Character</c> types from <c>ConfigNavMenu</c>,
/// plus <see cref="Guild"/> from <c>Guild.razor</c>, <see cref="GameServerDefinition"/>, and <see cref="ChatServerDefinition"/>
/// from <c>ServerItem.razor</c>) and adds only configuration-schema concrete types reachable through their public properties.
/// Never traverses or includes account/player/runtime entities (<see cref="Account"/>, <see cref="Character"/>,
/// <see cref="Item"/>, <see cref="ItemStorage"/>, etc.) or <see cref="PlugInConfiguration"/>.
/// </remarks>
internal static class RawEditorTypeAllowList
{
    private const string EntitiesNamespace = "HNMO.DataModel.Entities";

    private static readonly Assembly DataModelAssembly = typeof(GameConfiguration).Assembly;
    private static readonly Assembly AttributeSystemAssembly = typeof(AttributeDefinition).Assembly;

    /// <summary>
    /// Gets the 39 explicitly linked root types.
    /// </summary>
    internal static IReadOnlySet<Type> RootTypes { get; } = new HashSet<Type>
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
    /// Gets the exact set of types allowed in the generic raw editors (the 39 roots plus reachable configuration-schema types).
    /// </summary>
    internal static IReadOnlySet<Type> AllowedTypes { get; } = BuildAllowedTypes();

    /// <summary>
    /// Determines whether <paramref name="type"/> is explicitly allowed in <c>edit-config</c> and <c>edit-config-grid</c>.
    /// </summary>
    /// <param name="type">The resolved CLR type, or <see langword="null"/> when unknown.</param>
    /// <returns><see langword="true"/> when explicitly allow-listed; otherwise, <see langword="false"/>.</returns>
    internal static bool IsAllowed(Type? type) => type is not null && AllowedTypes.Contains(type);

    private static FrozenSet<Type> BuildAllowedTypes()
    {
        var allowed = new HashSet<Type>(RootTypes);
        var queue = new Queue<Type>(RootTypes);
        var candidateSubtypes = DataModelAssembly.GetExportedTypes()
            .Concat(AttributeSystemAssembly.GetExportedTypes())
            .Where(IsAllowedConfigurationChild)
            .ToArray();

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var property in current.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                var propertyType = UnwrapPropertyType(property.PropertyType);
                if (IsAllowedConfigurationChild(propertyType) && allowed.Add(propertyType))
                {
                    queue.Enqueue(propertyType);
                }
            }

            foreach (var subtype in candidateSubtypes)
            {
                if (subtype != current && current.IsAssignableFrom(subtype) && allowed.Add(subtype))
                {
                    queue.Enqueue(subtype);
                }
            }
        }

        return allowed.ToFrozenSet();
    }

    private static Type UnwrapPropertyType(Type type)
    {
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Nullable<>))
            {
                return type.GetGenericArguments()[0];
            }

            if (typeof(IEnumerable).IsAssignableFrom(type)
                && type != typeof(string)
                && type.GetGenericArguments().Length == 1)
            {
                return type.GetGenericArguments()[0];
            }
        }

        return type;
    }

    private static bool IsAllowedConfigurationChild(Type type)
    {
        if (type.IsAbstract
            || type.IsValueType
            || type.IsArray
            || type.Assembly.IsDynamic
            || type == typeof(string)
            || type == typeof(object)
            || type == typeof(Type)
            || type == typeof(PlugInConfiguration)
            || typeof(PlugInConfiguration).IsAssignableFrom(type)
            || typeof(Account).IsAssignableFrom(type)
            || typeof(Character).IsAssignableFrom(type)
            || typeof(Item).IsAssignableFrom(type)
            || typeof(ItemStorage).IsAssignableFrom(type))
        {
            return false;
        }

        if (type.Assembly != DataModelAssembly && type.Assembly != AttributeSystemAssembly)
        {
            return false;
        }

        if (type.Namespace?.StartsWith(EntitiesNamespace, StringComparison.Ordinal) is true)
        {
            return false;
        }

        return type.IsConfigurationType();
    }
}
