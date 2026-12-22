// <copyright file="ItemOptionType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// A type of item options. Types are equal when their <see cref="Id"/> is.
/// </summary>
[Cloneable]
public partial class ItemOptionType
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public LocalizedString Description { get; set; }

    /// <summary>Gets or sets a value indicating whether the type is visible.</summary>
    public bool IsVisible { get; set; }

    /// <summary>Compares the ids of two types.</summary>
    /// <param name="left">The first type.</param>
    /// <param name="right">The second type.</param>
    /// <returns><c>true</c> if both are <c>null</c> or have the same id.</returns>
    public static bool operator ==(ItemOptionType? left, ItemOptionType? right) => left is null ? right is null : left.Equals(right);

    /// <summary>Compares the ids of two types.</summary>
    /// <param name="left">The first type.</param>
    /// <param name="right">The second type.</param>
    /// <returns><c>true</c> if only one is <c>null</c> or their ids differ.</returns>
    public static bool operator !=(ItemOptionType? left, ItemOptionType? right) => !(left == right);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ItemOptionType other && this.Id == other.Id;

    /// <inheritdoc />
    public override int GetHashCode() => this.Id.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => this.Name.ToString() ?? string.Empty;
}
