// <copyright file="TestRateTuning.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel.Entities;

/// <summary>Lets a test change the chance of a recipe.</summary>
internal sealed class TestRateTuning : IRateTuning
{
    /// <summary>Gets the items of which the host was told.</summary>
    public List<Item> Created { get; } = [];

    /// <summary>Gets what changes the chance of a recipe. The first value is its number.</summary>
    public Func<byte, int, int> Change { get; init; } = (_, percent) => percent;

    /// <summary>Gets what is added to the chance of tickets.</summary>
    public int TicketBonus { get; init; }

    /// <inheritdoc />
    public (int Success, int LuckBonus) GetEffectiveSoulRates(Player player, int defaultSuccess, int defaultLuckBonus) => (defaultSuccess, defaultLuckBonus);

    /// <inheritdoc />
    public (double Chance, int? MaximumLevel) GetEffectiveLifeOptionSettings(Player player, double defaultChance) => (defaultChance, null);

    /// <inheritdoc />
    public int GetEffectiveCraftingRate(Player player, byte craftingNumber, int successRate) => this.Change(craftingNumber, successRate);

    /// <inheritdoc />
    public int GetEventTicketBonus(Player player) => this.TicketBonus;

    /// <inheritdoc />
    public ValueTask AnnounceCraftingAsync(Player player, Item item)
    {
        this.Created.Add(item);
        return default;
    }
}
