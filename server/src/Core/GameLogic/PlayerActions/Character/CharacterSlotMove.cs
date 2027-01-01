// <copyright file="CharacterSlotMove.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

/// <summary>Planned slot reassignment produced by <see cref="CharacterSlotRepair.PlanRepair"/>.</summary>
/// <param name="CharacterId">The character identifier.</param>
/// <param name="OldSlot">The previous slot.</param>
/// <param name="NewSlot">The lowest free allowed target slot.</param>
public sealed record CharacterSlotMove(Guid CharacterId, byte OldSlot, byte NewSlot);
