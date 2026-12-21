// <copyright file="ConstValueAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Represents an attribute with a constant configured value that never raises change events.
/// </summary>
public class ConstValueAttribute : IAttribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ConstValueAttribute"/> class for persistence materialization.
    /// </summary>
    protected ConstValueAttribute()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ConstValueAttribute"/> class.
    /// </summary>
    /// <param name="value">The constant numeric value.</param>
    /// <param name="definition">The attribute definition.</param>
    /// <param name="aggregateType">The aggregation role.</param>
    public ConstValueAttribute(float value, AttributeDefinition definition, AggregateType aggregateType = AggregateType.AddRaw)
    {
        this.Value = value;
        this.Definition = definition;
        this.AggregateType = aggregateType;
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public AttributeDefinition Definition { get; protected set; } = null!;

    /// <inheritdoc />
    public float Value { get; protected set; }

    /// <inheritdoc />
    public AggregateType AggregateType { get; protected set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.Definition.Designation}: {this.Value} ({this.AggregateType})";
}
