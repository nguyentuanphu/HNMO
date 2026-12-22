// <copyright file="OptionEffectOfLevel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The effect of an item option at one level.
/// </summary>
/// <typeparam name="TEffect">The type of the effect.</typeparam>
/// <param name="Level">The level.</param>
/// <param name="RequiredItemLevel">The item level which is needed for the effect.</param>
/// <param name="Effect">The effect; <c>null</c> if it is the one of the option.</param>
public sealed record OptionEffectOfLevel<TEffect>(int Level, int RequiredItemLevel, TEffect? Effect)
    where TEffect : class;
