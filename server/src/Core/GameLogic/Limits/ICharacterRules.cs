// <copyright file="ICharacterRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>What a realm and its host say about characters.</summary>
public interface ICharacterRules
{
    /// <summary>Checks whether a realm has a class.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="characterClass">The class.</param>
    /// <returns><c>false</c> if it doesn't.</returns>
    bool IsClassAllowed(RealmKind realm, CharacterClass characterClass);

    /// <summary>Checks whether a realm has a map.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="map">The map.</param>
    /// <returns><c>false</c> if it doesn't.</returns>
    bool IsMapAllowed(RealmKind realm, GameMapDefinition map);

    /// <summary>Checks whether a new character may have a name.</summary>
    /// <param name="name">The name.</param>
    /// <returns><c>false</c> if it contains a banned word.</returns>
    ValueTask<bool> IsNameAllowedAsync(string name);

    /// <summary>Checks whether a character is banned. Then the player is told.</summary>
    /// <param name="player">The player.</param>
    /// <param name="character">The character.</param>
    /// <returns><c>true</c> if nobody can play it now.</returns>
    ValueTask<bool> RefuseBannedAsync(Player player, Character character);

    /// <summary>Takes back master skills which the class can't learn any more, and gives their points back.</summary>
    /// <param name="player">The player.</param>
    /// <param name="character">The character, which isn't in the world yet.</param>
    /// <returns>The task.</returns>
    ValueTask RefundMasterSkillsAsync(Player player, Character character);

    /// <summary>Gets the character with which the player comes into the world.</summary>
    /// <param name="player">The player.</param>
    /// <param name="character">The selected character.</param>
    /// <returns>The character, or the equal one which everybody plays in the arena.</returns>
    ValueTask<Character> GetPlayedCharacterAsync(Player player, Character character);
}
