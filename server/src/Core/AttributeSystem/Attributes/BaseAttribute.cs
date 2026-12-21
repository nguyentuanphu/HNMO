// <copyright file="BaseAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Base class for attributes bound to an <see cref="AttributeDefinition"/>.
/// </summary>
public abstract class BaseAttribute : IAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BaseAttribute"/> class.
    /// </summary>
    /// <param name="definition">The attribute definition.</param>
    /// <param name="aggregateType">The aggregation role of this attribute.</param>
    protected BaseAttribute(AttributeDefinition definition, AggregateType aggregateType)
    {
        this.Definition = definition;
        this.AggregateType = aggregateType;
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged;

    /// <inheritdoc />
    public virtual AttributeDefinition Definition { get; protected set; }

    /// <inheritdoc />
    public abstract float Value { get; }

    /// <inheritdoc />
    public AggregateType AggregateType { get; }

    /// <inheritdoc />
    public override string ToString() => $"{this.Definition?.Designation}: {this.Value}";

    /// <summary>
    /// Raises the <see cref="ValueChanged"/> event.
    /// </summary>
    protected void RaiseValueChanged() => this.ValueChanged?.Invoke(this, EventArgs.Empty);
}
