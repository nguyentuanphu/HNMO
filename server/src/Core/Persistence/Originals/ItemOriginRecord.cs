// <copyright file="ItemOriginRecord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Where an item comes from.</summary>
/// <param name="Serial">The serial of the item.</param>
/// <param name="SourceKind">The kind of the origin.</param>
/// <param name="SourceDetail">More information about it.</param>
/// <param name="MapName">The name of the map.</param>
/// <param name="MonsterName">The name of the monster.</param>
/// <param name="AdminUser">The name of the administrator who has made it.</param>
/// <param name="GiftId">The identifier of the gift.</param>
/// <param name="CreatedAtUtc">The time.</param>
/// <param name="Group">The group of the item.</param>
/// <param name="Number">The number of the item.</param>
/// <param name="Level">The level of the item.</param>
/// <param name="ItemName">The name of the item.</param>
/// <param name="Reason">The reason.</param>
/// <param name="OwnerAccount">The login name of the owner.</param>
/// <param name="OwnerCharacter">The character name of the owner.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record ItemOriginRecord(
    Guid Serial,
    string SourceKind,
    string SourceDetail,
    string? MapName,
    string? MonsterName,
    string? AdminUser,
    Guid? GiftId,
    DateTimeOffset CreatedAtUtc,
    int Group,
    int Number,
    int Level,
    string ItemName,
    string? Reason = null,
    string? OwnerAccount = null,
    string? OwnerCharacter = null);
