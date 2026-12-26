// <copyright file="TestCharacterGear.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using HNMO.Persistence;

/// <summary>
/// Gives a new character of a test account the same gear as a test bot of its class and level.
/// </summary>
public static class TestCharacterGear
{
    /// <summary>
    /// Gets the class a character of this level has: the second one from the level on at which players do the quest for it.
    /// </summary>
    /// <param name="characterClass">The class which players choose.</param>
    /// <param name="level">The level.</param>
    /// <returns>The class.</returns>
    public static CharacterClass GetClassOfLevel(CharacterClass characterClass, int level)
        => level >= BotProgression.ClassEvolutionLevel ? BotProgression.GetEvolutionTarget(characterClass) ?? characterClass : characterClass;

    /// <summary>
    /// Puts gear and potions on the character, and spends its points so that it can wear the gear.
    /// </summary>
    /// <param name="context">The context of the character.</param>
    /// <param name="configuration">The game settings of the season.</param>
    /// <param name="character">The character, with its class, level and empty inventory.</param>
    /// <param name="level">Its level.</param>
    /// <param name="isGearOfLevel">Whether it gets the gear of its level, instead of the simple one with which bots start.</param>
    public static void Give(IPlayerContext context, GameConfiguration configuration, Character character, int level, bool isGearOfLevel)
        => BotGenerator.GiveGear(context, configuration, character, level, isGearOfLevel);
}
