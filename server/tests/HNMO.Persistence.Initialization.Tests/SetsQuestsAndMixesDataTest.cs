// <copyright file="SetsQuestsAndMixesDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.Attributes;
using HNMO.GameServer.MessageHandler.Quests;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Tests the corrected data of sets, quests, master skills and mixes on new databases, and the updates which bring
/// it to existing databases of Season 6.3, Season 9, the Arena (one key) and Classic (its own key).
/// </summary>
[TestFixture]
internal class SetsQuestsAndMixesDataTest
{
    private static readonly SkillNumber[] ChangedMasterSkills =
    [
        SkillNumber.DefenseSuccessRateInc,
        SkillNumber.MaceMastery,
        SkillNumber.SpearMastery,
        SkillNumber.SummonedMonsterStr1,
        SkillNumber.SummonedMonsterStr2,
        SkillNumber.FireTomeMastery,
        SkillNumber.WindTomeMastery,
        SkillNumber.LightningTomeMastery,
    ];

    private static readonly Dictionary<short, (int Old, int New)> Experience = new()
    {
        [76] = (100000, 110000),
        [77] = (100000, 110000),
        [80] = (115000, 120000),
        [81] = (115000, 120000),
        [88] = (140000, 160000),
        [89] = (140000, 160000),
        [92] = (0, 140000),
        [93] = (0, 140000),
        [96] = (150000, 170000),
        [102] = (0, 180000),
        [105] = (0, 160000),
        [108] = (0, 190000),
        [117] = (0, 180000),
        [120] = (190000, 210000),
        [126] = (0, 220000),
        [129] = (0, 200000),
    };

    /// <summary>A new database has the right data.</summary>
    /// <param name="isClassic">Whether it's a Classic database.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task NewDatabaseHasTheRightDataAsync(bool isClassic)
    {
        var (context, gameConfiguration) = await CreateAsync(isClassic).ConfigureAwait(false);
        using var _ = context;

        AssertRightData(gameConfiguration);
        Assert.That(GetThirdWingsSettings(gameConfiguration)?.ResultItemExcellentOptionChance, isClassic ? Is.Null : Is.EqualTo(10), "Classic has no 3rd level wings");
    }

    /// <summary>The update corrects an old database, and running it again changes nothing.</summary>
    /// <param name="isClassic">Whether it's a Classic database.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task UpdateCorrectsAnOldDatabaseAsync(bool isClassic)
    {
        var (context, gameConfiguration) = await CreateAsync(isClassic).ConfigureAwait(false);
        using var _ = context;
        RestoreOldData(gameConfiguration);
        var update = CreateUpdate(isClassic, isSeasonNine: false);
        Assert.That(update.DataInitializationKey, Is.EqualTo(isClassic ? Version097d.DataInitialization.Id : VersionSeasonSix.DataInitialization.Id));
        Assert.That(update.IsMandatory, Is.True);
        var optionCount = gameConfiguration.ItemOptions.Count;

        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        AssertRightData(gameConfiguration);
        Assert.That(GetThirdWingsSettings(gameConfiguration)?.ResultItemExcellentOptionChance, isClassic ? Is.Null : Is.EqualTo(10), "Classic has no 3rd level wings");
        Assert.That(gameConfiguration.ItemOptions, Has.Count.EqualTo(optionCount + 11), "only the options of the 11 lucky sets are new");
    }

    /// <summary>On a Season 9 realm, the 3rd level wings keep the built-in chances.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonNineKeepsTheBuiltInWingChanceAsync()
    {
        var (context, gameConfiguration) = await CreateAsync(false).ConfigureAwait(false);
        using var _ = context;
        RestoreOldData(gameConfiguration);

        await CreateUpdate(isClassic: false, isSeasonNine: true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        AssertRightData(gameConfiguration);
        Assert.That(GetThirdWingsSettings(gameConfiguration)!.ResultItemExcellentOptionChance, Is.EqualTo(0));
    }

    /// <summary>Values the host changed stay.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdateKeepsTheValuesOfTheHostAsync()
    {
        var (context, gameConfiguration) = await CreateAsync(false).ConfigureAwait(false);
        using var _ = context;
        RestoreOldData(gameConfiguration);
        GetBerserkerSkillDamage(gameConfiguration).Value = 70f;
        var evidence = GetQuests(gameConfiguration, QuestConstants.LegacyQuestGroup, 4).Single().Rewards.Single(r => r.RewardType == QuestRewardType.LevelUpPoints);
        evidence.Value = 33;
        var changedExperience = GetQuests(gameConfiguration, 18, 76).First().Rewards.Single(r => r.RewardType == QuestRewardType.Experience);
        changedExperience.Value = 5;
        var ownReward = context.CreateNew<QuestReward>();
        ownReward.RewardType = QuestRewardType.Experience;
        ownReward.Value = 7;
        var questWithOwnReward = GetQuests(gameConfiguration, 18, 92).First();
        questWithOwnReward.Rewards.Add(ownReward);
        GetMaster(gameConfiguration, SkillNumber.MaceMastery).DisplayValueFormula = "level";
        GetMaster(gameConfiguration, SkillNumber.IncchanceofignoreDef).Rank = 6;
        GetThirdWingsSettings(gameConfiguration)!.ResultItemExcellentOptionChance = 25;

        await CreateUpdate(isClassic: false, isSeasonNine: false).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(GetBerserkerSkillDamage(gameConfiguration).Value, Is.EqualTo(70f));
            Assert.That(evidence.Value, Is.EqualTo(33));
            Assert.That(changedExperience.Value, Is.EqualTo(5));
            Assert.That(questWithOwnReward.Rewards.Where(r => r.RewardType == QuestRewardType.Experience).Select(r => r.Value), Is.EqualTo(new[] { 7 }));
            Assert.That(GetMaster(gameConfiguration, SkillNumber.MaceMastery).DisplayValueFormula, Is.EqualTo("level"));
            Assert.That(GetMaster(gameConfiguration, SkillNumber.IncchanceofignoreDef).Rank, Is.EqualTo(6));
            Assert.That(GetThirdWingsSettings(gameConfiguration)!.ResultItemExcellentOptionChance, Is.EqualTo(25));
        });
    }

    /// <summary>A database without the lucky armors gets no sets for them, and the update of the lucky items adds them later.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LuckySetsComeWithTheLuckyArmorsAsync()
    {
        var (context, gameConfiguration) = await CreateAsync(false).ConfigureAwait(false);
        using var _ = context;
        RemoveLuckySets(gameConfiguration);
        foreach (var armor in gameConfiguration.Items.Where(LuckyItems.IsLuckyArmor).ToList())
        {
            gameConfiguration.Items.Remove(armor);
        }

        await CreateUpdate(isClassic: false, isSeasonNine: false).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.That(GetLuckySets(gameConfiguration), Is.Empty);

        await new AddLuckyItemsUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        AssertLuckySets(gameConfiguration);
    }

    private static UpdatePlugInBase CreateUpdate(bool isClassic, bool isSeasonNine)
        => isClassic ? new SetsQuestsAndMixesUpdatePlugIn097d(() => isSeasonNine) : new SetsQuestsAndMixesUpdatePlugInSeason6(() => isSeasonNine);

    private static async Task<(IContext Context, GameConfiguration GameConfiguration)> CreateAsync(bool isClassic)
    {
        if (!isClassic)
        {
            return await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        }

        var contextProvider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var context = contextProvider.CreateNewContext();
        return (context, (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First());
    }

    private static void RestoreOldData(GameConfiguration gameConfiguration)
    {
        foreach (var item in GetSet(gameConfiguration, "Karis").Items)
        {
            item.AncientSetDiscriminator = 2;
        }

        GetBerserkerSkillDamage(gameConfiguration).Value = 50f;
        GetQuests(gameConfiguration, QuestConstants.LegacyQuestGroup, 4).Single().Rewards.Single(r => r.RewardType == QuestRewardType.LevelUpPoints).Value = 20;
        GetQuests(gameConfiguration, QuestConstants.LegacyQuestGroup, 5).Single().Rewards.Single(r => r.RewardType == QuestRewardType.LevelUpPoints).Value = 10;
        foreach (var (number, (oldValue, _)) in Experience)
        {
            foreach (var quest in GetQuests(gameConfiguration, 18, number))
            {
                var reward = quest.Rewards.Single(r => r.RewardType == QuestRewardType.Experience);
                if (oldValue == 0)
                {
                    quest.Rewards.Remove(reward);
                }
                else
                {
                    reward.Value = oldValue;
                }
            }
        }

        foreach (var definition in ChangedMasterSkills.Select(number => GetMaster(gameConfiguration, number)))
        {
            definition.DisplayValueFormula = definition.ValueFormula;
        }

        GetMaster(gameConfiguration, SkillNumber.IncchanceofignoreDef).Rank = 9;
        GetMaster(gameConfiguration, SkillNumber.IncreaseIgnoreDefChance).Rank = 9;
        if (GetThirdWingsSettings(gameConfiguration) is { } settings)
        {
            settings.ResultItemExcellentOptionChance = 0;
        }

        RemoveLuckySets(gameConfiguration);
    }

    private static void RemoveLuckySets(GameConfiguration gameConfiguration)
    {
        foreach (var set in GetLuckySets(gameConfiguration).ToList())
        {
            gameConfiguration.ItemSetGroups.Remove(set);
            gameConfiguration.ItemOptions.Remove(set.Options!);
            foreach (var item in set.Items)
            {
                item.ItemDefinition!.PossibleItemSetGroups.Remove(set);
            }
        }
    }

    private static void AssertRightData(GameConfiguration gameConfiguration)
    {
        Assert.Multiple(() =>
        {
            Assert.That(GetSet(gameConfiguration, "Karis").Items.Select(i => ((int)i.ItemDefinition!.Group, i.AncientSetDiscriminator)), Is.EquivalentTo(new[] { (7, 1), (9, 2), (11, 1) }));
            Assert.That(GetBerserkerSkillDamage(gameConfiguration).Value, Is.EqualTo(40f));
            Assert.That(GetPoints(gameConfiguration, 4), Is.EqualTo(10), "Evidence of Strength");
            Assert.That(GetPoints(gameConfiguration, 5), Is.EqualTo(20), "Infiltration of the barracks");
            foreach (var (number, (_, value)) in Experience)
            {
                var quests = GetQuests(gameConfiguration, 18, number).ToList();
                Assert.That(quests, Is.Not.Empty, $"quest {number}");
                Assert.That(
                    quests.Select(q => q.Rewards.Where(r => r.RewardType == QuestRewardType.Experience).Select(r => r.Value).ToArray()),
                    Is.All.EqualTo(new[] { value }),
                    $"quest {number}");
            }

            foreach (var number in ChangedMasterSkills)
            {
                var expected = number switch
                {
                    SkillNumber.SummonedMonsterStr1 or SkillNumber.SummonedMonsterStr2 => SkillsInitializer.Formula6020,
                    SkillNumber.FireTomeMastery or SkillNumber.LightningTomeMastery => SkillsInitializer.Formula181,
                    _ => SkillsInitializer.Formula120,
                };
                var definition = GetMaster(gameConfiguration, number);
                Assert.That(definition.DisplayValueFormula, Is.EqualTo(expected), number.ToString());
                Assert.That(definition.ValueFormula, Is.Not.EqualTo(expected), number + ": the effect itself stays");
            }

            Assert.That(GetMaster(gameConfiguration, SkillNumber.IncchanceofignoreDef).Rank, Is.EqualTo(8));
            Assert.That(GetMaster(gameConfiguration, SkillNumber.IncreaseIgnoreDefChance).Rank, Is.EqualTo(8), "the twin of the Rage Fighter");
        });
        AssertLuckySets(gameConfiguration);
        AncientSetAsserts.AssertUnique(gameConfiguration);
    }

    private static void AssertLuckySets(GameConfiguration gameConfiguration)
    {
        var sets = GetLuckySets(gameConfiguration).ToList();
        string[] names = ["Moros", "Dione", "Hades", "Ophion", "Meter", "Hegaton", "Castol", "Taros", "Nemesis", "Amis", "Trite"];
        Assert.That(sets.Select(s => s.Name.ValueInNeutralLanguage), Is.EqualTo(names));
        Assert.Multiple(() =>
        {
            for (var i = 0; i < sets.Count; i++)
            {
                var set = sets[i];
                int[] groups = i switch { 9 => [8, 9, 10, 11], 10 => [7, 8, 9, 11], _ => [7, 8, 9, 10, 11] };
                Assert.That(set.Items.Select(item => (int)item.ItemDefinition!.Group), Is.EqualTo(groups), names[i]);
                Assert.That(set.Items.Select(item => (int)item.ItemDefinition!.Number), Is.All.EqualTo(62 + i), names[i]);
                Assert.That(set.Items.Select(item => item.AncientSetDiscriminator), Is.All.EqualTo(0), "no ancient items");
                Assert.That(set.Items.Select(item => item.ItemDefinition!.PossibleItemSetGroups.Contains(set)), Is.All.True);
                Assert.That(set.MinimumItemCount, Is.EqualTo(2));
                (AttributeSystem.AttributeDefinition, float)[] options = i < 4
                    ? [(Stats.MaximumHealth, 30f), (Stats.SkillDamageBonus, 25f), (Stats.DefenseBase, 20f), (Stats.DoubleDamageChance, 0.10f), (Stats.CriticalDamageChance, 0.10f), (Stats.ExcellentDamageChance, 0.10f), (Stats.CriticalDamageBonus, 10f), (Stats.ExcellentDamageBonus, 10f)]
                    : [(Stats.MaximumHealth, 50f), (Stats.DefenseBase, 40f), (Stats.DoubleDamageChance, 0.15f), (Stats.CriticalDamageChance, 0.15f), (Stats.ExcellentDamageChance, 0.15f), (Stats.CriticalDamageBonus, 20f), (Stats.ExcellentDamageBonus, 20f), (Stats.DefenseIgnoreChance, 0.05f)];
                Assert.That(AncientSetAsserts.GetOptions(set), Is.EqualTo(options), names[i]);
            }
        });
    }

    private static IEnumerable<ItemSetGroup> GetLuckySets(GameConfiguration gameConfiguration)
        => gameConfiguration.ItemSetGroups
            .Where(set => set.AlwaysApplies && set.Items.Any(i => i.ItemDefinition is { } item && LuckyItems.IsLuckyArmor(item)))
            .OrderBy(set => set.Items.First().ItemDefinition!.Number);

    private static ItemSetGroup GetSet(GameConfiguration gameConfiguration, string name)
        => gameConfiguration.ItemSetGroups.Single(set => set.Name.ValueInNeutralLanguage == name);

    private static AttributeSystem.SimpleElement GetBerserkerSkillDamage(GameConfiguration gameConfiguration)
        => GetSet(gameConfiguration, "Berserker").Options!.PossibleOptions.Single(o => o.PowerUpDefinition!.TargetAttribute == Stats.SkillDamageBonus).PowerUpDefinition!.Boost!.ConstantValue;

    private static int GetPoints(GameConfiguration gameConfiguration, short number)
        => GetQuests(gameConfiguration, QuestConstants.LegacyQuestGroup, number).Single().Rewards.Single(r => r.RewardType == QuestRewardType.LevelUpPoints).Value;

    private static IEnumerable<QuestDefinition> GetQuests(GameConfiguration gameConfiguration, short group, short number)
        => gameConfiguration.Monsters.SelectMany(m => m.Quests).Distinct().Where(q => q.Group == group && q.Number == number);

    private static MasterSkillDefinition GetMaster(GameConfiguration gameConfiguration, SkillNumber number)
        => gameConfiguration.Skills.Single(s => s.Number == (short)number).MasterDefinition!;

    private static SimpleCraftingSettings? GetThirdWingsSettings(GameConfiguration gameConfiguration)
        => gameConfiguration.Monsters.Where(m => m.NpcWindow == NpcWindow.ChaosMachine)
            .SelectMany(m => m.ItemCraftings)
            .FirstOrDefault(c => c.Number == ThirdWingsLuckUpdatePlugIn.CraftingNumber)
            ?.SimpleCraftingSettings;
}
