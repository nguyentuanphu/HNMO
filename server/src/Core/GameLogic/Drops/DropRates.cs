// <copyright file="DropRates.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The multipliers of map, events and server on drops.
/// </summary>
public sealed record DropRates
{
    /// <summary>Gets the rates which change nothing.</summary>
    public static DropRates Default { get; } = new();

    /// <summary>Gets the money multiplier of the map.</summary>
    public double MapZen { get; init; } = 1;

    /// <summary>Gets the money multiplier of a bonus event.</summary>
    public double BonusZen { get; init; } = 1;

    /// <summary>Gets the money multiplier of the rate settings.</summary>
    public double RateZen { get; init; } = 1;

    /// <summary>Gets the money multiplier of the server.</summary>
    public double ServerZen { get; init; } = 1;

    /// <summary>Gets the item multiplier of the map.</summary>
    public double MapItems { get; init; } = 1;

    /// <summary>Gets the item multiplier of a bonus event. Only the higher one of this and <see cref="HappyHourItems"/> counts.</summary>
    public double BonusItems { get; init; } = 1;

    /// <summary>Gets the item multiplier of the happy hour.</summary>
    public double HappyHourItems { get; init; } = 1;

    /// <summary>Gets the item multiplier of the server.</summary>
    public double ServerItems { get; init; } = 1;

    /// <summary>Gets the additive bonus added to the effective item drop rate (defaults to 0).</summary>
    public double BonusItemDropRate { get; init; }

    /// <summary>Gets the number which the happy hour adds to the chance of the general excellent groups.</summary>
    public double ExcellentBonus { get; init; }

    /// <summary>Gets the multiplier of dropped money.</summary>
    internal double TotalZen => this.MapZen * this.BonusZen * this.RateZen * this.ServerZen;

    /// <summary>Gets the effective multiplier of dropped items including <see cref="BonusItemDropRate"/>.</summary>
    internal double TotalItems => (this.MapItems * Math.Max(this.BonusItems, this.HappyHourItems) * this.ServerItems) + Math.Max(0.0, this.BonusItemDropRate);
}
