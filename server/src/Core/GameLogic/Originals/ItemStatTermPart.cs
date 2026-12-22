// <copyright file="ItemStatTermPart.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The formula of an excellent or ancient bonus.
/// </summary>
/// <param name="Times">The factor of the value.</param>
/// <param name="Add">The number to add.</param>
/// <param name="DropLevelDivisor">The divisor of the drop level; 0 if the drop level adds nothing.</param>
/// <remarks>
/// This is a small stand-in for the original file, which replaces it.
/// Unconfirmed: that a negative divisor counts, and that the divisor also counts for a drop level below 0.
/// </remarks>
public sealed record ItemStatTermPart(int Times, int Add, int DropLevelDivisor) : IBonusTerm
{
    /// <inheritdoc />
    public int Compute(int value, int dropLevel)
    {
        var ofValue = this.Times == 0 || dropLevel <= 0 ? 0 : (Int128)value * this.Times / dropLevel;
        var ofDropLevel = this.DropLevelDivisor == 0 ? 0 : (Int128)dropLevel / this.DropLevelDivisor;
        return (int)Int128.Clamp(ofValue + this.Add + ofDropLevel, int.MinValue, int.MaxValue);
    }
}
