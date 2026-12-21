// <copyright file="AttributeRelationship.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Globalization;

namespace HNMO.AttributeSystem;

/// <summary>
/// Describes a directed formula connecting an input attribute and an operand to a target attribute.
/// </summary>
public class AttributeRelationship
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeRelationship"/> class.
    /// </summary>
    public AttributeRelationship()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeRelationship"/> class with a constant operand.
    /// </summary>
    /// <param name="targetAttribute">The attribute receiving the computed contribution.</param>
    /// <param name="inputOperand">The constant operand value.</param>
    /// <param name="inputAttribute">The input attribute feeding the relationship.</param>
    /// <param name="inputOperator">The operator applied between input and operand.</param>
    /// <param name="aggregateType">The aggregation role on the target attribute.</param>
    public AttributeRelationship(
        AttributeDefinition targetAttribute,
        float inputOperand,
        AttributeDefinition inputAttribute,
        InputOperator inputOperator = InputOperator.Multiply,
        AggregateType aggregateType = AggregateType.AddRaw)
    {
        this.TargetAttribute = targetAttribute;
        this.InputOperand = inputOperand;
        this.InputAttribute = inputAttribute;
        this.InputOperator = inputOperator;
        this.AggregateType = aggregateType;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeRelationship"/> class using another attribute as the operand.
    /// </summary>
    /// <param name="targetAttribute">The attribute receiving the computed contribution.</param>
    /// <param name="operandAttribute">The attribute supplying the live operand value.</param>
    /// <param name="inputAttribute">The input attribute feeding the relationship.</param>
    /// <param name="inputOperator">The operator applied between input and operand.</param>
    /// <param name="aggregateType">The aggregation role on the target attribute.</param>
    public AttributeRelationship(
        AttributeDefinition targetAttribute,
        AttributeDefinition operandAttribute,
        AttributeDefinition inputAttribute,
        InputOperator inputOperator = InputOperator.Multiply,
        AggregateType aggregateType = AggregateType.AddRaw)
    {
        this.TargetAttribute = targetAttribute;
        this.OperandAttribute = operandAttribute;
        this.InputAttribute = inputAttribute;
        this.InputOperator = inputOperator;
        this.InputOperand = 1f;
        this.AggregateType = aggregateType;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeRelationship"/> class without an explicit target attribute.
    /// </summary>
    /// <param name="inputAttribute">The input attribute feeding the relationship.</param>
    /// <param name="inputOperand">The constant operand value.</param>
    /// <param name="inputOperator">The operator applied between input and operand.</param>
    /// <param name="aggregateType">The aggregation role when attached to a target.</param>
    public AttributeRelationship(
        AttributeDefinition inputAttribute,
        float inputOperand,
        InputOperator inputOperator = InputOperator.Multiply,
        AggregateType aggregateType = AggregateType.AddRaw)
    {
        this.InputAttribute = inputAttribute;
        this.InputOperand = inputOperand;
        this.InputOperator = inputOperator;
        this.AggregateType = aggregateType;
    }

    /// <summary>
    /// Gets or sets the target attribute definition.
    /// </summary>
    public virtual AttributeDefinition? TargetAttribute { get; set; }

    /// <summary>
    /// Gets or sets the input attribute definition.
    /// </summary>
    public virtual AttributeDefinition? InputAttribute { get; set; }

    /// <summary>
    /// Gets or sets the optional operand attribute definition. When set, it overrides <see cref="InputOperand"/>.
    /// </summary>
    public virtual AttributeDefinition? OperandAttribute { get; set; }

    /// <summary>
    /// Gets or sets the operator combining input and operand values.
    /// </summary>
    public InputOperator InputOperator { get; set; }

    /// <summary>
    /// Gets or sets the constant operand value used when <see cref="OperandAttribute"/> is null.
    /// </summary>
    public float InputOperand { get; set; }

    /// <summary>
    /// Gets or sets how the relationship result aggregates on the target attribute.
    /// </summary>
    public AggregateType AggregateType { get; set; }

    /// <inheritdoc />
    public override string ToString()
    {
        var op = this.InputOperator.AsString();
        var operand = this.OperandAttribute is not null
            ? this.OperandAttribute.ToString()
            : this.InputOperand.ToString(CultureInfo.InvariantCulture);

        if (this.TargetAttribute is null)
        {
            return $"{this.InputAttribute} {op} {operand}";
        }

        var assignment = this.AggregateType == AggregateType.Multiplicate ? "*=" : "+=";
        return this.InputOperator == InputOperator.ExponentiateByAttribute
            ? $"{this.TargetAttribute} {assignment} {operand} {op} {this.InputAttribute}"
            : $"{this.TargetAttribute} {assignment} {this.InputAttribute} {op} {operand}";
    }
}
