// <copyright file="ConstValueAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Represents a configured fixed-value attribute that never emits change notifications.
/// </summary>
public class ConstValueAttribute : IAttribute
{
    private AttributeDefinition _boundDefinition = null!;
    private float _fixedScalar;
    private AggregateType _aggregationRole;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConstValueAttribute"/> class.
    /// </summary>
    /// <param name="value">The fixed numeric value.</param>
    /// <param name="definition">The attribute definition.</param>
    /// <param name="aggregateType">The aggregation role.</param>
    public ConstValueAttribute(float value, AttributeDefinition definition, AggregateType aggregateType = AggregateType.AddRaw)
    {
        this._fixedScalar = value;
        this._boundDefinition = definition;
        this._aggregationRole = aggregateType;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ConstValueAttribute"/> class for ORM materialization.
    /// </summary>
    protected ConstValueAttribute()
    {
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged
    {
        add => _ = value;
        remove => _ = value;
    }

    /// <inheritdoc />
    public AttributeDefinition Definition
    {
        get => this._boundDefinition;
        protected set => this._boundDefinition = value;
    }

    /// <inheritdoc />
    public float Value
    {
        get => this._fixedScalar;
        protected set => this._fixedScalar = value;
    }

    /// <inheritdoc />
    public AggregateType AggregateType
    {
        get => this._aggregationRole;
        protected set => this._aggregationRole = value;
    }

    /// <inheritdoc />
    public override string ToString()
    {
        string? designation = this._boundDefinition.Designation;
        return DiagnosticFormatter.FormatConstAttribute(designation, this._fixedScalar, this._aggregationRole);
    }
}
