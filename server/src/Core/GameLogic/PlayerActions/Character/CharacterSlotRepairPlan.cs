// <copyright file="CharacterSlotRepairPlan.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

/// <summary>Non-destructive startup repair plan for one account's character slots.</summary>
/// <param name="Moves">Slot moves relocating duplicate later-created characters to lowest free allowed slots.</param>
/// <param name="Unresolved">Overflow characters left unchanged because no free slot exists within the account limit.</param>
/// <param name="CanCreateUniqueConstraint"><c>true</c> only when zero unresolved duplicate groups remain.</param>
public sealed record CharacterSlotRepairPlan(
    IReadOnlyList<CharacterSlotMove> Moves,
    IReadOnlyList<CharacterSlotRecord> Unresolved,
    bool CanCreateUniqueConstraint);
