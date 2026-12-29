// <copyright file="PentagramOptionsAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Pentagram;

/// <summary>Adapts parsed <see cref="ErrtelSlot"/> entries to <see cref="IPentagramOptions"/> and computes set bonuses.</summary>
public sealed class PentagramOptionsAdapter : IPentagramOptions
{
    private const int SetBonusRequiredMatchingSlots = 3;
    private readonly Dictionary<int, int> _sums;

    /// <summary>Initializes a new instance of the <see cref="PentagramOptionsAdapter"/> class.</summary>
    /// <param name="slots">The parsed Errtel slots of a pentagram.</param>
    public PentagramOptionsAdapter(IReadOnlyList<ErrtelSlot?> slots)
    {
        this._sums = [];
        foreach (var slot in slots)
        {
            if (slot is null)
            {
                continue;
            }

            foreach (var option in slot.Options)
            {
                this._sums[option.Index] = this._sums.GetValueOrDefault(option.Index) + option.Level;
            }
        }
    }

    /// <summary>Computes the set bonus multiplier when enough Errtels match the pentagram element.</summary>
    /// <param name="element">The pentagram element.</param>
    /// <param name="slots">The parsed Errtel slots.</param>
    /// <param name="criticalBonusPct">The configured critical bonus percentage.</param>
    /// <returns>The damage multiplier (1.0 when no set bonus applies).</returns>
    public static double GetSetBonusMultiplier(PentagramElement element, IReadOnlyList<ErrtelSlot?> slots, int criticalBonusPct)
    {
        if (element == PentagramElement.Undefined || criticalBonusPct <= 0)
        {
            return 1.0;
        }

        var matching = slots.Count(x => x is not null && x.Element == (byte)element);
        return matching >= SetBonusRequiredMatchingSlots ? 1.0 + (criticalBonusPct / 100.0) : 1.0;
    }

    /// <inheritdoc />
    public int GetSum(int optionIndex) => this._sums.GetValueOrDefault(optionIndex);
}
