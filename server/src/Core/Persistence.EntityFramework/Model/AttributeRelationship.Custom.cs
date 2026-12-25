// <copyright file="AttributeRelationship.Custom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Model;

using HNMO.AttributeSystem;
using Definition = global::HNMO.AttributeSystem.AttributeDefinition;

/// <summary>The constructors without the last arguments, which have a default.</summary>
/// <remarks>A constructor which is called by its arguments needs exactly as many parameters.</remarks>
public partial class AttributeRelationship
{
    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class, which multiplies with a number.</summary>
    /// <param name="targetAttribute">The attribute which gets the result.</param>
    /// <param name="inputOperand">The number.</param>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    public AttributeRelationship(Definition targetAttribute, float inputOperand, Definition inputAttribute)
        : this(targetAttribute, inputOperand, inputAttribute, default(InputOperator), default(AggregateType))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class with a number.</summary>
    /// <param name="targetAttribute">The attribute which gets the result.</param>
    /// <param name="inputOperand">The number.</param>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    /// <param name="inputOperator">The calculation.</param>
    public AttributeRelationship(Definition targetAttribute, float inputOperand, Definition inputAttribute, InputOperator inputOperator)
        : this(targetAttribute, inputOperand, inputAttribute, inputOperator, default(AggregateType))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class, which multiplies two attributes.</summary>
    /// <param name="targetAttribute">The attribute which gets the result.</param>
    /// <param name="operandAttribute">The second attribute.</param>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    public AttributeRelationship(Definition targetAttribute, Definition operandAttribute, Definition inputAttribute)
        : this(targetAttribute, operandAttribute, inputAttribute, default(InputOperator), default(AggregateType))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class with two attributes.</summary>
    /// <param name="targetAttribute">The attribute which gets the result.</param>
    /// <param name="operandAttribute">The second attribute.</param>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    /// <param name="inputOperator">The calculation.</param>
    public AttributeRelationship(Definition targetAttribute, Definition operandAttribute, Definition inputAttribute, InputOperator inputOperator)
        : this(targetAttribute, operandAttribute, inputAttribute, inputOperator, default(AggregateType))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class without a target, which multiplies with a number.</summary>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    /// <param name="inputOperand">The number.</param>
    public AttributeRelationship(Definition inputAttribute, float inputOperand)
        : this(inputAttribute, inputOperand, default(InputOperator), default(AggregateType))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class without a target.</summary>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    /// <param name="inputOperand">The number.</param>
    /// <param name="inputOperator">The calculation.</param>
    public AttributeRelationship(Definition inputAttribute, float inputOperand, InputOperator inputOperator)
        : this(inputAttribute, inputOperand, inputOperator, default(AggregateType))
    {
    }
}
