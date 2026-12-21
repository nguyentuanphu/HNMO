// <copyright file="AttributeRelationship.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Declarative specification of a directed formula linking an input attribute and operand to a target attribute.
/// </summary>
public class AttributeRelationship
{
    private AttributeDefinition? _targetDef;
    private AttributeDefinition? _inputDef;
    private AttributeDefinition? _operandDef;
    private InputOperator _operatorKind;
    private float _literalOperand;
    private AggregateType _targetRole;

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeRelationship"/> class.
    /// </summary>
    public AttributeRelationship()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeRelationship"/> class with a literal float operand.
    /// </summary>
    /// <param name="targetAttribute">The destination attribute receiving the result.</param>
    /// <param name="inputOperand">The constant scalar operand.</param>
    /// <param name="inputAttribute">The source input attribute.</param>
    /// <param name="inputOperator">The binary formula operator.</param>
    /// <param name="aggregateType">The aggregation role on the destination attribute.</param>
    public AttributeRelationship(
        AttributeDefinition targetAttribute,
        float inputOperand,
        AttributeDefinition inputAttribute,
        InputOperator inputOperator = InputOperator.Multiply,
        AggregateType aggregateType = AggregateType.AddRaw)
    {
        this.InitializeFields(targetAttribute, inputAttribute, null, inputOperand, inputOperator, aggregateType);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeRelationship"/> class with a dynamic operand attribute.
    /// </summary>
    /// <param name="targetAttribute">The destination attribute receiving the result.</param>
    /// <param name="operandAttribute">The attribute supplying the live operand value.</param>
    /// <param name="inputAttribute">The source input attribute.</param>
    /// <param name="inputOperator">The binary formula operator.</param>
    /// <param name="aggregateType">The aggregation role on the destination attribute.</param>
    public AttributeRelationship(
        AttributeDefinition targetAttribute,
        AttributeDefinition operandAttribute,
        AttributeDefinition inputAttribute,
        InputOperator inputOperator = InputOperator.Multiply,
        AggregateType aggregateType = AggregateType.AddRaw)
    {
        this.InitializeFields(targetAttribute, inputAttribute, operandAttribute, 1.0f, inputOperator, aggregateType);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeRelationship"/> class without a bound target attribute.
    /// </summary>
    /// <param name="inputAttribute">The source input attribute.</param>
    /// <param name="inputOperand">The constant scalar operand.</param>
    /// <param name="inputOperator">The binary formula operator.</param>
    /// <param name="aggregateType">The aggregation role when attached externally.</param>
    public AttributeRelationship(
        AttributeDefinition inputAttribute,
        float inputOperand,
        InputOperator inputOperator = InputOperator.Multiply,
        AggregateType aggregateType = AggregateType.AddRaw)
    {
        this.InitializeFields(null, inputAttribute, null, inputOperand, inputOperator, aggregateType);
    }

    /// <summary>
    /// Gets or sets the destination attribute definition.
    /// </summary>
    public virtual AttributeDefinition? TargetAttribute
    {
        get => this._targetDef;
        set => this._targetDef = value;
    }

    /// <summary>
    /// Gets or sets the upstream input attribute definition.
    /// </summary>
    public virtual AttributeDefinition? InputAttribute
    {
        get => this._inputDef;
        set => this._inputDef = value;
    }

    /// <summary>
    /// Gets or sets the optional dynamic operand attribute definition.
    /// </summary>
    public virtual AttributeDefinition? OperandAttribute
    {
        get => this._operandDef;
        set => this._operandDef = value;
    }

    /// <summary>
    /// Gets or sets the binary operator applied between the input and operand.
    /// </summary>
    public InputOperator InputOperator
    {
        get => this._operatorKind;
        set => this._operatorKind = value;
    }

    /// <summary>
    /// Gets or sets the literal scalar operand used when <see cref="OperandAttribute"/> is <c>null</c>.
    /// </summary>
    public float InputOperand
    {
        get => this._literalOperand;
        set => this._literalOperand = value;
    }

    /// <summary>
    /// Gets or sets the aggregation role on the target attribute.
    /// </summary>
    public AggregateType AggregateType
    {
        get => this._targetRole;
        set => this._targetRole = value;
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return DiagnosticFormatter.FormatRelationshipFormula(
            this.TargetAttribute,
            this.InputAttribute,
            this.OperandAttribute,
            this._literalOperand,
            this._operatorKind,
            this._targetRole);
    }

    private void InitializeFields(
        AttributeDefinition? targetDef,
        AttributeDefinition? inputDef,
        AttributeDefinition? operandDef,
        float literalOperand,
        InputOperator operatorKind,
        AggregateType targetRole)
    {
        this._targetDef = targetDef;
        this._inputDef = inputDef;
        this._operandDef = operandDef;
        this._literalOperand = literalOperand;
        this._operatorKind = operatorKind;
        this._targetRole = targetRole;
    }
}
