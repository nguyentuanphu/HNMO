// <copyright file="CharacterRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>A small stand-in for the rules about characters.</summary>
/// <remarks>Missing: banned words, bans which end, and the characters of the arena.</remarks>
public sealed class CharacterRules : ICharacterRules
{
    /// <summary>Gets the instance.</summary>
    public static CharacterRules Instance { get; } = new();

    /// <inheritdoc />
    public bool IsClassAllowed(RealmKind realm, CharacterClass characterClass)
        => Seasons.SeasonRegistry.Get(realm).IsClassAllowed(characterClass);

    /// <inheritdoc />
    public bool IsMapAllowed(RealmKind realm, GameMapDefinition map)
        => Seasons.SeasonRegistry.Get(realm).IsMapAllowed(map);

    /// <inheritdoc />
    public ValueTask<bool> IsNameAllowedAsync(string name) => new(true);

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the points of all levels come back.</remarks>
    public async ValueTask RefundMasterSkillsAsync(Player player, Character character)
    {
        foreach (var skill in character.LearnedSkills.Where(x => x.Skill is { MasterDefinition: not null } known && !known.QualifiedCharacters.Contains(character.CharacterClass!)).ToList())
        {
            character.MasterLevelUpPoints += skill.Level;
            character.LearnedSkills.Remove(skill);
            await player.PersistenceContext.DeleteAsync(skill).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask<Character> GetPlayedCharacterAsync(Player player, Character character) => new(character);
}
