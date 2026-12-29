// <copyright file="AddMasterPointAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Views.Character;

/// <summary>Lets a player spend points for master skills.</summary>
/// <remarks>The classic realm has no master skills. Unconfirmed: all required skills must be known at any level, and a request which isn't possible is ignored.</remarks>
public class AddMasterPointAction
{
    /// <summary>Learns a master skill, or raises its level.</summary>
    /// <param name="player">The player.</param>
    /// <param name="skillId">The number of the skill.</param>
    /// <returns>The task.</returns>
    public ValueTask AddMasterPointAsync(Player player, ushort skillId) => player.RunPersistenceExclusiveAsync(() =>
    {
        if (!Seasons.SeasonRegistry.Get(player.GameContext.Realm).SupportsMasterSkills
            || player.SelectedCharacter is not { CharacterClass: { IsMasterClass: true } characterClass } character
            || player.SkillList is not { } skills
            || player.GameContext.Configuration.Skills.FirstOrDefault(x => x.Number == skillId) is not { MasterDefinition: { } definition } skill
            || !skill.QualifiedCharacters.Contains(characterClass))
        {
            return default;
        }

        var level = skills.GetSkill(skillId)?.Level ?? 0;
        var points = PointLimits.GetMasterPoints(level, Math.Max((byte)1, definition.MinimumLevel));
        if (level + points > definition.MaximumLevel || character.MasterLevelUpPoints < points || !IsReached(skills, definition, characterClass))
        {
            return default;
        }

        character.MasterLevelUpPoints -= points;
        var learned = skills.Learn(skill, points);
        learned.Level = level + points;
        return player.InvokeViewPlugInAsync<IMasterSkillLevelChangedPlugIn>(x => x.MasterSkillLevelChangedAsync(learned));
    });

    private static bool IsReached(ISkillList skills, MasterSkillDefinition definition, CharacterClass characterClass)
        => definition.RequiredMasterSkills
            .Where(x => x.QualifiedCharacters.Count == 0 || x.QualifiedCharacters.Contains(characterClass))
            .All(x => (skills.GetSkill((ushort)x.Number)?.Level ?? 0) >= 10)
            && PointLimits.IsRankReached(
                definition.Rank,
                skills.Skills.Where(x => x.Skill?.MasterDefinition is { } other && other.Root == definition.Root && other.Rank == definition.Rank - 1).Select(x => x.Level));
}
