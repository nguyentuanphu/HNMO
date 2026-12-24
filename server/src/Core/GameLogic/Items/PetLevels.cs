// <copyright file="PetLevels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Items;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>What the horse and the raven need for their levels.</summary>
public static class PetLevels
{
    /// <summary>What is needed for a level which doesn't exist.</summary>
    public const long Unreachable = uint.MaxValue;

    private const byte RavenGroup = 13;
    private const short RavenNumber = 5;

    /// <summary>Gets the experience which a level needs.</summary>
    /// <param name="definition">The kind of pet.</param>
    /// <param name="level">The level.</param>
    /// <returns>The whole experience.</returns>
    /// <remarks>The stored formula only says that it's a pet which learns; the calculation is always the same.</remarks>
    public static long GetNeededExperience(ItemDefinition definition, int level)
        => !definition.IsTrainablePet() || level < 1 || level > definition.MaximumItemLevel ? Unreachable : 100L * level * level * level * (level + 10);

    /// <summary>Gets the leadership which the owner of a raven needs for its level.</summary>
    /// <param name="level">The level of the raven.</param>
    /// <returns>The leadership.</returns>
    public static int GetNeededLeadership(int level) => 185 + (15 * level);

    /// <summary>Gets the experience which is left when the durability of a pet is used up: a tenth is lost, but no level.</summary>
    /// <param name="pet">The pet.</param>
    /// <returns>The experience. As on the old server it's -1 for a pet of level 0.</returns>
    public static int GetExperienceWithoutDurability(Item pet)
        => unchecked((int)Math.Max((long)(pet.PetExperience * 0.9), GetNeededExperience(pet.Definition!, pet.Level)));

    /// <summary>Gets what each pet gets for a kill: a fifth, or a tenth for each of two.</summary>
    /// <param name="experience">The experience of the player.</param>
    /// <param name="count">The number of pets which can learn.</param>
    /// <returns>The experience of each pet.</returns>
    public static int GetShare(int experience, int count) => count switch
    {
        1 => experience / 5,
        2 => experience / 5 / 2,
        _ => 0,
    };

    /// <summary>Counts the levels for which a pet has enough experience.</summary>
    /// <param name="pet">The pet.</param>
    /// <param name="leadership">The leadership of its owner, which counts for a raven.</param>
    /// <returns>The number of levels.</returns>
    public static int CountGainedLevels(Item pet, float leadership)
    {
        var isRaven = pet.Definition is { Group: RavenGroup, Number: RavenNumber };
        var gained = 0;
        while (pet.Definition is { } definition
               && pet.Level + gained + 1 is var next
               && pet.PetExperience >= GetNeededExperience(definition, next)
               && (!isRaven || leadership >= GetNeededLeadership(next)))
        {
            gained++;
        }

        return gained;
    }
}
