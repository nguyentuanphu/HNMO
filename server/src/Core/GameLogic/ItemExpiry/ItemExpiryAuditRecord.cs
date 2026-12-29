// <copyright file="ItemExpiryAuditRecord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Audit entry describing a time-limited item expiration.</summary>
/// <param name="MoveKind">The movement category (normally <see cref="ItemMoveKinds.Expired"/>).</param>
/// <param name="ItemId">The unique identifier of the item.</param>
/// <param name="OwnerId">The unique identifier of the owning character or account.</param>
/// <param name="Slot">The inventory slot occupied by the item.</param>
/// <param name="ExpiresAtUtc">The expiration timestamp in UTC.</param>
/// <param name="ItemName">Optional display name of the item.</param>
public sealed record ItemExpiryAuditRecord(
    ItemMoveKinds MoveKind,
    Guid ItemId,
    Guid OwnerId,
    ushort Slot,
    DateTimeOffset ExpiresAtUtc,
    string? ItemName = null);
