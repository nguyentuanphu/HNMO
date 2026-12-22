// <copyright file="PowerUpItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// An item with full durability in the left hand, for tests.
/// </summary>
internal sealed record PowerUpItem : IPowerUpItem
{
    public byte Slot { get; init; }

    public double Durability { get; init; } = 100;

    public int BaseDurability { get; init; } = 100;

    public int Level { get; init; }

    public int Group { get; init; }

    public int Number { get; init; }

    public int DropLevel { get; init; }

    public bool IsWearable { get; init; } = true;

    public bool IsTrainablePet { get; init; }

    public bool IsTransformationRing { get; init; }

    public bool IsAncient { get; init; }

    public bool IsExcellent { get; init; }

    public bool IsArmorPart { get; init; }

    public bool IsShield { get; init; }

    public bool IsJewelry { get; init; }

    public int FixedExcellentBonus { get; init; }

    public BonusProfile BonusProfile { get; init; } = new();

    public IReadOnlyList<BasePowerUp> BasePowerUps { get; init; } = [];

    public IReadOnlyList<PowerUpOption> Options { get; init; } = [];
}
