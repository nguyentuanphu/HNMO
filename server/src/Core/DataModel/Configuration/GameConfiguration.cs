// <copyright file="GameConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;

/// <summary>
/// The configuration of the game. So far it only has the members whose types are already written.
/// </summary>
[AggregateRoot]
public partial class GameConfiguration
{
    /// <summary>Gets or sets the configuration of duels.</summary>
    [MemberOfAggregate]
    public virtual DuelConfiguration? DuelConfiguration { get; set; }

    /// <summary>Gets the mixes of jewels.</summary>
    [MemberOfAggregate]
    public virtual ICollection<JewelMix> JewelMixes { get; protected set; } = null!;

    /// <summary>Gets the warps.</summary>
    [MemberOfAggregate]
    public virtual ICollection<WarpInfo> WarpList { get; protected set; } = null!;

    /// <summary>Gets the drop groups.</summary>
    [MemberOfAggregate]
    public virtual ICollection<DropItemGroup> DropItemGroups { get; protected set; } = null!;

    /// <summary>Gets the skills.</summary>
    [MemberOfAggregate]
    public virtual ICollection<Skill> Skills { get; protected set; } = null!;

    /// <summary>Gets the character classes.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CharacterClass> CharacterClasses { get; protected set; } = null!;

    /// <summary>Gets the items.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemDefinition> Items { get; protected set; } = null!;

    /// <summary>Gets the tables of level bonuses.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemLevelBonusTable> ItemLevelBonusTables { get; protected set; } = null!;

    /// <summary>Gets the stat profiles of items.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemStatProfile> ItemStatProfiles { get; protected set; } = null!;

    /// <summary>Gets the definitions of item prices.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemPriceDefinition> ItemPriceDefinitions { get; protected set; } = null!;

    /// <summary>Gets the slot types of items.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemSlotType> ItemSlotTypes { get; protected set; } = null!;

    /// <summary>Gets the item options.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemOptionDefinition> ItemOptions { get; protected set; } = null!;

    /// <summary>Gets the types of item options.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemOptionType> ItemOptionTypes { get; protected set; } = null!;

    /// <summary>Gets the sets of items.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemSetGroup> ItemSetGroups { get; protected set; } = null!;

    /// <summary>Gets the bonuses for combinations of item options.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemOptionCombinationBonus> ItemOptionCombinationBonuses { get; protected set; } = null!;

    /// <summary>Gets the maps.</summary>
    [MemberOfAggregate]
    public virtual ICollection<GameMapDefinition> Maps { get; protected set; } = null!;

    /// <summary>Gets the monsters and NPCs.</summary>
    [MemberOfAggregate]
    public virtual ICollection<MonsterDefinition> Monsters { get; protected set; } = null!;

    /// <summary>Gets the attributes.</summary>
    [MemberOfAggregate]
    public virtual ICollection<AttributeDefinition> Attributes { get; protected set; } = null!;

    /// <summary>Gets the magic effects.</summary>
    [MemberOfAggregate]
    public virtual ICollection<MagicEffectDefinition> MagicEffects { get; protected set; } = null!;

    /// <summary>Gets the roots of master skills.</summary>
    [MemberOfAggregate]
    public virtual ICollection<MasterSkillRoot> MasterSkillRoots { get; protected set; } = null!;

    /// <summary>Gets the global combinations of attributes.</summary>
    [MemberOfAggregate]
    public virtual ICollection<AttributeRelationship> GlobalAttributeCombinations { get; protected set; } = null!;

    /// <summary>Gets the global base values of attributes.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ConstValueAttribute> GlobalBaseAttributeValues { get; protected set; } = null!;

    /// <summary>Gets the definitions of the mini games.</summary>
    [MemberOfAggregate]
    public virtual ICollection<MiniGameDefinition> MiniGameDefinitions { get; protected set; } = null!;

    /// <summary>Gets or sets the configuration of the castle siege.</summary>
    [MemberOfAggregate]
    public virtual CastleSiegeConfiguration? CastleSiegeConfiguration { get; set; }

    /// <summary>Gets or sets the configuration of the cash shop.</summary>
    [MemberOfAggregate]
    public virtual CashShopConfiguration? CashShopConfiguration { get; set; }
}
