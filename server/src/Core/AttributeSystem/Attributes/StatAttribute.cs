// <copyright file="StatAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Mutable character/account stat attribute with a <c>0.01f</c> hysteresis deadband and asymmetric cap visibility.
/// </summary>
public class StatAttribute : BaseStatAttribute
{
    private const float StatDeadbandFloor = 1e-2f;

    private float _rawBaseScalar;

    /// <summary>
    /// Initializes a new instance of the <see cref="StatAttribute"/> class for ORM materialization.
    /// </summary>
    public StatAttribute()
        : base(null!, AggregateType.AddRaw)
    {
        this._rawBaseScalar = 0.0f;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="StatAttribute"/> class with an initial raw value.
    /// </summary>
    /// <param name="definition">The stat attribute definition.</param>
    /// <param name="baseValue">The initial uncapped value.</param>
    public StatAttribute(AttributeDefinition definition, float baseValue)
        : base(definition, AggregateType.AddRaw)
    {
        this._rawBaseScalar = baseValue;
    }

    /// <summary>
    /// Gets the definition-capped value, or updates the raw value when the change strictly exceeds <c>0.01f</c>.
    /// </summary>
    public new virtual float Value
    {
        get => ScalarMath.ClampByMin(this._rawBaseScalar, this.Definition?.MaximumValue);
        set
        {
            if (ScalarMath.TryUpdateBeyondDeadband(ref this._rawBaseScalar, value, StatDeadbandFloor))
            {
                this.RaiseValueChanged();
            }
        }
    }

    /// <inheritdoc />
    protected override float ValueGetter => this._rawBaseScalar;
}
