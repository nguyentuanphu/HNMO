// <copyright file="InitialSkillPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.CharacterCreated;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>A new character of a class knows a skill from the start.</summary>
/// <param name="classNumber">The number of the class.</param>
/// <param name="skillNumber">The number of the skill.</param>
/// <remarks>Unconfirmed: a skill which isn't in the configuration is left out without a word.</remarks>
public abstract class InitialSkillPlugInBase(byte classNumber, short skillNumber) : ICharacterCreatedPlugIn, IUsesConfiguredKind
{
    /// <inheritdoc />
    public ValueTask CharacterCreatedAsync(Player player, Character character)
    {
        if (character.CharacterClass?.Number == classNumber && this.Find(player.GameContext.Configuration) is { } skill)
        {
            var learned = player.PersistenceContext.CreateNew<SkillEntry>();
            learned.Skill = skill;
            character.LearnedSkills.Add(learned);
        }

        return default;
    }

    /// <inheritdoc />
    string? IUsesConfiguredKind.GetMissingKind(GameConfiguration configuration) => this.Find(configuration) is null ? $"skill {skillNumber}" : null;

    private Skill? Find(GameConfiguration configuration) => configuration.Skills.FirstOrDefault(x => x.Number == skillNumber);
}
