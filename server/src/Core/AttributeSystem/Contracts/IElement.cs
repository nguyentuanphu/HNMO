// <copyright file="IElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Represents a numeric contributor within the attribute dependency graph.
/// </summary>
public interface IElement
{
    /// <summary>
    /// Occurs when the element value or aggregation role changes.
    /// </summary>
    event EventHandler? ValueChanged;

    /// <summary>
    /// Gets the current 32-bit floating-point value of the element.
    /// </summary>
    float Value { get; }

    /// <summary>
    /// Gets the aggregation role of the element when combined into a composable attribute.
    /// </summary>
    AggregateType AggregateType { get; }
}
