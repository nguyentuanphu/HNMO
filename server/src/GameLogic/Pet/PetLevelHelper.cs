// <copyright file="PetLevelHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Pet;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration.Items;
using org.mariuszgromada.math.mxparser;

/// <summary>
/// Helper class for pet related stuff.
/// </summary>
public static class PetLevelHelper
{
    private static readonly ConcurrentDictionary<(string, byte), uint[]> ValueResultCache = new();

    /// <summary>
    /// Gets the experience of level.
    /// </summary>
    /// <param name="petDefinition">The pet definition.</param>
    /// <param name="petLevel">The pet level.</param>
    /// <param name="maximumLevel">The maximum level.</param>
    /// <returns>The calculated experience of the specified pet level.</returns>
    public static uint GetExperienceOfPetLevel(this ItemDefinition petDefinition, byte petLevel, byte maximumLevel)
    {
        if (petLevel <= 0 || petLevel > maximumLevel)
        {
            return uint.MaxValue;
        }

        var formula = petDefinition.PetExperienceFormula;
        if (formula is null)
        {
            return uint.MaxValue;
        }

        if (ValueResultCache.TryGetValue((formula, maximumLevel), out var results))
        {
            return results[petLevel - 1];
        }

        results = new uint[maximumLevel];
        var argument = new Argument("level", 0);
        var expression = new Expression(formula);
        expression.addArguments(argument);
        for (int i = 0; i < maximumLevel; i++)
        {
            argument.setArgumentValue(i + 1);
            results[i] = (uint)expression.calculate();
        }

        ValueResultCache.TryAdd((formula, maximumLevel), results);

        return results[petLevel - 1];
    }

    /// <summary>
    /// Gets the lowest experience which a pet of this level can have.
    /// </summary>
    /// <param name="pet">The pet.</param>
    /// <returns>The experience of the current level; 0, when the level has none, like level 0.</returns>
    public static int GetMinimumPetExperience(this Item pet)
    {
        var experience = pet.Definition?.GetExperienceOfPetLevel(pet.Level, pet.Definition.MaximumItemLevel) ?? uint.MaxValue;
        return experience == uint.MaxValue ? 0 : (int)Math.Min(experience, int.MaxValue);
    }

    /// <summary>
    /// Gets the experience of a pet after it lost a tenth of it, because its durability is used up. The pet keeps its level.
    /// </summary>
    /// <param name="pet">The pet.</param>
    /// <returns>The remaining experience; never negative.</returns>
    public static int GetPetExperienceAfterLoss(this Item pet)
        => Math.Max((int)(pet.PetExperience * 0.9), pet.GetMinimumPetExperience());
}