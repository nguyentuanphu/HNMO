// <copyright file="ConstantElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Represents an immutable numeric element that never raises change notifications.
/// </summary>
public class ConstantElement : IElement
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ConstantElement"/> class.
    /// </summary>
    /// <param name="value">The constant numeric value.</param>
    /// <param name="aggregateType">The aggregation role of this element.</param>
    public ConstantElement(float value, AggregateType aggregateType = AggregateType.AddRaw)
    {
        this.Value = value;
        this.AggregateType = aggregateType;
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public float Value { get; }

    /// <inheritdoc />
    public AggregateType AggregateType { get; }

    /// <inheritdoc />
    public override string ToString() => $"{this.Value} ({this.AggregateType})";
}
