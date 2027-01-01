// <copyright file="CharacterSlotAdminRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

/// <summary>Admin panel rules for character-class locking, slot-swap rejection, and delete-then-move handling.</summary>
public static class CharacterSlotAdminRules
{
    /// <summary>Returns whether a character's class is locked after initialization.</summary>
    /// <param name="isInitialized">Whether the character has been initialized.</param>
    /// <returns><c>true</c> if the class may no longer be changed.</returns>
    public static bool IsClassLocked(bool isInitialized) => isInitialized;

    /// <summary>
    /// Validates a batch of character-slot edits within one account.
    /// Rejects swapping two surviving characters' slots in one save and rejects duplicate target slots,
    /// while safely allowing character A to move into character B's old slot when B is deleted in the same batch.
    /// </summary>
    /// <param name="originalSlots">Original slot per character ID.</param>
    /// <param name="updatedSlots">Requested slot per surviving character ID.</param>
    /// <param name="deletedCharacterIds">Characters being deleted in the same save.</param>
    /// <returns>The <see cref="CharacterSlotEditValidation"/>.</returns>
    public static CharacterSlotEditValidation ValidateSlotEdit(
        IReadOnlyDictionary<Guid, byte> originalSlots,
        IReadOnlyDictionary<Guid, byte> updatedSlots,
        IReadOnlySet<Guid>? deletedCharacterIds = null)
    {
        ArgumentNullException.ThrowIfNull(originalSlots);
        ArgumentNullException.ThrowIfNull(updatedSlots);
        var deleted = deletedCharacterIds ?? new HashSet<Guid>();

        var surviving = updatedSlots
            .Where(kv => !deleted.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        // Reject duplicate slots among surviving characters.
        var byTarget = new Dictionary<byte, Guid>();
        foreach (var (id, targetSlot) in surviving)
        {
            if (!byTarget.TryAdd(targetSlot, id))
            {
                return new(
                    false,
                    "duplicateSlot",
                    "Two characters cannot occupy the same slot.",
                    "Hai nhân vật không thể dùng chung một ô.");
            }
        }

        // Reject direct swaps between two surviving characters in a single save.
        foreach (var (idA, newSlotA) in surviving)
        {
            if (!originalSlots.TryGetValue(idA, out var oldSlotA) || oldSlotA == newSlotA)
            {
                continue;
            }

            if (surviving.TryGetValue(byTarget.GetValueOrDefault(oldSlotA), out _))
            {
                var idB = byTarget[oldSlotA];
                if (idB != idA
                    && originalSlots.TryGetValue(idB, out var oldSlotB)
                    && oldSlotB == newSlotA)
                {
                    return new(
                        false,
                        "swapRejected",
                        "Cannot swap two characters' slots in a single save. Move one to a free slot first.",
                        "Không thể hoán đổi ô của hai nhân vật trong một lần lưu. Hãy chuyển một nhân vật sang ô trống trước.");
                }
            }
        }

        return new(true, string.Empty, string.Empty, string.Empty);
    }
}
