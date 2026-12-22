// <copyright file="BaseStatAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Bridges <see cref="BaseAttribute.Value"/> to <see cref="ValueGetter"/> so derived stat types can introduce a mutable <c>Value</c> property.
/// </summary>
public abstract class BaseStatAttribute : BaseAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BaseStatAttribute"/> class.
    /// </summary>
    /// <param name="definition">The metadata definition identifying this stat.</param>
    /// <param name="aggregateType">The aggregation role of this stat.</param>
    protected BaseStatAttribute(AttributeDefinition definition, AggregateType aggregateType)
        : base(definition, aggregateType)
    {
    }

    /// <inheritdoc />
    public override float Value
    {
        get
        {
            float uncappedScalar = this.ValueGetter;
            return uncappedScalar;
        }
    }

    /// <summary>
    /// Gets the uncapped underlying stat scalar exposed via <see cref="IElement"/> and <see cref="IAttribute"/>.
    /// </summary>
    protected abstract float ValueGetter { get; }
}
