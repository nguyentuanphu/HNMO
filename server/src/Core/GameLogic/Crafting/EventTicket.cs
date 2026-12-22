// <copyright file="EventTicket.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crafting;

/// <summary>The chances and prices of the tickets for an event.</summary>
public sealed class EventTicket
{
    private readonly int[] _percentages;
    private readonly int[] _prices;
    private readonly int _maximum;

    private EventTicket(int maximum, int[] percentages, int[] prices)
    {
        this._maximum = maximum;
        this._percentages = percentages;
        this._prices = prices;
    }

    /// <summary>Gets the tickets of the Blood Castle.</summary>
    public static EventTicket BloodCastle { get; } = new(
        100,
        [80, 80, 80, 80, 80, 80, 80, 80],
        [50_000, 80_000, 150_000, 250_000, 400_000, 600_000, 850_000, 1_050_000]);

    /// <summary>Gets the tickets of the Devil Square.</summary>
    public static EventTicket DevilSquare { get; } = new(
        100,
        [80, 80, 80, 80, 70, 70, 70],
        [100_000, 200_000, 400_000, 700_000, 1_100_000, 1_600_000, 2_000_000]);

    /// <summary>Gets the tickets of the Illusion Temple.</summary>
    public static EventTicket IllusionTemple { get; } = new(
        80,
        [70, 70, 70, 70, 70, 70],
        [3_000_000, 5_000_000, 7_000_000, 9_000_000, 11_000_000, 13_000_000]);

    /// <summary>Gets the highest level.</summary>
    public int MaximumLevel => this._prices.Length;

    /// <summary>Gets the price of a combination.</summary>
    /// <param name="level">The level of the ticket, from 1 on.</param>
    /// <returns>The price in Zen.</returns>
    public int GetPrice(int level) => this._prices[level - 1];

    /// <summary>Gets the chance of a combination.</summary>
    /// <param name="level">The level of the ticket, from 1 on.</param>
    /// <param name="crywolfBonus">What a won Crywolf event adds, in percent.</param>
    /// <param name="talismanDurability">The durability of the Talisman of Luck.</param>
    /// <returns>The chance in percent.</returns>
    public int GetPercentage(int level, int crywolfBonus, int talismanDurability)
        => MixRates.GetPercentage(this._percentages[level - 1] + crywolfBonus, 0, talismanDurability, this._maximum);
}
