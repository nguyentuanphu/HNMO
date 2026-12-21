// <copyright file="AttributeRelationshipExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Helper methods for resolving non-null attribute references from an <see cref="AttributeRelationship"/>.
/// </summary>
public static class AttributeRelationshipExtensions
{
    /// <summary>
    /// Gets the non-null target attribute of the relationship.
    /// </summary>
    /// <param name="relationship">The relationship instance.</param>
    /// <returns>The target <see cref="AttributeDefinition"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="AttributeRelationship.TargetAttribute"/> is null.</exception>
    public static AttributeDefinition GetTargetAttribute(this AttributeRelationship relationship)
        => relationship.TargetAttribute ?? throw new InvalidOperationException("Relationship target attribute is null.");

    /// <summary>
    /// Gets the non-null input attribute of the relationship.
    /// </summary>
    /// <param name="relationship">The relationship instance.</param>
    /// <returns>The input <see cref="AttributeDefinition"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="AttributeRelationship.InputAttribute"/> is null.</exception>
    public static AttributeDefinition GetInputAttribute(this AttributeRelationship relationship)
        => relationship.InputAttribute ?? throw new InvalidOperationException("Relationship input attribute is null.");

    /// <summary>
    /// Resolves the operand element for the relationship from the supplied attribute system, or wraps <see cref="AttributeRelationship.InputOperand"/> as a constant element.
    /// </summary>
    /// <param name="relationship">The relationship instance.</param>
    /// <param name="attributeSystem">The attribute system used when <see cref="AttributeRelationship.OperandAttribute"/> is set.</param>
    /// <returns>An <see cref="IElement"/> supplying the operand value.</returns>
    public static IElement GetOperandElement(this AttributeRelationship relationship, IAttributeSystem attributeSystem)
        => relationship.OperandAttribute is not null
            ? attributeSystem.GetOrCreateAttribute(relationship.OperandAttribute)
            : new ConstantElement(relationship.InputOperand);
}
