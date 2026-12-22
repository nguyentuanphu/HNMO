// <copyright file="DamageLimits.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Reduces and limits the damage by the settings of the host.
/// It stands alone, so that the limits of the server can take its place.
/// </summary>
/// <param name="PvpReductionPercent">The reduction between players.</param>
/// <param name="SiegeReductionPercent">The reduction on the map of the castle siege.</param>
/// <param name="MaximumDamage">The highest damage of a hit, at least 1, or <c>null</c> without a limit.</param>
public sealed record DamageLimits(double PvpReductionPercent, double SiegeReductionPercent, int? MaximumDamage) : IDamageAdjustment
{
    private const short SiegeMapNumber = 30;

    /// <inheritdoc />
    public int Adjust(int damage, Attack attack)
    {
        double result = damage;
        if (attack.IsPvp)
        {
            result *= GetFactor(this.PvpReductionPercent);
        }

        if (attack.MapNumber == SiegeMapNumber)
        {
            result *= GetFactor(this.SiegeReductionPercent);
        }

        return Math.Min(Math.Max(1, (int)Math.Round(result)), this.MaximumDamage ?? int.MaxValue);
    }

    private static double GetFactor(double reductionPercent) => Math.Clamp(1 - (reductionPercent / 100), 0.05, 1.0);
}
