// <copyright file="TrialQuestsUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.Persistence.Initialization.PlugIns.CharacterCreated;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Skills;
using HNMO.PlugIns;

/// <summary>
/// Stops the rest of the skills which are newer than Classic 0.97d: new characters no longer get Crescent Moon Slash, Starfall
/// and Spiral Slash, and the trial quests no longer teach the fourth HNMO skill (owner, 2026-12-25).
/// </summary>
/// <remarks>
/// The plug-ins are switched off; the host can switch them on again. The quests stay in the database, because a character may have
/// one in progress: they lose their skill and are out of reach by level. A quest whose skill the host changed is left alone.
/// Characters which know a skill already keep it.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.TrialQuestsUpdatePlugIn097d_Name), Description = nameof(PlugInResources.TrialQuestsUpdatePlugIn097d_Description), ResourceType = typeof(PlugInResources))]
[Guid("6B0E2F7D-41C9-4A85-9D3E-F28A5C7B1064")]
public class TrialQuestsUpdatePlugIn097d : UpdatePlugInBase
{
    /// <summary>A level no character reaches.</summary>
    internal const int OutOfReach = short.MaxValue;

    /// <inheritdoc />
    public override string Name => PlugInResources.TrialQuestsUpdatePlugIn097d_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.TrialQuestsUpdatePlugIn097d_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 0, 30, 0, DateTimeKind.Utc);

    /// <summary>Takes the HNMO skills off the trial quests and puts these out of reach.</summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    internal static void CloseTrialQuests(GameConfiguration gameConfiguration)
    {
        var trialSkills = HnmoTrialQuestsInitializer.Trials.Select(t => (short)t.Skill).ToHashSet();
        foreach (var quest in gameConfiguration.Monsters.SelectMany(m => m.Quests).Where(q => q.Group == HnmoTrialQuestsInitializer.TrialQuestGroup))
        {
            var rewards = quest.Rewards.Where(r => r.RewardType == QuestRewardType.Skill && r.SkillReward is { } skill && trialSkills.Contains(skill.Number)).ToList();
            rewards.ForEach(r => quest.Rewards.Remove(r));
            if (rewards.Count > 0 && quest.Rewards.Count == 0)
            {
                quest.MinimumCharacterLevel = OutOfReach;
            }
        }
    }

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        NewerSkillsUpdatePlugIn097d.SwitchOff(context, gameConfiguration, typeof(AddCrescentMoonSlashForDarkKnight).GUID);
        NewerSkillsUpdatePlugIn097d.SwitchOff(context, gameConfiguration, typeof(AddStarfallForFairyElf).GUID);
        NewerSkillsUpdatePlugIn097d.SwitchOff(context, gameConfiguration, typeof(AddSpiralSlashForMagicGladiator).GUID);
        CloseTrialQuests(gameConfiguration);
        return ValueTask.CompletedTask;
    }
}
