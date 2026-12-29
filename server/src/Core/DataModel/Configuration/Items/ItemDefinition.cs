// <copyright file="ItemDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// The definition of an item.
/// </summary>
[Cloneable]
public partial class ItemDefinition
{
    /// <summary>Gets or sets the number.</summary>
    [Display(AutoGenerateField = true)]
    public short Number { get; set; }

    /// <summary>Gets or sets the slots in which the item can be worn, or <c>null</c> if it cannot be worn.</summary>
    public virtual ItemSlotType? ItemSlot { get; set; }

    /// <summary>Gets or sets the stat profile.</summary>
    public virtual ItemStatProfile? StatProfile { get; set; }

    /// <summary>Gets or sets the excellent bonus.</summary>
    public byte ExcellentBonus { get; set; }

    /// <summary>Gets or sets a value indicating whether being excellent raises the level.</summary>
    public bool ExcellentRaisesLevel { get; set; } = true;

    /// <summary>Gets or sets the width.</summary>
    public byte Width { get; set; }

    /// <summary>Gets or sets the height.</summary>
    public byte Height { get; set; }

    /// <summary>Gets or sets a value indicating whether monsters can drop the item.</summary>
    public bool DropsFromMonsters { get; set; }

    /// <summary>Gets or sets a value indicating whether the item is ammunition.</summary>
    public bool IsAmmunition { get; set; }

    /// <summary>Gets or sets a value indicating whether the item is bound to a character.</summary>
    public bool IsBoundToCharacter { get; set; }

    /// <summary>Gets or sets a value indicating whether the item is a quest item.</summary>
    public bool IsQuestItem { get; set; }

    /// <summary>Gets or sets the storage limit per character.</summary>
    public int StorageLimitPerCharacter { get; set; }

    /// <summary>Gets or sets a value indicating whether the item can be traded.</summary>
    public bool IsTradable { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the item can be dropped.</summary>
    public bool IsDroppable { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the item can be stored.</summary>
    public bool IsStorable { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the item can be sold to an NPC.</summary>
    public bool IsSellableToNpc { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the item can be sold in a personal store.</summary>
    public bool IsPersonalStoreSellable { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the item can be repaired.</summary>
    public bool IsRepairable { get; set; } = true;

    /// <summary>Gets or sets the name. It can have one name per level, separated by semicolons.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets a value indicating whether the item is active.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Gets or sets the version which introduced the item.</summary>
    public GameVersion IntroducedIn { get; set; }

    /// <summary>Gets or sets the drop level.</summary>
    public byte DropLevel { get; set; }

    /// <summary>Gets or sets the maximum drop level, if there is one.</summary>
    public byte? MaximumDropLevel { get; set; }

    /// <summary>Gets or sets the maximum level of the item.</summary>
    public byte MaximumItemLevel { get; set; }

    /// <summary>Gets or sets the durability, or the size of a full stack.</summary>
    public byte Durability { get; set; }

    /// <summary>Gets or sets the group.</summary>
    [Display(AutoGenerateField = true)]
    public byte Group { get; set; }

    /// <summary>Gets or sets the value.</summary>
    public int Value { get; set; }

    /// <summary>Gets or sets the definition of the price.</summary>
    public virtual ItemPriceDefinition? PriceDefinition { get; set; }

    /// <summary>Gets or sets the formula for the experience of a pet, or <c>null</c> if the item is no trainable pet.</summary>
    public string? PetExperienceFormula { get; set; }

    /// <summary>Gets or sets the effect of consuming the item.</summary>
    public virtual MagicEffectDefinition? ConsumeEffect { get; set; }

    /// <summary>Gets or sets the maximum number of sockets.</summary>
    public int MaximumSockets { get; set; }

    /// <summary>Gets or sets the weighted table for the socket count of this item.</summary>
    public virtual WeightedValueTable? SocketCountTable { get; set; }

    /// <summary>Gets or sets the skill of the item.</summary>
    public virtual Skill? Skill { get; set; }

    /// <summary>Gets the qualified classes.</summary>
    public virtual ICollection<CharacterClass> QualifiedCharacters { get; protected set; } = null!;

    /// <summary>Gets the possible sets.</summary>
    public virtual ICollection<ItemSetGroup> PossibleItemSetGroups { get; protected set; } = null!;

    /// <summary>Gets the possible options.</summary>
    public virtual ICollection<ItemOptionDefinition> PossibleItemOptions { get; protected set; } = null!;

    /// <summary>Gets the requirements.</summary>
    [MemberOfAggregate]
    public virtual ICollection<AttributeRequirement> Requirements { get; protected set; } = null!;

    /// <summary>Gets the base power-ups.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemBasePowerUpDefinition> BasePowerUpAttributes { get; protected set; } = null!;

    /// <summary>Gets the drop groups of the item.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemDropItemGroup> DropItems { get; protected set; } = null!;

    /// <summary>Gets the name for a level of the item.</summary>
    /// <param name="itemLevel">The level.</param>
    /// <returns>The name of the level, or the whole name if it has none for this level.</returns>
    public string GetNameForLevel(byte itemLevel)
    {
        var name = this.Name.ToString() ?? string.Empty;
        var names = name.Split(';');
        return itemLevel < names.Length ? names[itemLevel] : name;
    }

    /// <inheritdoc />
    public override string ToString() => $"{this.Name} ({this.Group}, {this.Number}) [{this.Width}x{this.Height}]";
}
