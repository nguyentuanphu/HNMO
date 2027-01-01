// <copyright file="ExtraEventPrizeRollItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ExtraEventPrizes;

/// <summary>One optional extra-prize item entry with independent roll chance (0–100%).</summary>
public sealed class ExtraEventPrizeRollItem
{
    /// <summary>Gets or sets the item group (&gt;= 0).</summary>
    public int Group { get; set; }

    /// <summary>Gets or sets the item number (&gt;= 0).</summary>
    public int Number { get; set; }

    /// <summary>Gets or sets the item count (clamped 1–20).</summary>
    public int Count { get; set; } = 1;

    /// <summary>Gets or sets the upgrade level (clamped 0–15).</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the independent roll chance percentage (0–100; &lt;= 0 or non-finite never rolls).</summary>
    public double ChancePercent { get; set; } = 100.0;

    /// <summary>Evaluates whether this entry rolls on a single independent trial.</summary>
    /// <param name="unitSample">Uniform sample in <c>[0, 1)</c>.</param>
    /// <returns><c>true</c> if won; <c>false</c> when chance is &lt;= 0, non-finite, or missed.</returns>
    public bool ShouldAward(double unitSample)
    {
        if (this.Group < 0 || this.Number < 0 || !double.IsFinite(this.ChancePercent) || this.ChancePercent <= 0)
        {
            return false;
        }

        if (this.ChancePercent >= 100.0)
        {
            return true;
        }

        return unitSample < (this.ChancePercent / 100.0);
    }

    /// <summary>Converts a winning entry into a clamped <see cref="HnmoRewardItemConfig"/> (count 1–20, level 0–15).</summary>
    /// <returns>The normalized reward item config.</returns>
    public HnmoRewardItemConfig ToRewardItem() => new()
    {
        Group = (byte)Math.Clamp(this.Group, 0, byte.MaxValue),
        Number = (short)Math.Clamp(this.Number, 0, short.MaxValue),
        Count = Math.Clamp(this.Count, 1, 20),
        Level = (byte)Math.Clamp(this.Level, 0, 15),
    };
}
