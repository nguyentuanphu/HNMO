// <copyright file="StarterKitPresetPlan.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Onboarding;

/// <summary>What a <see cref="StarterKitPreset"/> makes of a starter kit. Nothing is changed until somebody takes it over.</summary>
/// <param name="Preset">The preset.</param>
/// <param name="Zen">The Zen of the kit.</param>
/// <param name="Items">All items of the kit afterwards, copies of the ones which stay included.</param>
/// <param name="Added">The items which are new.</param>
/// <param name="Removed">The items which go: the potions for everybody, and armor an earlier preset added.</param>
/// <param name="Levels">The weapons and armor of which only the item level changes, with the level before.</param>
/// <param name="WithoutWeapon">The numbers of the classes for which the game data has no weapon a new character can use.</param>
/// <param name="ArmorPoints">By class number, how many stat points a new character has to spend before it can wear all of the added armor.</param>
public sealed record StarterKitPresetPlan(
    StarterKitPreset Preset,
    int Zen,
    IReadOnlyList<StarterKitItem> Items,
    IReadOnlyList<StarterKitItem> Added,
    IReadOnlyList<StarterKitItem> Removed,
    IReadOnlyList<(StarterKitItem Item, byte Before)> Levels,
    IReadOnlyList<int> WithoutWeapon,
    IReadOnlyDictionary<int, int> ArmorPoints);
