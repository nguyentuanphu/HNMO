// <copyright file="BaseStatAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Intermediate base class allowing derived stat attributes to hide <see cref="Value"/> with a public setter while keeping <see cref="IElement.Value"/> bound to <see cref="ValueGetter"/>.
/// </summary>
public abstract class BaseStatAttribute : BaseAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BaseStatAttribute"/> class.
    /// </summary>
    /// <param name="definition">The attribute definition.</param>
    /// <param name="aggregateType">The aggregation role of this attribute.</param>
    protected BaseStatAttribute(AttributeDefinition definition, AggregateType aggregateType)
        : base(definition, aggregateType)
    {
    }

    /// <inheritdoc />
    public override float Value => this.ValueGetter;

    /// <summary>
    /// Gets the raw underlying value returned through <see cref="IAttribute"/> and <see cref="IElement"/> references.
    /// </summary>
    protected abstract float ValueGetter { get; }
}
