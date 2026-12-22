// <copyright file="ItemStatTerms.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

using HNMO.AttributeSystem;

/// <summary>
/// The terms of an item stat.
/// </summary>
[Cloneable]
public partial class ItemStatTerms
{
    /// <summary>Gets or sets the attribute.</summary>
    public virtual AttributeDefinition? Attribute { get; set; }

    /// <summary>Gets or sets the state of the <see cref="Table"/>.</summary>
    public ItemStatTermState TableState { get; set; }

    /// <summary>Gets or sets the table.</summary>
    public virtual ItemLevelBonusTable? Table { get; set; }

    /// <summary>Gets or sets the state of the term for excellent items.</summary>
    public ItemStatTermState ExcellentState { get; set; }

    /// <summary>Gets or sets the factor for excellent items.</summary>
    public int ExcellentTimes { get; set; }

    /// <summary>Gets or sets the number to add for excellent items.</summary>
    public int ExcellentAdd { get; set; }

    /// <summary>Gets or sets the divisor of the drop level for excellent items.</summary>
    public int ExcellentDropLevelDivisor { get; set; }

    /// <summary>Gets or sets the state of the term for ancient items.</summary>
    public ItemStatTermState AncientState { get; set; }

    /// <summary>Gets or sets the factor for ancient items.</summary>
    public int AncientTimes { get; set; }

    /// <summary>Gets or sets the number to add for ancient items.</summary>
    public int AncientAdd { get; set; }

    /// <summary>Gets or sets the divisor of the drop level for ancient items.</summary>
    public int AncientDropLevelDivisor { get; set; }

    /// <summary>Gets or sets a value indicating whether the term for ancient items comes after the level bonus.</summary>
    public bool AncientAfterLevelBonus { get; set; }

    /// <summary>Gets or sets the number per level after halving.</summary>
    public int? PerLevelAfterHalving { get; set; }

    /// <inheritdoc />
    public override string ToString() => this.Attribute?.ToString() ?? string.Empty;
}
