// <copyright file="ItemBasePowerUpDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

using HNMO.AttributeSystem;

/// <summary>
/// A base power-up of an item.
/// </summary>
[Cloneable]
public partial class ItemBasePowerUpDefinition
{
    private float _baseValue;
    private AggregateType _aggregateType;
    private ConstantElement? _cachedElement;

    /// <summary>Gets or sets the target attribute.</summary>
    public virtual AttributeDefinition? TargetAttribute { get; set; }

    /// <summary>Gets or sets the table with the bonus per level.</summary>
    public virtual ItemLevelBonusTable? BonusPerLevelTable { get; set; }

    /// <summary>Gets or sets the base value.</summary>
    public float BaseValue
    {
        get => this._baseValue;
        set
        {
            this._baseValue = value;
            this._cachedElement = null;
        }
    }

    /// <summary>Gets or sets the aggregate type.</summary>
    public AggregateType AggregateType
    {
        get => this._aggregateType;
        set
        {
            this._aggregateType = value;
            this._cachedElement = null;
        }
    }

    /// <summary>Gets the base value as an element, scaled by a factor.</summary>
    /// <param name="durabilityFactor">The factor. With 1, the element is cached.</param>
    /// <returns>The element.</returns>
    public ConstantElement GetBaseValueElement(float durabilityFactor = 1)
    {
        return durabilityFactor == 1
            ? this._cachedElement ??= new ConstantElement(this.BaseValue, this.AggregateType)
            : new ConstantElement(this.BaseValue * durabilityFactor, this.AggregateType);
    }

    /// <inheritdoc />
    public override string ToString() => $"{this.BaseValue} {this.TargetAttribute} {this.AggregateType}";
}
