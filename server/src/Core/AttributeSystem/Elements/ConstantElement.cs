// <copyright file="ConstantElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Immutable leaf element carrying a fixed scalar value and aggregation role.
/// </summary>
public class ConstantElement : IElement
{
    private readonly float _immutableScalar;
    private readonly AggregateType _aggregationRole;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConstantElement"/> class.
    /// </summary>
    /// <param name="value">The fixed 32-bit floating-point value.</param>
    /// <param name="aggregateType">The aggregation role.</param>
    public ConstantElement(float value, AggregateType aggregateType = AggregateType.AddRaw)
    {
        this._immutableScalar = value;
        this._aggregationRole = aggregateType;
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged
    {
        add => _ = value;
        remove => _ = value;
    }

    /// <inheritdoc />
    public float Value => this._immutableScalar;

    /// <inheritdoc />
    public AggregateType AggregateType => this._aggregationRole;

    /// <inheritdoc />
    public override string ToString()
    {
        return DiagnosticFormatter.FormatElementLabel(this._immutableScalar, this._aggregationRole);
    }
}
