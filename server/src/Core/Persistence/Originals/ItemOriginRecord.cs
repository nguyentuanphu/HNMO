// <copyright file="ItemOriginRecord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Where an item comes from.</summary>
/// <param name="Serial">The serial of the item.</param>
/// <param name="SourceKind">The kind of the origin.</param>
/// <param name="ItemGroup">The group of the item.</param>
/// <param name="ItemNumber">The number of the item.</param>
/// <param name="ItemLevel">The level of the item.</param>
/// <param name="CreatedAtUtc">The time.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record ItemOriginRecord(Guid Serial, string SourceKind, int ItemGroup, int ItemNumber, int ItemLevel, DateTime CreatedAtUtc)
{
    /// <summary>Gets the name of the item.</summary>
    public string ItemName { get; init; } = string.Empty;

    /// <summary>Gets more information about the origin.</summary>
    public string SourceDetail { get; init; } = string.Empty;

    /// <summary>Gets the name of the map.</summary>
    public string? MapName { get; init; }

    /// <summary>Gets the name of the monster.</summary>
    public string? MonsterName { get; init; }

    /// <summary>Gets the name of the administrator who has made it.</summary>
    public string? AdminUser { get; init; }

    /// <summary>Gets the identifier of the gift.</summary>
    public Guid? GiftId { get; init; }

    /// <summary>Gets the reason.</summary>
    public string? Reason { get; init; }

    /// <summary>Gets the login name of the owner.</summary>
    public string? OwnerAccount { get; init; }

    /// <summary>Gets the character name of the owner.</summary>
    public string? OwnerCharacter { get; init; }
}
