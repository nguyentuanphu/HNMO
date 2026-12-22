// <copyright file="LevelBonus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

using HNMO.AttributeSystem;
using HNMO.DataModel.Properties;

/// <summary>
/// The additional value at one item level.
/// </summary>
[Cloneable]
public partial class LevelBonus
{
    private float _additionalValue;
    private ConstantElement? _cachedElement;

    /// <summary>
    /// Initializes a new instance of the <see cref="LevelBonus"/> class.
    /// </summary>
    public LevelBonus()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LevelBonus"/> class.
    /// </summary>
    /// <param name="level">The item level.</param>
    /// <param name="constantValue">The additional value.</param>
    public LevelBonus(int level, float constantValue)
    {
        this.Level = level;
        this.AdditionalValue = constantValue;
    }

    /// <summary>Gets or sets the item level.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the additional value.</summary>
    public float AdditionalValue
    {
        get => this._additionalValue;
        set
        {
            this._additionalValue = value;
            this._cachedElement = null;
        }
    }

    /// <summary>Gets the additional value as an element, scaled by a factor.</summary>
    /// <param name="aggregateType">The type of the element. With a factor of 1, it has no effect while an element is cached.</param>
    /// <param name="durabilityFactor">The factor. With 1, the element is cached until <see cref="AdditionalValue"/> is set.</param>
    /// <returns>The element.</returns>
    public IElement GetAdditionalValueElement(AggregateType aggregateType, float durabilityFactor = 1)
    {
        return durabilityFactor == 1
            ? this._cachedElement ??= new ConstantElement(this.AdditionalValue, aggregateType)
            : new ConstantElement(this.AdditionalValue * durabilityFactor, aggregateType);
    }

    /// <inheritdoc />
    public override string ToString() => string.Format(Resources.LevelValueSummary, this.Level, this.AdditionalValue);
}
