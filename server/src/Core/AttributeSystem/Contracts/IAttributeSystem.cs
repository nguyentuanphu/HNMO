// <copyright file="IAttributeSystem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Manages a reactive graph of stat, composable, and derived attributes.
/// </summary>
public interface IAttributeSystem
{
    /// <summary>
    /// Gets the capped value of the attribute, or sets the value if it is a stat attribute.
    /// </summary>
    /// <param name="attributeDefinition">The definition identifying the attribute.</param>
    /// <returns>The attribute value, or <c>0</c> if absent or null.</returns>
    float this[AttributeDefinition attributeDefinition] { get; set; }

    /// <summary>
    /// Retrieves the effective value of the specified attribute, enforcing its stored <see cref="AttributeDefinition.MaximumValue"/> when present.
    /// </summary>
    /// <param name="attributeDefinition">The definition identifying the attribute.</param>
    /// <returns>The attribute value, or <c>0</c> if the definition is null or missing.</returns>
    float GetValueOfAttribute(AttributeDefinition attributeDefinition);

    /// <summary>
    /// Adds an element to the target composable attribute, creating the composable attribute if absent.
    /// </summary>
    /// <param name="element">The element to add.</param>
    /// <param name="targetAttribute">The target attribute definition.</param>
    void AddElement(IElement element, AttributeDefinition targetAttribute);

    /// <summary>
    /// Removes an element from the target composable attribute, evicting the attribute entry if no elements remain.
    /// </summary>
    /// <param name="element">The element to remove.</param>
    /// <param name="targetAttribute">The target attribute definition.</param>
    void RemoveElement(IElement element, AttributeDefinition targetAttribute);

    /// <summary>
    /// Connects a relationship sourced from <paramref name="sourceAttributeHolder"/> onto this system's target attribute.
    /// </summary>
    /// <param name="relationship">The relationship specification.</param>
    /// <param name="sourceAttributeHolder">The attribute system supplying the input and optional operand attributes.</param>
    /// <param name="aggregateType">The aggregation role on the target attribute.</param>
    void AddAttributeRelationship(AttributeRelationship relationship, IAttributeSystem sourceAttributeHolder, AggregateType aggregateType);

    /// <summary>
    /// Gets the existing element for the definition, or creates and stores a new empty composable attribute.
    /// </summary>
    /// <param name="attributeDefinition">The attribute definition.</param>
    /// <returns>The existing or newly created attribute element.</returns>
    IElement GetOrCreateAttribute(AttributeDefinition attributeDefinition);
}
