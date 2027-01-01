// <copyright file="CharacterSlotRecord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

/// <summary>Snapshot of one character's slot and creation order for startup slot repair.</summary>
/// <param name="CharacterId">The character identifier.</param>
/// <param name="Slot">The current slot index.</param>
/// <param name="CreateDate">The character creation timestamp (earliest keeps its slot).</param>
public sealed record CharacterSlotRecord(Guid CharacterId, byte Slot, DateTime CreateDate);
