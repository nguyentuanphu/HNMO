// <copyright file="AttributeRelationship.Custom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.BasicModel;

using HNMO.AttributeSystem;
using Definition = global::HNMO.AttributeSystem.AttributeDefinition;

/// <summary>The constructors without the last arguments, which have a default.</summary>
/// <remarks>
/// A constructor which is called by its arguments needs exactly as many parameters.
/// Unconfirmed: the spec has only the name of this hand-written part. The one for <see cref="AttributeDefinition"/> is left out, because no constructor of it has a default.
/// </remarks>
public partial class AttributeRelationship
{
    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class, which multiplies with a number.</summary>
    /// <param name="targetAttribute">The attribute which gets the result.</param>
    /// <param name="inputOperand">The number.</param>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    public AttributeRelationship(Definition targetAttribute, float inputOperand, Definition inputAttribute)
        : base(targetAttribute, inputOperand, inputAttribute)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class with a number.</summary>
    /// <param name="targetAttribute">The attribute which gets the result.</param>
    /// <param name="inputOperand">The number.</param>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    /// <param name="inputOperator">The calculation.</param>
    public AttributeRelationship(Definition targetAttribute, float inputOperand, Definition inputAttribute, InputOperator inputOperator)
        : base(targetAttribute, inputOperand, inputAttribute, inputOperator)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class, which multiplies two attributes.</summary>
    /// <param name="targetAttribute">The attribute which gets the result.</param>
    /// <param name="operandAttribute">The second attribute.</param>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    public AttributeRelationship(Definition targetAttribute, Definition operandAttribute, Definition inputAttribute)
        : base(targetAttribute, operandAttribute, inputAttribute)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class with two attributes.</summary>
    /// <param name="targetAttribute">The attribute which gets the result.</param>
    /// <param name="operandAttribute">The second attribute.</param>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    /// <param name="inputOperator">The calculation.</param>
    public AttributeRelationship(Definition targetAttribute, Definition operandAttribute, Definition inputAttribute, InputOperator inputOperator)
        : base(targetAttribute, operandAttribute, inputAttribute, inputOperator)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class without a target, which multiplies with a number.</summary>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    /// <param name="inputOperand">The number.</param>
    public AttributeRelationship(Definition inputAttribute, float inputOperand)
        : base(inputAttribute, inputOperand)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AttributeRelationship"/> class without a target.</summary>
    /// <param name="inputAttribute">The attribute whose value is used.</param>
    /// <param name="inputOperand">The number.</param>
    /// <param name="inputOperator">The calculation.</param>
    public AttributeRelationship(Definition inputAttribute, float inputOperand, InputOperator inputOperator)
        : base(inputAttribute, inputOperand, inputOperator)
    {
    }
}
