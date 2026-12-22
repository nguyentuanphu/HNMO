// <copyright file="IComposableAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Represents an attribute whose value is aggregated from a dynamic collection of child elements.
/// </summary>
public interface IComposableAttribute : IAttribute
{
    /// <summary>
    /// Gets a read-only snapshot of the currently attached child elements.
    /// </summary>
    IEnumerable<IElement> Elements { get; }

    /// <summary>
    /// Adds a child element to this attribute.
    /// </summary>
    /// <param name="element">The element to attach.</param>
    /// <returns>This composable attribute instance for fluent chaining.</returns>
    IComposableAttribute AddElement(IElement element);

    /// <summary>
    /// Removes a previously attached child element from this attribute.
    /// </summary>
    /// <param name="element">The element to detach.</param>
    void RemoveElement(IElement element);
}
