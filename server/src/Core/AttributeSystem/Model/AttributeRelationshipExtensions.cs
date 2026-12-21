// <copyright file="AttributeRelationshipExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Validated resolution helpers for <see cref="AttributeRelationship"/> endpoints and operands.
/// </summary>
public static class AttributeRelationshipExtensions
{
    /// <summary>
    /// Retrieves the required <see cref="AttributeRelationship.TargetAttribute"/>, throwing when unset.
    /// </summary>
    /// <param name="relationship">The relationship specification.</param>
    /// <returns>The non-null target <see cref="AttributeDefinition"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="AttributeRelationship.TargetAttribute"/> is <c>null</c>.</exception>
    public static AttributeDefinition GetTargetAttribute(this AttributeRelationship relationship)
    {
        return EnsureBoundEndpoint(relationship.TargetAttribute, nameof(AttributeRelationship.TargetAttribute));
    }

    /// <summary>
    /// Retrieves the required <see cref="AttributeRelationship.InputAttribute"/>, throwing when unset.
    /// </summary>
    /// <param name="relationship">The relationship specification.</param>
    /// <returns>The non-null input <see cref="AttributeDefinition"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="AttributeRelationship.InputAttribute"/> is <c>null</c>.</exception>
    public static AttributeDefinition GetInputAttribute(this AttributeRelationship relationship)
    {
        return EnsureBoundEndpoint(relationship.InputAttribute, nameof(AttributeRelationship.InputAttribute));
    }

    /// <summary>
    /// Resolves the operand <see cref="IElement"/> from <paramref name="attributeSystem"/> when <see cref="AttributeRelationship.OperandAttribute"/> is set, or wraps <see cref="AttributeRelationship.InputOperand"/> as a constant element.
    /// </summary>
    /// <param name="relationship">The relationship specification.</param>
    /// <param name="attributeSystem">The source system supplying dynamic operand attributes.</param>
    /// <returns>The resolved operand element.</returns>
    public static IElement GetOperandElement(this AttributeRelationship relationship, IAttributeSystem attributeSystem)
    {
        AttributeDefinition? dynamicOperand = relationship.OperandAttribute;
        if (dynamicOperand is null)
        {
            float literalScalar = relationship.InputOperand;
            return new ConstantElement(literalScalar);
        }

        return attributeSystem.GetOrCreateAttribute(dynamicOperand);
    }

    private static AttributeDefinition EnsureBoundEndpoint(AttributeDefinition? endpoint, string propertyName)
    {
        if (endpoint is null)
        {
            throw new InvalidOperationException($"AttributeRelationship.{propertyName} must not be null.");
        }

        return endpoint;
    }
}
