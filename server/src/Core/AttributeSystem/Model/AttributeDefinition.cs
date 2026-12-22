// <copyright file="AttributeDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Metadata descriptor and identity key for an attribute. Equality and hashing depend exclusively on <see cref="Id"/>.
/// </summary>
public class AttributeDefinition : IEquatable<AttributeDefinition>
{
    private Guid _definitionKey;
    private string? _shortLabel;
    private string? _detailText;
    private float? _upperBound;

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeDefinition"/> class.
    /// </summary>
    public AttributeDefinition()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeDefinition"/> class with an identifier and descriptive labels.
    /// </summary>
    /// <param name="id">The unique GUID key.</param>
    /// <param name="designation">The short human-readable title.</param>
    /// <param name="description">The extended description text.</param>
    public AttributeDefinition(Guid id, string? designation, string? description)
    {
        this._definitionKey = id;
        this._shortLabel = designation;
        this._detailText = description;
    }

    /// <summary>
    /// Gets or sets the unique identifier for this definition.
    /// </summary>
    public Guid Id
    {
        get => this._definitionKey;
        set => this._definitionKey = value;
    }

    /// <summary>
    /// Gets or sets the short attribute designation.
    /// </summary>
    public string? Designation
    {
        get => this._shortLabel;
        set => this._shortLabel = value;
    }

    /// <summary>
    /// Gets or sets the extended description of the attribute.
    /// </summary>
    public string? Description
    {
        get => this._detailText;
        set => this._detailText = value;
    }

    /// <summary>
    /// Gets or sets the optional ceiling enforced on attribute reads.
    /// </summary>
    public float? MaximumValue
    {
        get => this._upperBound;
        set => this._upperBound = value;
    }

    /// <summary>
    /// Determines whether two <see cref="AttributeDefinition"/> references share the same <see cref="Id"/>.
    /// </summary>
    /// <param name="left">The first definition.</param>
    /// <param name="right">The second definition.</param>
    /// <returns><c>true</c> when both are <c>null</c> or carry identical <see cref="Id"/> values.</returns>
    public static bool operator ==(AttributeDefinition? left, AttributeDefinition? right)
    {
        return ShareSameIdentity(left, right);
    }

    /// <summary>
    /// Determines whether two <see cref="AttributeDefinition"/> references differ in <see cref="Id"/>.
    /// </summary>
    /// <param name="left">The first definition.</param>
    /// <param name="right">The second definition.</param>
    /// <returns><c>true</c> when only one is <c>null</c> or their <see cref="Id"/> values differ.</returns>
    public static bool operator !=(AttributeDefinition? left, AttributeDefinition? right)
    {
        return !ShareSameIdentity(left, right);
    }

    /// <inheritdoc />
    public bool Equals(AttributeDefinition? other)
    {
        return ShareSameIdentity(this, other);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is AttributeDefinition candidate && ShareSameIdentity(this, candidate);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return this._definitionKey.GetHashCode();
    }

    /// <inheritdoc />
    public override string? ToString()
    {
        return this._shortLabel;
    }

    private static bool ShareSameIdentity(AttributeDefinition? first, AttributeDefinition? second)
    {
        if (ReferenceEquals(first, second))
        {
            return true;
        }

        if (first is null || second is null)
        {
            return false;
        }

        return first._definitionKey.Equals(second._definitionKey);
    }
}
