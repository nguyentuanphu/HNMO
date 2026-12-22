// <copyright file="PricedItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// An item with durability and price, for tests.
/// </summary>
internal sealed record PricedItem : IPricedItem
{
    public ItemPriceDefinition? PriceDefinition { get; init; }

    public double Durability { get; init; }

    public int BaseDurability { get; init; }

    public int Level { get; init; }

    public int DropLevel { get; init; }

    public int Value { get; init; }

    public bool IsWearable { get; init; } = true;

    public bool IsTrainablePet { get; init; }

    public bool IsAncient { get; init; }

    public bool IsExcellent { get; init; }

    public bool IsWing { get; init; }

    public bool IsStackable { get; init; }

    public bool HasSkill { get; init; }

    public bool HasLuck { get; init; }

    public bool HasGuardianOption { get; init; }

    public int OptionLevel { get; init; }

    public int HealthRecoveryOptionLevel { get; init; }

    public int WingOptionCount { get; init; }

    public int ExcellentOptionCount { get; init; }

    public int OptionCount { get; init; }
}
