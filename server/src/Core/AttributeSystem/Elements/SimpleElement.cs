// <copyright file="SimpleElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Mutable numeric leaf element guarded by a <c>0.00001f</c> hysteresis deadband.
/// </summary>
public class SimpleElement : IElement
{
    private const float ElementDeadbandFloor = 1e-5f;

    private float _storedScalar;
    private AggregateType _aggregationRole;

    /// <summary>
    /// Initializes a new instance of the <see cref="SimpleElement"/> class with zero value and <see cref="AggregateType.AddRaw"/>.
    /// </summary>
    public SimpleElement()
    {
        this._storedScalar = 0.0f;
        this._aggregationRole = AggregateType.AddRaw;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SimpleElement"/> class bypassing setter deadband checks.
    /// </summary>
    /// <param name="value">The initial scalar value.</param>
    /// <param name="aggregateType">The initial aggregation role.</param>
    public SimpleElement(float value, AggregateType aggregateType = AggregateType.AddRaw)
    {
        this._storedScalar = value;
        this._aggregationRole = aggregateType;
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged;

    /// <summary>
    /// Gets or sets the scalar value, ignoring assignments that do not strictly exceed the <c>0.00001f</c> deadband.
    /// </summary>
    public virtual float Value
    {
        get => this._storedScalar;
        set
        {
            if (ScalarMath.TryUpdateBeyondDeadband(ref this._storedScalar, value, ElementDeadbandFloor))
            {
                this.RaiseValueChanged();
            }
        }
    }

    /// <summary>
    /// Gets or sets the aggregation role, notifying listeners when modified.
    /// </summary>
    public AggregateType AggregateType
    {
        get => this._aggregationRole;
        set
        {
            if (this._aggregationRole == value)
            {
                return;
            }

            this._aggregationRole = value;
            this.RaiseValueChanged();
        }
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return DiagnosticFormatter.FormatElementLabel(this.Value, this.AggregateType);
    }

    /// <summary>
    /// Dispatches <see cref="ValueChanged"/> to any registered subscribers.
    /// </summary>
    protected void RaiseValueChanged()
    {
        EventHandler? subscribers = this.ValueChanged;
        if (subscribers is not null)
        {
            subscribers(this, EventArgs.Empty);
        }
    }
}
