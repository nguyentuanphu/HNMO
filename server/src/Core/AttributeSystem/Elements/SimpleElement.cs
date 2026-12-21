// <copyright file="SimpleElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Represents a mutable numeric element with a <c>0.00001f</c> value change deadband.
/// </summary>
public class SimpleElement : IElement
{
    private const float ChangeThreshold = 0.00001f;

    private float _value;
    private AggregateType _aggregateType;

    /// <summary>
    /// Initializes a new instance of the <see cref="SimpleElement"/> class with value <c>0</c> and <see cref="AggregateType.AddRaw"/>.
    /// </summary>
    public SimpleElement()
    {
        this._aggregateType = AggregateType.AddRaw;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SimpleElement"/> class with the specified initial value and aggregation role.
    /// </summary>
    /// <param name="value">The initial value (assigned directly, bypassing the setter deadband).</param>
    /// <param name="aggregateType">The aggregation role.</param>
    public SimpleElement(float value, AggregateType aggregateType = AggregateType.AddRaw)
    {
        this._value = value;
        this._aggregateType = aggregateType;
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged;

    /// <summary>
    /// Gets or sets the element value. Assignments whose float32 distance from the current value is not strictly greater than <c>0.00001f</c> (including <c>NaN</c>) are ignored.
    /// </summary>
    public virtual float Value
    {
        get => this._value;
        set
        {
            if (Math.Abs(this._value - value) > ChangeThreshold)
            {
                this._value = value;
                this.RaiseValueChanged();
            }
        }
    }

    /// <summary>
    /// Gets or sets the aggregation role of this element, raising <see cref="ValueChanged"/> when it changes.
    /// </summary>
    public AggregateType AggregateType
    {
        get => this._aggregateType;
        set
        {
            if (this._aggregateType != value)
            {
                this._aggregateType = value;
                this.RaiseValueChanged();
            }
        }
    }

    /// <inheritdoc />
    public override string ToString() => $"{this.Value} ({this.AggregateType})";

    /// <summary>
    /// Raises the <see cref="ValueChanged"/> event.
    /// </summary>
    protected void RaiseValueChanged() => this.ValueChanged?.Invoke(this, EventArgs.Empty);
}
