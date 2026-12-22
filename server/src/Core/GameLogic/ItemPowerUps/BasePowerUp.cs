// <copyright file="BasePowerUp.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;

/// <summary>
/// A value which every item of a kind gives to an attribute.
/// </summary>
/// <param name="Target">The attribute.</param>
/// <param name="Value">The value.</param>
/// <param name="AggregateType">How the value is added.</param>
public sealed record BasePowerUp(AttributeDefinition Target, float Value, AggregateType AggregateType = AggregateType.AddRaw)
{
    /// <summary>Gets the bonuses by item level. A level without an entry has none.</summary>
    public IReadOnlyList<(int Level, float Bonus)> LevelBonuses { get; init; } = [];

    /// <summary>Gets the bonus for an item level.</summary>
    /// <param name="itemLevel">The level.</param>
    /// <returns>The bonus.</returns>
    public float GetLevelBonus(int itemLevel) => this.LevelBonuses.FirstOrDefault(entry => entry.Level == itemLevel).Bonus;
}
