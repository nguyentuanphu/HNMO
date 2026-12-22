// <copyright file="ErrtelSlotText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;

/// <summary>
/// Reads and writes the stored text of the Errtels in a pentagram:
/// <c>number=element=option:level,option:level</c> for each slot, with <c>|</c> between the slots.
/// </summary>
public static class ErrtelSlotText
{
    /// <summary>The number of slots in the text.</summary>
    public const int SlotCount = 5;

    /// <summary>The highest level of an option.</summary>
    public const int MaximumLevel = 10;

    /// <summary>Gets the number of slots which a pentagram offers.</summary>
    /// <param name="grade">The grade of the pentagram.</param>
    /// <returns>A number from 1 to 5.</returns>
    public static int GetUsableSlotCount(int grade) => Math.Clamp(grade, -1, SlotCount - 2) + 2;

    /// <summary>Reads the text. Broken slots are empty, broken options are left out.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Always 5 entries, <c>null</c> for an empty slot.</returns>
    public static IReadOnlyList<ErrtelSlot?> Parse(string? text)
    {
        var slots = new ErrtelSlot?[SlotCount];
        var parts = (text ?? string.Empty).Split('|');
        for (var i = 0; i < Math.Min(parts.Length, SlotCount); i++)
        {
            slots[i] = ParseSlot(parts[i]);
        }

        return slots;
    }

    /// <summary>Writes the text.</summary>
    /// <param name="slots">Up to 5 slots; missing ones are empty.</param>
    /// <returns>The text, or <c>null</c> when every slot is empty.</returns>
    public static string? Format(IReadOnlyList<ErrtelSlot?> slots)
    {
        var parts = Enumerable.Range(0, SlotCount).Select(i => i < slots.Count ? FormatSlot(slots[i]) : string.Empty).ToArray();
        return parts.All(part => part.Length == 0) ? null : string.Join('|', parts);
    }

    private static ErrtelSlot? ParseSlot(string text)
    {
        var parts = text.Split('=');
        if (parts.Length != 3
            || !short.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var itemNumber)
            || !byte.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var element))
        {
            return null;
        }

        var options = parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(ParseOption).OfType<ErrtelOption>();
        return new ErrtelSlot(itemNumber, element, options.ToArray());
    }

    private static ErrtelOption? ParseOption(string text)
    {
        var parts = text.Split(':');
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
            && byte.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var level)
            ? new ErrtelOption(index, ClampLevel(level))
            : null;
    }

    private static string FormatSlot(ErrtelSlot? slot)
    {
        if (slot is null)
        {
            return string.Empty;
        }

        var options = slot.Options.Select(option => string.Create(CultureInfo.InvariantCulture, $"{option.Index}:{ClampLevel(option.Level)}"));
        return string.Create(CultureInfo.InvariantCulture, $"{slot.ItemNumber}={slot.Element}={string.Join(',', options)}");
    }

    private static int ClampLevel(int level) => Math.Clamp(level, 0, MaximumLevel);
}
