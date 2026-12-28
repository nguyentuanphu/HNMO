// <copyright file="SetsQuestsAndMixesUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.Attributes;
using HNMO.GameServer.MessageHandler.Quests;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Items;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;

/// <summary>
/// Corrects data of existing databases: the ancient sets Karis and Berserker, the missing sets of the lucky armors,
/// the points and experience of quests, the shown values of eight master skills, the rank of one master skill, and the
/// chance of an excellent option of the 3rd level wings.
/// </summary>
/// <remarks>
/// Every value is only changed when it's still the one which HNMO created, so a value the host changed is kept.
/// </remarks>
public abstract class SetsQuestsAndMixesUpdatePlugInBase : UpdatePlugInBase
{
    /// <summary>The chance (percent) that the 3rd level wings get an excellent option, except in Season 9.</summary>
    internal const byte ThirdWingsExcellentOptionChance = 10;

    private const short SeasonSixQuestGroup = 18;
    private const short EvidenceOfStrengthNumber = 4;
    private const short InfiltrationOfBarracksNumber = 5;

    /// <summary>
    /// The experience of quests of the group 18: the quest number, the old value (0 when there was no reward) and the right one.
    /// </summary>
    private static readonly (short Number, int OldValue, int NewValue)[] QuestExperience =
    [
        (76, 100000, 110000),
        (77, 100000, 110000),
        (80, 115000, 120000),
        (81, 115000, 120000),
        (88, 140000, 160000),
        (89, 140000, 160000),
        (92, 0, 140000),
        (93, 0, 140000),
        (96, 150000, 170000),
        (102, 0, 180000),
        (105, 0, 160000),
        (108, 0, 190000),
        (117, 0, 180000),
        (120, 190000, 210000),
        (126, 0, 220000),
        (129, 0, 200000),
    ];

    /// <summary>
    /// The master skills whose value formula was used as display formula, too.
    /// </summary>
    private static readonly (SkillNumber Skill, string OldFormula, string NewFormula)[] DisplayFormulas =
    [
        (SkillNumber.DefenseSuccessRateInc, $"1 + {SkillsInitializer.Formula120} / 100", SkillsInitializer.Formula120),
        (SkillNumber.MaceMastery, $"{SkillsInitializer.Formula120} / 100", SkillsInitializer.Formula120),
        (SkillNumber.SpearMastery, $"{SkillsInitializer.Formula120} / 100", SkillsInitializer.Formula120),
        (SkillNumber.SummonedMonsterStr1, SkillsInitializer.Formula6020Value, SkillsInitializer.Formula6020),
        (SkillNumber.SummonedMonsterStr2, SkillsInitializer.Formula6020Value, SkillsInitializer.Formula6020),
        (SkillNumber.FireTomeMastery, $"{SkillsInitializer.Formula181} / 100", SkillsInitializer.Formula181),
        (SkillNumber.WindTomeMastery, $"{SkillsInitializer.Formula120} / 100", SkillsInitializer.Formula120),
        (SkillNumber.LightningTomeMastery, $"{SkillsInitializer.Formula181} / 100", SkillsInitializer.Formula181),
    ];

    private readonly Func<bool> _isSeasonNine;

    /// <summary>
    /// Initializes a new instance of the <see cref="SetsQuestsAndMixesUpdatePlugInBase"/> class.
    /// </summary>
    /// <param name="isSeasonNine">Whether this instance is the Season 9 realm.</param>
    protected SetsQuestsAndMixesUpdatePlugInBase(Func<bool> isSeasonNine)
    {
        this._isSeasonNine = isSeasonNine;
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.SetsQuestsAndMixesUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SetsQuestsAndMixesUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 19, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        CorrectAncientSets(gameConfiguration);
        new AncientSets(context, gameConfiguration).AddLuckyArmorSets();
        CorrectQuestRewards(context, gameConfiguration);
        CorrectMasterSkills(gameConfiguration);
        if (!this._isSeasonNine())
        {
            SetThirdWingsExcellentOptionChance(gameConfiguration);
        }

        return ValueTask.CompletedTask;
    }

    private static void CorrectAncientSets(GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.ItemSetGroups.FirstOrDefault(set => set.Name.ValueInNeutralLanguage == "Karis") is { } karis)
        {
            foreach (var item in karis.Items.Where(i => i is { AncientSetDiscriminator: 2, ItemDefinition: { Number: 13, Group: (byte)ItemGroups.Helm or (byte)ItemGroups.Boots } }))
            {
                item.AncientSetDiscriminator = 1;
            }
        }

        var skillDamage = gameConfiguration.ItemSetGroups.FirstOrDefault(set => set.Name.ValueInNeutralLanguage == "Berserker")
            ?.Options?.PossibleOptions.FirstOrDefault(o => o.PowerUpDefinition?.TargetAttribute == Stats.SkillDamageBonus)
            ?.PowerUpDefinition?.Boost?.ConstantValue;
        if (skillDamage is { Value: 50f })
        {
            skillDamage.Value = 40f;
        }
    }

    private static void CorrectQuestRewards(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var quest in gameConfiguration.Monsters.SelectMany(m => m.Quests).Distinct())
        {
            if (quest.Group == QuestConstants.LegacyQuestGroup)
            {
                CorrectQuestPoints(quest);
            }
            else if (quest.Group == SeasonSixQuestGroup)
            {
                CorrectQuestExperience(context, quest);
            }
            else
            {
                // Other groups have the right rewards.
            }
        }
    }

    private static void CorrectQuestPoints(QuestDefinition quest)
    {
        if (quest.Number == EvidenceOfStrengthNumber)
        {
            ChangeReward(quest, QuestRewardType.LevelUpPoints, 20, 10);
        }
        else if (quest.Number == InfiltrationOfBarracksNumber)
        {
            ChangeReward(quest, QuestRewardType.LevelUpPoints, 10, 20);
        }
        else
        {
            // The other quests have the right points.
        }
    }

    private static void CorrectQuestExperience(IContext context, QuestDefinition quest)
    {
        var (_, oldValue, newValue) = QuestExperience.FirstOrDefault(q => q.Number == quest.Number);
        if (newValue == 0)
        {
            return;
        }

        if (oldValue > 0)
        {
            ChangeReward(quest, QuestRewardType.Experience, oldValue, newValue);
        }
        else if (quest.Rewards.All(r => r.RewardType != QuestRewardType.Experience))
        {
            quest.WithExperienceReward(newValue, context);
        }
        else
        {
            // The host added an own reward.
        }
    }

    private static void ChangeReward(QuestDefinition quest, QuestRewardType rewardType, int oldValue, int newValue)
    {
        foreach (var reward in quest.Rewards.Where(r => r.RewardType == rewardType && r.Value == oldValue))
        {
            reward.Value = newValue;
        }
    }

    private static void CorrectMasterSkills(GameConfiguration gameConfiguration)
    {
        foreach (var (skill, oldFormula, newFormula) in DisplayFormulas)
        {
            if (GetMasterDefinition(gameConfiguration, skill) is { } definition && definition.DisplayValueFormula == oldFormula)
            {
                definition.DisplayValueFormula = newFormula;
            }
        }

        foreach (var skill in new[] { SkillNumber.IncchanceofignoreDef, SkillNumber.IncreaseIgnoreDefChance })
        {
            if (GetMasterDefinition(gameConfiguration, skill) is { Rank: 9 } definition)
            {
                definition.Rank = 8;
            }
        }
    }

    private static MasterSkillDefinition? GetMasterDefinition(GameConfiguration gameConfiguration, SkillNumber number)
        => gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)number)?.MasterDefinition;

    private static void SetThirdWingsExcellentOptionChance(GameConfiguration gameConfiguration)
    {
        foreach (var crafting in gameConfiguration.Monsters.Where(m => m.NpcWindow == NpcWindow.ChaosMachine).SelectMany(m => m.ItemCraftings).Distinct())
        {
            if (crafting.Number == ThirdWingsLuckUpdatePlugIn.CraftingNumber && crafting.SimpleCraftingSettings is { ResultItemExcellentOptionChance: 0 } settings)
            {
                settings.ResultItemExcellentOptionChance = ThirdWingsExcellentOptionChance;
            }
        }
    }
}
