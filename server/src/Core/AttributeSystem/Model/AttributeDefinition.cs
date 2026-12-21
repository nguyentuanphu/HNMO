// <copyright file="AttributeDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Describes an attribute identity and optional upper bound. Equality is determined solely by <see cref="Id"/>.
/// </summary>
public class AttributeDefinition : IEquatable<AttributeDefinition>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeDefinition"/> class.
    /// </summary>
    public AttributeDefinition()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeDefinition"/> class with identity and metadata.
    /// </summary>
    /// <param name="id">The unique identifier for the attribute.</param>
    /// <param name="designation">The short attribute designation.</param>
    /// <param name="description">The longer attribute description.</param>
    public AttributeDefinition(Guid id, string? designation, string? description)
    {
        this.Id = id;
        this.Designation = designation;
        this.Description = description;
    }

    /// <summary>
    /// Gets or sets the unique identifier for this attribute definition.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the short designation of this attribute.
    /// </summary>
    public string? Designation { get; set; }

    /// <summary>
    /// Gets or sets the description of this attribute.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets the optional maximum cap applied to reads of this attribute.
    /// </summary>
    public float? MaximumValue { get; set; }

    /// <summary>
    /// Compares two attribute definitions for equality by identifier.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>true</c> if both are null or share the same <see cref="Id"/>; otherwise <c>false</c>.</returns>
    public static bool operator ==(AttributeDefinition? left, AttributeDefinition? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        return left is not null && right is not null && left.Id == right.Id;
    }

    /// <summary>
    /// Compares two attribute definitions for inequality by identifier.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns><c>true</c> if the definitions differ; otherwise <c>false</c>.</returns>
    public static bool operator !=(AttributeDefinition? left, AttributeDefinition? right) => !(left == right);

    /// <inheritdoc />
    public bool Equals(AttributeDefinition? other) => other is not null && this.Id == other.Id;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AttributeDefinition other && this.Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => this.Id.GetHashCode();

    /// <inheritdoc />
    public override string? ToString() => this.Designation;
}
