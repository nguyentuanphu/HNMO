// <copyright file="StatAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Represents a mutable base stat with a <c>0.01f</c> change deadband.
/// </summary>
/// <remarks>
/// Reading <see cref="Value"/> directly applies <see cref="AttributeDefinition.MaximumValue"/>, whereas reading through <see cref="IElement.Value"/> or <see cref="IAttribute.Value"/> returns the uncapped raw value via <see cref="ValueGetter"/>.
/// </remarks>
public class StatAttribute : BaseStatAttribute
{
    private const float ChangeThreshold = 0.01f;

    private float _statValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="StatAttribute"/> class for persistence materialization.
    /// </summary>
    public StatAttribute()
        : this(null!, 0f)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="StatAttribute"/> class with the specified definition and base value.
    /// </summary>
    /// <param name="definition">The attribute definition.</param>
    /// <param name="baseValue">The initial raw value.</param>
    public StatAttribute(AttributeDefinition definition, float baseValue)
        : base(definition, AggregateType.AddRaw)
    {
        this._statValue = baseValue;
    }

    /// <summary>
    /// Gets the capped stat value, or sets the raw value when its float32 distance from the current raw value strictly exceeds <c>0.01f</c>.
    /// </summary>
    public new virtual float Value
    {
        get
        {
            if (this.Definition?.MaximumValue is { } max)
            {
                return Math.Min(max, this._statValue);
            }

            return this._statValue;
        }

        set
        {
            if (Math.Abs(this._statValue - value) > ChangeThreshold)
            {
                this._statValue = value;
                this.RaiseValueChanged();
            }
        }
    }

    /// <inheritdoc />
    protected override float ValueGetter => this._statValue;
}
