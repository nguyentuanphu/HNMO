// <copyright file="BotSkillHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Teaches bots their skills.</summary>
/// <remarks>Unconfirmed: a bot needs no scroll or orb for that, but it has to fulfil what these need. It learns no summoning.</remarks>
public static class BotSkillHandler
{
    /// <summary>Lets a bot learn all skills which a scroll or an orb could teach it now.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The task.</returns>
    public static ValueTask TryLearnSkillsAsync(BotPlayer bot) => bot.RunPersistenceExclusiveAsync(() =>
    {
        if (bot is { SkillList: { } skills, SelectedCharacter.CharacterClass: { } characterClass })
        {
            foreach (var definition in bot.GameContext.Configuration.Items)
            {
                if (definition is { IsActive: true, ItemSlot: null, Skill: { SkillType: not SkillType.SummonMonster } skill }
                    && !skills.ContainsSkill((ushort)skill.Number)
                    && (skill.QualifiedCharacters.Count == 0 || skill.QualifiedCharacters.Contains(characterClass))
                    && bot.CanWear(new TemporaryItem { Definition = definition }))
                {
                    skills.Learn(skill);
                }
            }
        }

        return default;
    });
}
