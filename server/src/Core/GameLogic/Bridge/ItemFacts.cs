// <copyright file="ItemFacts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bridge;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;

/// <summary>
/// Shows a stored item to the rules for prices, requirements, durability, power-ups, hands and storages. The values are
/// always the current ones, also after the item has changed into another kind.
/// </summary>
public sealed class ItemFacts : IPricedItem, IPowerUpItem, IRequiringItem, IHandItem, IGridItem
{
    private const int SkillWithoutValue = 66;

    private readonly IItemStatSettings _settings;

    /// <summary>Initializes a new instance of the <see cref="ItemFacts"/> class.</summary>
    /// <param name="item">The item.</param>
    /// <param name="settings">Knows the settings of the kinds of items.</param>
    /// <exception cref="ArgumentException">The item has no definition.</exception>
    public ItemFacts(Item item, IItemStatSettings settings)
    {
        if (item.Definition is null)
        {
            throw new ArgumentException("The item has no definition.", nameof(item));
        }

        this.Item = item;
        this._settings = settings;
    }

    /// <summary>Gets the item.</summary>
    public Item Item { get; }

    /// <summary>Gets the kind of the item.</summary>
    /// <exception cref="InvalidOperationException">The item has lost its definition.</exception>
    public ItemDefinition Definition => this.Item.Definition ?? throw new InvalidOperationException("The item has no definition.");

    /// <inheritdoc />
    public int Level => this.Item.Level;

    /// <inheritdoc />
    public byte Slot => this.Item.ItemSlot;

    /// <inheritdoc cref="IPricedItem.Durability" />
    public double Durability => this.Item.Durability;

    /// <inheritdoc />
    public int BaseDurability => this.Definition.Durability;

    /// <inheritdoc cref="IPricedItem.DropLevel" />
    public int DropLevel => this.Definition.DropLevel;

    /// <inheritdoc />
    public int Value => this.Definition.Value;

    /// <inheritdoc />
    public int Group => this.Definition.Group;

    /// <inheritdoc />
    public int Number => this.Definition.Number;

    /// <inheritdoc cref="IGridItem.Width" />
    public int Width => this.Definition.Width;

    /// <inheritdoc />
    public int Height => this.Definition.Height;

    /// <inheritdoc />
    public bool IsWearable => this.Item.IsWearable();

    /// <inheritdoc />
    public bool HasWearableSlots => this.Definition.ItemSlot is not null;

    /// <inheritdoc />
    public bool IsTrainablePet => this.Definition.IsTrainablePet();

    /// <inheritdoc />
    public bool IsAncient => this.Item.ItemSetGroups.Any(x => x.ItemSetGroup.IsAncient());

    /// <inheritdoc />
    public bool IsExcellent => this.ExcellentOptionCount > 0;

    /// <inheritdoc />
    public bool IsWing => this.Definition.IsWing();

    /// <inheritdoc />
    /// <remarks>Unconfirmed: that <see cref="ItemExtensions.StackLimit"/> knows exactly the kinds which count, and that a limit of 1 counts too.</remarks>
    public bool IsStackable => ItemExtensions.StackLimit?.Invoke(this.Item) is not null;

    /// <inheritdoc cref="IPowerUpItem.IsShield" />
    public bool IsShield => this.Definition.IsShield();

    /// <inheritdoc />
    public bool IsArmorPart => this.Definition.IsArmorPart();

    /// <inheritdoc />
    public bool IsJewelry => this.Definition.IsJewelry();

    /// <inheritdoc />
    public bool IsTransformationRing => this.Definition.IsTransformationRing();

    /// <inheritdoc />
    public bool IsAmmunition => this.Definition.IsAmmunition;

    /// <inheritdoc />
    public bool FitsEitherHand => this.Definition.FitsSlot(x => x == EquipmentSlots.LeftHandSlot) && this.Definition.FitsSlot(x => x == EquipmentSlots.RightHandSlot);

    /// <summary>Gets a value indicating whether the item has a skill which raises its price.</summary>
    /// <remarks>Unconfirmed: that the one skill also has no value for prices without a formula. The vectors only show it for one with a formula.</remarks>
    public bool HasSkill => this.Item.HasSkill && this.Definition.Skill?.Number != SkillWithoutValue;

    /// <inheritdoc />
    public bool HasLuck => this.Count(ItemOptionKind.Luck) > 0;

    /// <inheritdoc />
    public bool HasGuardianOption => this.Count(ItemOptionKind.Guardian) > 0;

    /// <inheritdoc cref="IPricedItem.OptionLevel" />
    public int OptionLevel => this.NormalOption?.Level ?? 0;

    /// <inheritdoc />
    /// <remarks>Unconfirmed: that this option also counts for <see cref="OptionLevel"/>, because it has the same type.</remarks>
    public int HealthRecoveryOptionLevel
        => this.NormalOption is { ItemOption: { } option } link
            && option.LevelDependentOptions.Select(x => x.PowerUpDefinition).Prepend(option.PowerUpDefinition).Any(x => x?.TargetAttribute == Stats.HealthRecoveryMultiplier)
            ? link.Level
            : 0;

    /// <inheritdoc />
    public int OptionCount => this.Count(ItemOptionKind.Option);

    /// <inheritdoc />
    public int WingOptionCount => this.Count(ItemOptionKind.Wing);

    /// <inheritdoc />
    public int ExcellentOptionCount => this.Count(ItemOptionKind.Excellent);

    /// <inheritdoc />
    public int FixedExcellentBonus => this.Definition.ExcellentBonus;

    /// <inheritdoc />
    public BonusProfile BonusProfile => this._settings.Get(this.Definition).Bonuses;

    /// <inheritdoc />
    public ItemPriceRule? PriceDefinition => this.Definition.PriceDefinition is not { } prices ? null : new()
    {
        PricePerLevel = prices.PricePerLevel.DistinctBy(x => x.Level).ToDictionary(x => x.Level, x => x.Price),
        BasePriceFormula = prices.BasePriceFormula,
        Quantity = prices.QuantityScaling,
        Modifiers = prices.Modifiers,
        SellingPriceRounding = prices.SellingPriceRounding,
    };

    /// <inheritdoc />
    public IReadOnlyList<ItemRequirement> Requirements
        => [.. this.Definition.Requirements.Select(x => new ItemRequirement(ItemKinds.GetRequirementKind(x.Attribute), x.MinimumValue, x.MinimumItemLevel ?? 0))];

    /// <inheritdoc />
    public IReadOnlyList<RequirementReduction> RequirementReductions => [.. this.Options.Select(this.GetReduction).OfType<RequirementReduction>()];

    /// <inheritdoc />
    public IReadOnlyList<BasePowerUp> BasePowerUps
        => [.. this.Definition.BasePowerUpAttributes.Where(x => x.TargetAttribute is not null).Select(x => new BasePowerUp(x.TargetAttribute!, x.BaseValue, x.AggregateType)
        {
            LevelBonuses = [.. x.BonusPerLevelTable?.BonusPerLevel.Select(bonus => (bonus.Level, bonus.AdditionalValue)) ?? []],
        })];

    /// <inheritdoc />
    public IReadOnlyList<PowerUpOption> Options => [.. this.Item.ItemOptions.Select(PowerUpConverter.ToPowerUpOption)];

    private ItemOptionLink? NormalOption => this.Item.ItemOptions.FirstOrDefault(x => x.ItemOption.GetKind() == ItemOptionKind.Option);

    private int Count(ItemOptionKind kind) => this.Item.ItemOptions.Count(x => x.ItemOption.GetKind() == kind);

    private RequirementReduction? GetReduction(PowerUpOption option)
    {
        var level = option.FollowsItemLevel ? this.Level : option.Level;
        var ofLevel = option.Levels.FirstOrDefault(x => x.Level == level)?.Effect;
        return ItemKinds.GetReducedRequirement((option.OwnEffect ?? ofLevel)?.Target) is { } kind
            ? new(kind, ofLevel?.Constant, option.OwnEffect?.Constant)
            : null;
    }
}
