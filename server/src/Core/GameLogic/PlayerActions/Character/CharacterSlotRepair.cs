// <copyright file="CharacterSlotRepair.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

/// <summary>
/// Plans non-destructive one-time startup repairs for duplicate character slots per account.
/// Earliest-created character (ordered by <c>CreateDate</c>, then <c>CharacterId</c>) keeps its slot;
/// later characters move to the lowest free allowed slot; overflow stays untouched and blocks the unique constraint.
/// </summary>
public static class CharacterSlotRepair
{
    /// <summary>Default fallback maximum characters per account.</summary>
    public const int DefaultMaximumCharactersPerAccount = 5;

    /// <summary>Computes a non-destructive repair plan for one account's characters.</summary>
    /// <param name="accountCharacters">All characters belonging to one account.</param>
    /// <param name="maximumCharactersPerAccount">Maximum characters per account (values &lt; 1 fall back to 5).</param>
    /// <returns>The <see cref="CharacterSlotRepairPlan"/>.</returns>
    public static CharacterSlotRepairPlan PlanRepair(
        IEnumerable<CharacterSlotRecord> accountCharacters,
        int maximumCharactersPerAccount = DefaultMaximumCharactersPerAccount)
    {
        ArgumentNullException.ThrowIfNull(accountCharacters);
        var maxSlots = maximumCharactersPerAccount > 0 ? maximumCharactersPerAccount : DefaultMaximumCharactersPerAccount;

        var ordered = accountCharacters
            .OrderBy(c => c.CreateDate)
            .ThenBy(c => c.CharacterId)
            .ToList();

        var claimed = new HashSet<byte>();
        var duplicates = new List<CharacterSlotRecord>();

        foreach (var ch in ordered)
        {
            if (ch.Slot < maxSlots && claimed.Add(ch.Slot))
            {
                continue;
            }

            duplicates.Add(ch);
        }

        var moves = new List<CharacterSlotMove>();
        var unresolved = new List<CharacterSlotRecord>();

        foreach (var dup in duplicates)
        {
            byte? freeSlot = null;
            for (var candidate = 0; candidate < maxSlots; candidate++)
            {
                if (!claimed.Contains((byte)candidate))
                {
                    freeSlot = (byte)candidate;
                    break;
                }
            }

            if (freeSlot is { } target)
            {
                claimed.Add(target);
                moves.Add(new CharacterSlotMove(dup.CharacterId, dup.Slot, target));
            }
            else
            {
                unresolved.Add(dup);
            }
        }

        return new CharacterSlotRepairPlan(moves, unresolved, unresolved.Count == 0);
    }
}
