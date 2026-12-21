// <copyright file="BaseAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Abstract foundation for attribute nodes associated with an <see cref="AttributeDefinition"/>.
/// </summary>
public abstract class BaseAttribute : IAttribute
{
    private readonly AggregateType _aggregationRole;
    private AttributeDefinition _boundDefinition;

    /// <summary>
    /// Initializes a new instance of the <see cref="BaseAttribute"/> class.
    /// </summary>
    /// <param name="definition">The metadata definition identifying this attribute.</param>
    /// <param name="aggregateType">The aggregation role when attached to another attribute.</param>
    protected BaseAttribute(AttributeDefinition definition, AggregateType aggregateType)
    {
        this._boundDefinition = definition;
        this._aggregationRole = aggregateType;
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged;

    /// <inheritdoc />
    public virtual AttributeDefinition Definition
    {
        get => this._boundDefinition;
        protected set => this._boundDefinition = value;
    }

    /// <inheritdoc />
    public abstract float Value { get; }

    /// <inheritdoc />
    public AggregateType AggregateType => this._aggregationRole;

    /// <inheritdoc />
    public override string ToString()
    {
        return DiagnosticFormatter.FormatNamedAttribute(this.Definition?.Designation, this.Value);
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
