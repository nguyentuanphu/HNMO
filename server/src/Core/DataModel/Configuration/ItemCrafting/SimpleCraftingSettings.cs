// <copyright file="SimpleCraftingSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.ItemCrafting;

/// <summary>
/// The settings of a simple crafting.
/// </summary>
[Cloneable]
public partial class SimpleCraftingSettings
{
    /// <summary>Gets or sets the money.</summary>
    public int Money { get; set; }

    /// <summary>Gets or sets the money per percent of the final success.</summary>
    public int MoneyPerFinalSuccessPercentage { get; set; }

    /// <summary>Gets or sets the divisor of the NPC price.</summary>
    public int NpcPriceDivisor { get; set; }

    /// <summary>Gets or sets the success in percent.</summary>
    public byte SuccessPercent { get; set; }

    /// <summary>Gets or sets the maximum success in percent.</summary>
    public byte MaximumSuccessPercent { get; set; }

    /// <summary>Gets or sets a value indicating whether multiple are allowed.</summary>
    public bool MultipleAllowed { get; set; }

    /// <summary>Gets the required items.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemCraftingRequiredItem> RequiredItems { get; protected set; } = null!;

    /// <summary>Gets the result items.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemCraftingResultItem> ResultItems { get; protected set; } = null!;

    /// <summary>Gets or sets the selection of the result items.</summary>
    public ResultItemSelection ResultItemSelect { get; set; }

    /// <summary>Gets or sets the addition to the success for luck, in percent.</summary>
    public int SuccessPercentageAdditionForLuck { get; set; }

    /// <summary>Gets or sets the addition to the success for an excellent item, in percent.</summary>
    public int SuccessPercentageAdditionForExcellentItem { get; set; }

    /// <summary>Gets or sets the addition to the success for an ancient item, in percent.</summary>
    public int SuccessPercentageAdditionForAncientItem { get; set; }

    /// <summary>Gets or sets the addition to the success for a guardian item, in percent.</summary>
    public int SuccessPercentageAdditionForGuardianItem { get; set; }

    /// <summary>Gets or sets the addition to the success for a socket item, in percent.</summary>
    public int SuccessPercentageAdditionForSocketItem { get; set; }

    /// <summary>Gets or sets the chance of the luck option of the result item.</summary>
    public byte ResultItemLuckOptionChance { get; set; }

    /// <summary>Gets or sets the chance of the skill of the result item.</summary>
    public byte ResultItemSkillChance { get; set; }

    /// <summary>Gets or sets the chance of an excellent option of the result item.</summary>
    public byte ResultItemExcellentOptionChance { get; set; }

    /// <summary>Gets or sets the maximum number of excellent options of the result item.</summary>
    public byte ResultItemMaxExcOptionCount { get; set; }

    /// <summary>Gets or sets the weighted table for the result item level.</summary>
    public virtual WeightedValueTable? ResultItemLevelTable { get; set; }

    /// <summary>Gets or sets the weighted table for the result item excellent option count.</summary>
    public virtual WeightedValueTable? ResultItemExcellentOptionCountTable { get; set; }

    /// <summary>Gets or sets the weighted table for the result item socket count.</summary>
    public virtual WeightedValueTable? ResultItemSocketCountTable { get; set; }
}
