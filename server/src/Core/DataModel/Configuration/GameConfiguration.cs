// <copyright file="GameConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;

/// <summary>
/// The configuration of the game.
/// </summary>
[AggregateRoot]
[Cloneable]
public partial class GameConfiguration
{
    /// <summary>Gets or sets the maximum level.</summary>
    public short MaximumLevel { get; set; }

    /// <summary>Gets or sets the maximum master level.</summary>
    public short MaximumMasterLevel { get; set; }

    /// <summary>Gets or sets the experience rate.</summary>
    public float ExperienceRate { get; set; }

    /// <summary>Gets or sets the rate of master experience.</summary>
    public float MasterExperienceRate { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether an overflow of experience is prevented.</summary>
    public bool PreventExperienceOverflow { get; set; }

    /// <summary>Gets or sets the minimum level of monsters for master experience.</summary>
    public byte MinimumMonsterLevelForMasterExperience { get; set; }

    /// <summary>Gets or sets the range of information.</summary>
    public byte InfoRange { get; set; }

    /// <summary>Gets or sets a value indicating whether area skills hit players.</summary>
    public bool AreaSkillHitsPlayer { get; set; }

    /// <summary>Gets or sets the maximum money of an inventory.</summary>
    public int MaximumInventoryMoney { get; set; }

    /// <summary>Gets or sets the maximum money of a vault.</summary>
    public int MaximumVaultMoney { get; set; }

    /// <summary>Gets or sets a value indicating whether money is limited when it is picked up.</summary>
    public bool ClampMoneyOnPickup { get; set; }

    /// <summary>Gets or sets the level difference for drops of excellent items.</summary>
    public byte ExcellentItemDropLevelDelta { get; set; }

    /// <summary>Gets or sets the level bonus for excellent drops.</summary>
    public byte ExcellentDropLevelBonus { get; set; } = 25;

    /// <summary>Gets or sets the level bonus for ancient drops.</summary>
    public byte AncientDropLevelBonus { get; set; } = 30;

    /// <summary>Gets or sets the formula of experience.</summary>
    public string? ExperienceFormula { get; set; }

    /// <summary>Gets or sets the formula of master experience.</summary>
    public string? MasterExperienceFormula { get; set; }

    /// <summary>Gets or sets the interval of recovery.</summary>
    public int RecoveryInterval { get; set; }

    /// <summary>Gets or sets the maximum number of letters.</summary>
    public int MaximumLetters { get; set; }

    /// <summary>Gets or sets the price for sending a letter.</summary>
    public int LetterSendPrice { get; set; }

    /// <summary>Gets or sets the maximum number of characters per account.</summary>
    public byte MaximumCharactersPerAccount { get; set; }

    /// <summary>Gets or sets the regular expression for character names.</summary>
    public string? CharacterNameRegex { get; set; }

    /// <summary>Gets or sets the maximum length of passwords.</summary>
    public int MaximumPasswordLength { get; set; }

    /// <summary>Gets or sets the maximum size of a party.</summary>
    public byte MaximumPartySize { get; set; }

    /// <summary>Gets or sets a value indicating whether money should be dropped.</summary>
    public bool ShouldDropMoney { get; set; }

    /// <summary>Gets or sets the duration of dropped items.</summary>
    public TimeSpan ItemDropDuration { get; set; }

    /// <summary>Gets or sets the duration of dropped money.</summary>
    public TimeSpan MoneyDropDuration { get; set; }

    /// <summary>Gets or sets the maximum level of dropped item options.</summary>
    public byte MaximumItemOptionLevelDrop { get; set; }

    /// <summary>Gets or sets the damage per one durability of an item.</summary>
    public double DamagePerOneItemDurability { get; set; }

    /// <summary>Gets or sets the damage per one durability of a pet.</summary>
    public double DamagePerOnePetDurability { get; set; }

    /// <summary>Gets or sets the hits per one durability of an item.</summary>
    public double HitsPerOneItemDurability { get; set; }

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

    /// <summary>Gets the tables of weighted values.</summary>
    [MemberOfAggregate]
    public virtual ICollection<WeightedValueTable> WeightedValueTables { get; protected set; } = null!;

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

    /// <summary>Gets the configurations of the plug-ins.</summary>
    [MemberOfAggregate]
    public virtual ICollection<PlugInConfiguration> PlugInConfigurations { get; protected set; } = null!;

    /// <summary>Gets the definitions of the mini games.</summary>
    [MemberOfAggregate]
    public virtual ICollection<MiniGameDefinition> MiniGameDefinitions { get; protected set; } = null!;

    /// <summary>Gets or sets the configuration of the castle siege.</summary>
    [MemberOfAggregate]
    public virtual CastleSiegeConfiguration? CastleSiegeConfiguration { get; set; }

    /// <summary>Gets or sets the configuration of the cash shop.</summary>
    [MemberOfAggregate]
    public virtual CashShopConfiguration? CashShopConfiguration { get; set; }

    /// <inheritdoc />
    public override string ToString() => typeof(GameConfiguration).GetTypeCaption();
}
