// <copyright file="IAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Represents an element associated with a specific <see cref="AttributeDefinition"/>.
/// </summary>
public interface IAttribute : IElement
{
    /// <summary>
    /// Gets the definition describing this attribute.
    /// </summary>
    AttributeDefinition Definition { get; }
}
