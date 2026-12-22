// <copyright file="PowerUpOption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An option of an item with its effects.
/// </summary>
/// <param name="Kind">The kind of the option.</param>
/// <param name="Level">The level of the option.</param>
/// <param name="OwnEffect">The effect of the option itself.</param>
public sealed record PowerUpOption(PowerUpOptionKind Kind, int Level, PowerUpEffect? OwnEffect)
{
    /// <summary>Gets a value indicating whether the level of the item counts instead of <see cref="Level"/>.</summary>
    public bool FollowsItemLevel { get; init; }

    /// <summary>Gets the effects by level.</summary>
    public IReadOnlyCollection<OptionEffectOfLevel<PowerUpEffect>> Levels { get; init; } = [];
}
