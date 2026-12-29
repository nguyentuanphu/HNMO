// <copyright file="RateTuning.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;

/// <summary>Changes no chances except for the one of a defended Crywolf, and announces nothing. It stands here until the original part of HNMO takes its place.</summary>
public sealed class RateTuning : IRateTuning
{
    /// <summary>Gets the instance.</summary>
    public static RateTuning Instance { get; } = new();

    /// <inheritdoc />
    public (int Success, int LuckBonus) GetEffectiveSoulRates(Player player, int defaultSuccess, int defaultLuckBonus) => (defaultSuccess, defaultLuckBonus);

    /// <inheritdoc />
    public (double Chance, int? MaximumLevel) GetEffectiveLifeOptionSettings(Player player, double defaultChance) => (defaultChance, null);

    /// <inheritdoc />
    public int GetEffectiveCraftingRate(Player player, byte craftingNumber, int successRate)
        => ApplyCraftingBonus(player, successRate);

    /// <inheritdoc />
    public int GetEventTicketBonus(Player player) => CrywolfPlugIn.GetChaosRateBenefit(player.GameContext);

    /// <inheritdoc />
    public ValueTask AnnounceCraftingAsync(Player player, Item item) => default;

    /// <summary>Adds <see cref="Attributes.Stats.CraftingBonusPercentage"/> from <paramref name="player"/> and clamps to <c>0..100</c>.</summary>
    /// <param name="player">The crafting player.</param>
    /// <param name="successRate">The base or host-adjusted success rate.</param>
    /// <returns>The effective clamped success percentage.</returns>
    internal static int ApplyCraftingBonus(Player player, int successRate)
    {
        var bonus = (int)Math.Round(player.Attributes?[Attributes.Stats.CraftingBonusPercentage] ?? 0);
        return Math.Clamp(successRate + bonus, 0, 100);
    }
}
