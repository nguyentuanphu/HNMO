// <copyright file="CharacterRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;

/// <summary>A small stand-in for the rules about characters.</summary>
/// <remarks>Missing: banned words, bans which end, and the characters of the arena.</remarks>
public sealed class CharacterRules : ICharacterRules
{
    /// <summary>Gets the instance.</summary>
    public static CharacterRules Instance { get; } = new();

    /// <inheritdoc />
    public bool IsClassAllowed(RealmKind realm, CharacterClass characterClass)
        => realm != RealmKind.Classic || characterClass.Number is 0 or 2 or 4 or 6 or 8 or 10 or 12;

    /// <inheritdoc />
    public bool IsMapAllowed(RealmKind realm, GameMapDefinition map)
        => realm != RealmKind.Classic || (map.Number == 9 ? map.Discriminator is >= 1 and <= 4 : map.Number is >= 0 and <= 16);

    /// <inheritdoc />
    public ValueTask<bool> IsNameAllowedAsync(string name) => new(true);

    /// <inheritdoc />
    public ValueTask<bool> RefuseBannedAsync(Player player, Character character)
    {
        var isBanned = character.CharacterStatus == CharacterStatus.Banned;
        if (isBanned)
        {
            var culture = PlayerMessage.Culture ?? CultureInfo.CurrentUICulture;
            player.ShowMessage(culture.TwoLetterISOLanguageName == "vi" ? "Nhân vật này đã bị khóa." : "This character is banned.");
        }

        return new(isBanned);
    }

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
