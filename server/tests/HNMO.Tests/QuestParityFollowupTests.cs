// <copyright file="QuestParityFollowupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.IO.Pipelines;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Persistence.Initialization.Skills;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Nito.AsyncEx;
using BasicModel = HNMO.Persistence.BasicModel;
using DataInitialization = HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization;

/// <summary>
/// Regression tests for the #658 quest parity follow-up deliverables:
/// unified item matching (packet count, serialized level, completion check, and consumption),
/// load/import/validation limits (&lt;= 5 conditions and &lt;= 5 wire rewards),
/// <see cref="QuestDefinitionExtensions.WithItemRequirement"/> level preservation,
/// EN/VI skill-reward localization, and full lifecycle idempotency.
/// </summary>
[TestFixture]
public class QuestParityFollowupTests
{
    private static readonly ClientVersion ExtendedClientVersion = new(106, 3, ClientLanguage.Invariant);

    private static readonly ClientVersion ClassicClientVersion = new(6, 3, ClientLanguage.Invariant);

    private GameConfiguration _seasonSixConfiguration = null!;

    private GameServerContext _seasonSixServerContext = null!;

    /// <summary>
    /// Initializes a Season 6 configuration and server context once for all tests in this fixture.
    /// </summary>
    [OneTimeSetUp]
    public Task OneTimeSetUpAsync() => this.InitializeSeasonSixContextAsync();

    private async Task InitializeSeasonSixContextAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(contextProvider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        this._seasonSixConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        this._seasonSixConfiguration.RecoveryInterval = int.MaxValue;
        this._seasonSixServerContext = CreateServerContext(this._seasonSixConfiguration);
    }

    /// <summary>
    /// Disposes the shared Season 6 server context.
    /// </summary>
    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        this._seasonSixServerContext.Dispose();
    }

    /// <summary>
    /// Verifies that packet condition counting, required-item level serialization, completion validation,
    /// and inventory consumption enforce the exact same item-level matching rule across both Extended and Classic codecs.
    /// </summary>
    /// <param name="season">Client season (<c>106</c> extended, <c>6</c> classic).</param>
    [TestCase(106)]
    [TestCase(6)]
    public async Task ItemLevelRequirement_PacketCountSerializedLevelCheckAndConsume_UseOneUnifiedRuleAsync(int season)
    {
        var version = season > 100 ? ExtendedClientVersion : ClassicClientVersion;
        var knightClass = this._seasonSixConfiguration.CharacterClasses.First(c => c.Number == (byte)CharacterClassNumber.BladeKnight);
        var (player, output, character) = await this.CreateRemotePlayerAsync(knightClass, version).ConfigureAwait(false);
        try
        {
            var brokenSwordDef = this._seasonSixConfiguration.Items.First(i => i.Group == 14 && i.Number == 24);
            var npcDef = new BasicModel.MonsterDefinition { Number = 229, Designation = "Marlon" };
            var quest = new BasicModel.QuestDefinition
            {
                Group = 18,
                Number = 99,
                QuestGiver = npcDef,
            };
            quest.RequiredItems.Add(new BasicModel.QuestItemRequirement
            {
                Item = brokenSwordDef,
                MinimumNumber = 1,
                DropItemGroup = new BasicModel.DropItemGroup { ItemLevel = 1, Chance = 0.0 },
            });
            quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Experience, Value = 500 });
            npcDef.Quests.Add(quest);
            player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npcDef, player.CurrentMap!);

            var state = new BasicModel.CharacterQuestState { Group = quest.Group, ActiveQuest = quest };
            character.QuestStates.Add(state);

            // Wrong-level item (+0 when quest requires +1) must be refused on pickup, count as 0 on the wire, and refuse completion.
            var groundWrongSword = new TemporaryItem { Definition = brokenSwordDef, Level = 0, Durability = 1 };
            var wrongDrop = new DroppedItem(groundWrongSword, player.Position, player.CurrentMap!, dropper: null, owners: [player]);
            await player.CurrentMap!.AddAsync(wrongDrop).ConfigureAwait(false);
            await new PickupItemAction().PickupItemAsync(player, wrongDrop.Id).ConfigureAwait(false);
            Assert.That(player.Inventory!.Items.Where(i => Equals(i.Definition, brokenSwordDef)), Is.Empty, "Quest item pickup must reject wrong-level quest item.");

            var wrongLevelSword = player.PersistenceContext.CreateNew<Item>();
            wrongLevelSword.Definition = brokenSwordDef;
            wrongLevelSword.Level = 0;
            wrongLevelSword.Durability = 1;
            Assert.That(await player.Inventory.AddItemAsync(wrongLevelSword).ConfigureAwait(false), Is.True);

            await AssertItemConditionPacketAsync(player, output, season, quest, expectedCurrentCount: 0, expectedLevel: 1, this._seasonSixConfiguration).ConfigureAwait(false);

            await new QuestCompletionAction().CompleteQuestAsync(player, quest.Group, quest.Number).ConfigureAwait(false);
            Assert.That(state.ActiveQuest, Is.SameAs(quest), "Wrong-level item must not allow quest completion.");
            Assert.That(player.Inventory.Items, Contains.Item(wrongLevelSword));

            // Adding the matching +1 item makes the wire count 1 (not 2) and consumes only the +1 item on hand-in.
            // Broken Sword has StorageLimitPerCharacter = 1, so verify ground pickup acceptance cleanly without another Broken Sword in bag, then keep wrongLevelSword alongside it.
            await player.Inventory.RemoveItemAsync(wrongLevelSword).ConfigureAwait(false);
            var groundMatchingSword = new TemporaryItem { Definition = brokenSwordDef, Level = 1, Durability = 1 };
            var matchingDrop = new DroppedItem(groundMatchingSword, player.Position, player.CurrentMap!, dropper: null, owners: [player]);
            await player.CurrentMap.AddAsync(matchingDrop).ConfigureAwait(false);
            await new PickupItemAction().PickupItemAsync(player, matchingDrop.Id).ConfigureAwait(false);
            Assert.That(player.Inventory.Items.Count(i => Equals(i.Definition, brokenSwordDef) && i.Level == 1), Is.EqualTo(1), "Quest item pickup must accept matching-level quest item.");
            var matchingSword = player.Inventory.Items.Single(i => Equals(i.Definition, brokenSwordDef) && i.Level == 1);

            Assert.That(await player.Inventory.AddItemAsync(wrongLevelSword).ConfigureAwait(false), Is.True);
            await AssertItemConditionPacketAsync(player, output, season, quest, expectedCurrentCount: 1, expectedLevel: 1, this._seasonSixConfiguration).ConfigureAwait(false);

            await new QuestCompletionAction().CompleteQuestAsync(player, quest.Group, quest.Number).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(state.ActiveQuest, Is.Null);
                Assert.That(state.LastFinishedQuest, Is.SameAs(quest));
                Assert.That(player.Inventory.Items, Does.Not.Contain(matchingSword));
                Assert.That(player.Inventory.Items, Contains.Item(wrongLevelSword), "Wrong-level item must remain untouched after hand-in.");
            });
        }
        finally
        {
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies <see cref="QuestDefinitionExtensions.WithItemRequirement"/> preserves <c>itemLevel</c>,
    /// avoids leaving orphaned <see cref="Item"/> entities in the persistence context, avoids unintended monster drops,
    /// and enforces the level across packet counting, completion checking, and consumption.
    /// </summary>
    [Test]
    public async Task WithItemRequirement_PreservesItemLevel_AvoidsOrphanItemsAndEnforcesAtHandInAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(contextProvider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);

        using var setupContext = contextProvider.CreateNewContext();
        var config = (await setupContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var beforeOrphanItemCount = (await setupContext.GetAsync<Item>().ConfigureAwait(false)).Count();

        var npcDef = config.Monsters.First(m => m.Number == HnmoTrialQuestsInitializer.ElfSoldierNumber);
        var quest = setupContext.CreateNew<QuestDefinition>();
        quest.Group = 41;
        quest.Number = 1;
        quest.QuestGiver = npcDef;
        npcDef.Quests.Add(quest);

        quest.WithItemRequirement(14, 24, setupContext, config, itemLevel: 2, itemCount: 2);
        var requirement = quest.RequiredItems.Single();

        Assert.Multiple(() =>
        {
            Assert.That(requirement.Item?.Group, Is.EqualTo(14));
            Assert.That(requirement.Item?.Number, Is.EqualTo(24));
            Assert.That(requirement.MinimumNumber, Is.EqualTo(2));
            Assert.That(requirement.DropItemGroup, Is.Not.Null, "itemLevel > 0 must be preserved on QuestItemRequirement.DropItemGroup.");
            Assert.That(requirement.DropItemGroup!.ItemLevel, Is.EqualTo(2));
            Assert.That(requirement.DropItemGroup.Chance, Is.EqualTo(0.0), "WithItemRequirement must not synthesize non-zero monster drops.");
            Assert.That(config.DropItemGroups, Does.Contain(requirement.DropItemGroup));
        });

        var afterOrphanItemCount = (await setupContext.GetAsync<Item>().ConfigureAwait(false)).Count();
        Assert.That(afterOrphanItemCount, Is.EqualTo(beforeOrphanItemCount), "WithItemRequirement must not leave unattached Item entities in context.");

        var knightClass = config.CharacterClasses.First(c => c.Number == (byte)CharacterClassNumber.BladeKnight);
        var (player, output, character) = await this.CreateRemotePlayerAsync(knightClass, ExtendedClientVersion, config).ConfigureAwait(false);
        try
        {
            var questState = new BasicModel.CharacterQuestState { Group = quest.Group, ActiveQuest = quest };
            character.QuestStates.Add(questState);
            player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npcDef, player.CurrentMap!);

            Assert.That(character.GetQuestDropItemGroups().Contains(requirement.DropItemGroup), Is.False, "Zero-chance requirement groups must not enter drop generation.");

            var brokenSwordDef = config.Items.First(i => i.Group == 14 && i.Number == 24);
            for (var i = 0; i < 2; i++)
            {
                var wrongItem = player.PersistenceContext.CreateNew<Item>();
                wrongItem.Definition = brokenSwordDef;
                wrongItem.Level = 0;
                wrongItem.Durability = 1;
                Assert.That(await player.Inventory!.AddItemAsync(wrongItem).ConfigureAwait(false), Is.True);
            }

            await AssertItemConditionPacketAsync(player, output, 106, quest, expectedCurrentCount: 0, expectedLevel: 2, config).ConfigureAwait(false);
            await new QuestCompletionAction().CompleteQuestAsync(player, quest.Group, quest.Number).ConfigureAwait(false);
            Assert.That(questState.ActiveQuest, Is.SameAs(quest));

            for (var i = 0; i < 2; i++)
            {
                var rightItem = player.PersistenceContext.CreateNew<Item>();
                rightItem.Definition = brokenSwordDef;
                rightItem.Level = 2;
                rightItem.Durability = 1;
                Assert.That(await player.Inventory!.AddItemAsync(rightItem).ConfigureAwait(false), Is.True);
            }

            await AssertItemConditionPacketAsync(player, output, 106, quest, expectedCurrentCount: 2, expectedLevel: 2, config).ConfigureAwait(false);
            await new QuestCompletionAction().CompleteQuestAsync(player, quest.Group, quest.Number).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                var brokenSwords = player.Inventory!.Items.Where(i => Equals(i.Definition, brokenSwordDef)).ToList();
                Assert.That(questState.ActiveQuest, Is.Null);
                Assert.That(brokenSwords, Has.Count.EqualTo(2));
                Assert.That(brokenSwords.All(i => i.Level == 0), Is.True);
            });
        }
        finally
        {
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies that all built-in Season 6 quests respect the 5-condition and 5-wire-reward caps,
    /// and that load (<see cref="GameConfigurationDataSource"/>), import (<see cref="BackupService.RestoreBackupAsync"/>),
    /// and model validation reject quest definitions with more than 5 conditions or more than 5 wire rewards.
    /// </summary>
    [Test]
    public async Task LoadImportAndModelValidation_RejectQuestsOverFiveConditionsOrFiveWireRewardsAsync()
    {
        var baseProvider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(baseProvider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);

        // Built-in Season 6 data loads cleanly under validation.
        var validDataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, baseProvider);
        var loadedValid = await validDataSource.GetOwnerAsync().ConfigureAwait(false);
        Assert.That(loadedValid, Is.Not.Null);

        // Adding 5 conditions (2 items + 3 kills) and 5 wire rewards + 2 non-wire rewards is allowed across load, import, and DataAnnotations.
        var boundaryOkProvider = await CreateInitializedProviderWithCustomQuestAsync(
            itemRequirements: 2,
            killRequirements: 3,
            wireRewards: 5,
            nonWireRewards: 2).ConfigureAwait(false);
        var okDataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, boundaryOkProvider);
        Assert.That(await okDataSource.GetOwnerAsync().ConfigureAwait(false), Is.Not.Null);

        using var okBackup = new MemoryStream();
        await new BackupService(boundaryOkProvider, CreateAdminUserRepositoryMock()).CreateBackupAsync(okBackup).ConfigureAwait(false);
        okBackup.Position = 0;
        var okRestoreTarget = new InMemoryPersistenceContextProvider();
        await new BackupService(okRestoreTarget, CreateAdminUserRepositoryMock()).RestoreBackupAsync(okBackup).ConfigureAwait(false);
        using (var targetCtx = okRestoreTarget.CreateNewContext())
        {
            Assert.That((await targetCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Count(), Is.EqualTo(1));
        }

        // EnumExtensions.Convert and QuestDefinitionValidation.IsWireReward must agree on every reward type.
        Assert.Multiple(() =>
        {
            foreach (var rewardType in Enum.GetValues<QuestRewardType>())
            {
                var wireType = HNMO.GameServer.RemoteView.Quest.EnumExtensions.Convert(rewardType);
                Assert.That(
                    QuestDefinitionValidation.IsWireReward(rewardType),
                    Is.EqualTo(wireType != RewardType.None),
                    $"Mismatch between IsWireReward and EnumExtensions.Convert for {rewardType}.");
            }
        });

        // Over-limit conditions (3 items + 3 kills = 6 > 5) must fail load, backup import, and model validation.
        await AssertRejectedOnAllPathsAsync(itemRequirements: 3, killRequirements: 3, wireRewards: 1, nonWireRewards: 0).ConfigureAwait(false);

        // Over-limit items alone (6 > 5) must fail load, backup import, and model validation.
        await AssertRejectedOnAllPathsAsync(itemRequirements: 6, killRequirements: 0, wireRewards: 1, nonWireRewards: 0).ConfigureAwait(false);

        // Over-limit wire rewards (6 > 5) must fail load, backup import, and model validation.
        await AssertRejectedOnAllPathsAsync(itemRequirements: 1, killRequirements: 0, wireRewards: 6, nonWireRewards: 0).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies EN and VI localization text for skill quest rewards:
    /// <see cref="HNMO.DataModel.Configuration.Quests.QuestReward.ToString"/> formats <c>Skill: ...</c> / <c>Kỹ năng: ...</c> cleanly in both UI cultures,
    /// Group 40 trial quests use proper Vietnamese (<c>Thử thách ...</c>, not <c>Dùng thử ...</c>),
    /// and <see cref="QuestCompletionAction"/> emits the localized <see cref="PlayerMessage.SkillLearned"/> message.
    /// </summary>
    [Test]
    public async Task SkillRewardLocalization_EnAndViTextsAndMessages_AreConsistentAndCompleteAsync()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var trialQuests = this._seasonSixConfiguration.Monsters
                .Single(m => m.Number == HnmoTrialQuestsInitializer.ElfSoldierNumber)
                .Quests
                .Where(q => q.Group == HnmoTrialQuestsInitializer.TrialQuestGroup)
                .ToList();
            Assert.That(trialQuests, Is.Not.Empty);

            var en = CultureInfo.GetCultureInfo("en");
            var vi = CultureInfo.GetCultureInfo("vi");

            foreach (var quest in trialQuests)
            {
                var enName = quest.Name.GetTranslation(en);
                var viName = quest.Name.GetTranslation(vi);
                Assert.Multiple(() =>
                {
                    Assert.That(enName, Does.StartWith("Trial of the "));
                    Assert.That(viName, Does.Contain("Thử thách"));
                    Assert.That(viName, Does.Not.Contain("Dùng thử"), $"Vietnamese translation for '{enName}' still uses 'Dùng thử'.");
                });
            }

            // QuestReward.ToString() must obey CurrentUICulture for both label and skill name even if CurrentCulture is different.
            var dkTrialReward = trialQuests
                .SelectMany(q => q.Rewards)
                .First(r => r.RewardType == QuestRewardType.Skill && r.SkillReward?.Number == (short)SkillNumber.KnightCharge);
            var skill = dkTrialReward.SkillReward!;

            CultureInfo.CurrentCulture = en;
            CultureInfo.CurrentUICulture = en;
            var enSummary = dkTrialReward.ToString();

            CultureInfo.CurrentCulture = en;
            CultureInfo.CurrentUICulture = vi;
            var viSummary = dkTrialReward.ToString();

            Assert.Multiple(() =>
            {
                Assert.That(enSummary, Is.EqualTo($"Skill: {skill.Name.GetTranslation(en)}"));
                Assert.That(viSummary, Is.EqualTo($"Kỹ năng: {skill.Name.GetTranslation(vi)}"));
            });
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }

        // Turning in a skill reward quest sends localized SkillLearned blue message in both EN and VI.
        foreach (var cultureCode in new[] { "en", "vi" })
        {
            var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            player.Culture = CultureInfo.GetCultureInfo(cultureCode);

            var skillMock = new Mock<Skill>();
            skillMock.SetupAllProperties();
            skillMock.Setup(s => s.QualifiedCharacters).Returns([player.SelectedCharacter!.CharacterClass!]);
            var skill = skillMock.Object;
            skill.Number = (short)SkillNumber.KnightCharge;
            skill.Name = new LocalizedString("Charge||vi=Xung Kích");
            skill.SkillType = SkillType.DirectHit;
            player.GameContext.Configuration.Skills.Add(skill);

            var npcDef = new BasicModel.MonsterDefinition { Number = 257, Designation = "Elf Soldier" };
            var quest = new BasicModel.QuestDefinition
            {
                Group = HnmoTrialQuestsInitializer.TrialQuestGroup,
                Number = 1,
                QuestGiver = npcDef,
            };
            quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Skill, Value = 1, SkillReward = skill });
            npcDef.Quests.Add(quest);
            player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npcDef, player.CurrentMap!);

            var state = new BasicModel.CharacterQuestState { Group = quest.Group, ActiveQuest = quest };
            Mock.Get(player.SelectedCharacter).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState> { state });

            await new QuestCompletionAction().CompleteQuestAsync(player, quest.Group, quest.Number).ConfigureAwait(false);

            var expectedSkillName = skill.Name.GetTranslation(player.Culture)!;
            var expectedMessage = string.Format(
                player.Culture,
                PlayerMessage.ResourceManager.GetString(nameof(PlayerMessage.SkillLearned), player.Culture)!,
                expectedSkillName);

            Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(
                v => v.ShowMessageAsync(expectedMessage, MessageType.BlueNormal),
                Times.Once);
        }
    }

    /// <summary>
    /// Verifies the full quest lifecycle (accept -> kill progress -> item hand-in -> duplicate hand-in rejection)
    /// across persisted <see cref="InMemoryPersistenceContextProvider"/> contexts without duplicate rewards or item consumption.
    /// </summary>
    [Test]
    public async Task FullLifecycleAndDuplicateHandIn_ConsumesOnceGrantsOnceAndRejectsDuplicatesAsync()
    {
        var knightClass = this._seasonSixConfiguration.CharacterClasses.First(c => c.Number == (byte)CharacterClassNumber.BladeKnight);
        var (player, _, character) = await this.CreateRemotePlayerAsync(knightClass, ExtendedClientVersion).ConfigureAwait(false);
        try
        {
            var spiderDef = this._seasonSixConfiguration.Monsters.First(m => m.Number == 3);
            var brokenSwordDef = this._seasonSixConfiguration.Items.First(i => i.Group == 14 && i.Number == 24);
            var npcDef = this._seasonSixConfiguration.Monsters.First(m => m.Number == 257);

            var killReq = new BasicModel.QuestMonsterKillRequirement { Monster = spiderDef, MinimumNumber = 3 };
            var itemReq = new BasicModel.QuestItemRequirement
            {
                Item = brokenSwordDef,
                MinimumNumber = 1,
                DropItemGroup = new BasicModel.DropItemGroup { ItemLevel = 1, Chance = 0.0 },
            };
            var quest = new BasicModel.QuestDefinition
            {
                Group = 18,
                Number = 77,
                QuestGiver = npcDef,
            };
            quest.RequiredMonsterKills.Add(killReq);
            quest.RequiredItems.Add(itemReq);
            quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Experience, Value = 1500 });
            quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Money, Value = 5000 });
            npcDef.Quests.Add(quest);
            player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npcDef, player.CurrentMap!);

            var questState = new BasicModel.CharacterQuestState { Group = quest.Group, ActiveQuest = quest };
            character.QuestStates.Add(questState);

            var spider = new HNMO.GameLogic.NPC.Monster(
                new BasicModel.MonsterSpawnArea(),
                spiderDef,
                player.CurrentMap!,
                NullDropGenerator.Instance,
                new HNMO.GameLogic.NPC.BasicMonsterIntelligence(),
                player.GameContext.PlugInManager,
                player.GameContext.PathFinderPool);
            var killPlugIn = new QuestMonsterKillCountPlugIn();
            for (var k = 0; k < 4; k++)
            {
                await killPlugIn.AttackableGotKilledAsync(spider, player).ConfigureAwait(false);
            }

            Assert.That(questState.RequirementStates.Single().KillCount, Is.EqualTo(3));

            var wrongSword = player.PersistenceContext.CreateNew<Item>();
            wrongSword.Definition = brokenSwordDef;
            wrongSword.Level = 0;
            wrongSword.Durability = 1;
            wrongSword.ItemSlot = 12;
            var extraValidSword = player.PersistenceContext.CreateNew<Item>();
            extraValidSword.Definition = brokenSwordDef;
            extraValidSword.Level = 1;
            extraValidSword.Durability = 1;
            extraValidSword.ItemSlot = 14;
            var turnedInSword = player.PersistenceContext.CreateNew<Item>();
            turnedInSword.Definition = brokenSwordDef;
            turnedInSword.Level = 1;
            turnedInSword.Durability = 1;
            turnedInSword.ItemSlot = 16;

            Assert.That(await player.Inventory!.AddItemAsync(wrongSword).ConfigureAwait(false), Is.True);
            Assert.That(await player.Inventory.AddItemAsync(turnedInSword).ConfigureAwait(false), Is.True);
            Assert.That(await player.Inventory.AddItemAsync(extraValidSword).ConfigureAwait(false), Is.True);

            var expBefore = character.Experience;
            var moneyBefore = player.Money;

            var completionAction = new QuestCompletionAction();
            await completionAction.CompleteQuestAsync(player, quest.Group, quest.Number).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(questState.ActiveQuest, Is.Null);
                Assert.That(questState.LastFinishedQuest, Is.SameAs(quest));
                Assert.That(questState.RequirementStates, Is.Empty);
                Assert.That(character.Experience, Is.EqualTo(expBefore + 1500));
                Assert.That(player.Money, Is.EqualTo(moneyBefore + 5000));
                Assert.That(player.Inventory.Items.Count(i => Equals(i.Definition, brokenSwordDef)), Is.EqualTo(2));
                Assert.That(player.Inventory.Items, Contains.Item(wrongSword));
            });

            // Duplicate hand-in must be rejected idempotently with zero extra rewards and zero extra item consumption.
            await completionAction.CompleteQuestAsync(player, quest.Group, quest.Number).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(questState.ActiveQuest, Is.Null);
                Assert.That(questState.LastFinishedQuest, Is.SameAs(quest));
                Assert.That(character.Experience, Is.EqualTo(expBefore + 1500));
                Assert.That(player.Money, Is.EqualTo(moneyBefore + 5000));
                Assert.That(player.Inventory.Items.Count(i => Equals(i.Definition, brokenSwordDef)), Is.EqualTo(2));
                Assert.That(player.Inventory.Items, Contains.Item(wrongSword));
            });
        }
        finally
        {
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }

    private static async ValueTask AssertRejectedOnAllPathsAsync(
        int itemRequirements,
        int killRequirements,
        int wireRewards,
        int nonWireRewards)
    {
        var invalidProvider = await CreateInitializedProviderWithCustomQuestAsync(
            itemRequirements,
            killRequirements,
            wireRewards,
            nonWireRewards).ConfigureAwait(false);

        // 1. Load validation (GameConfigurationDataSource.GetOwnerAsync).
        var dataSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, invalidProvider);
        Assert.ThrowsAsync<InvalidOperationException>(async () => await dataSource.GetOwnerAsync().ConfigureAwait(false));

        // 2. Import validation (BackupService.RestoreBackupAsync) must fail before persisting GameConfiguration.
        using var invalidBackup = new MemoryStream();
        await new BackupService(invalidProvider, CreateAdminUserRepositoryMock()).CreateBackupAsync(invalidBackup).ConfigureAwait(false);
        invalidBackup.Position = 0;
        var restoreTarget = new InMemoryPersistenceContextProvider();
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await new BackupService(restoreTarget, CreateAdminUserRepositoryMock()).RestoreBackupAsync(invalidBackup).ConfigureAwait(false));
        using (var targetCtx = restoreTarget.CreateNewContext())
        {
            Assert.That(await targetCtx.GetAsync<GameConfiguration>().ConfigureAwait(false), Is.Empty, "Failed import must not leave GameConfiguration persisted.");
        }

        // 3. Model/Admin validation (Validator.TryValidateObject).
        using var inspectCtx = invalidProvider.CreateNewContext();
        var config = (await inspectCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var offendingQuest = config.Monsters.SelectMany(m => m.Quests).First(q => q.Group == 99);
        var validationResults = new List<ValidationResult>();
        var isValid = Validator.TryValidateObject(offendingQuest, new ValidationContext(offendingQuest), validationResults, validateAllProperties: true);
        Assert.That(isValid, Is.False, "Validator.TryValidateObject must reject over-limit quest definitions.");
    }

    private static async ValueTask<InMemoryPersistenceContextProvider> CreateInitializedProviderWithCustomQuestAsync(
        int itemRequirements,
        int killRequirements,
        int wireRewards,
        int nonWireRewards)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(provider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);

        using var ctx = provider.CreateNewContext();
        var config = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var npc = config.Monsters.First(m => m.Number == HnmoTrialQuestsInitializer.ElfSoldierNumber);
        var chaos = config.Items.First(i => i.Group == 12 && i.Number == 15);
        var spider = config.Monsters.First(m => m.Number == 3);
        var skill = config.Skills.First();

        var quest = ctx.CreateNew<QuestDefinition>();
        quest.Group = 99;
        quest.Number = 1;
        quest.Name = "Limit Check Quest";
        quest.QuestGiver = npc;

        for (var i = 0; i < itemRequirements; i++)
        {
            var req = ctx.CreateNew<QuestItemRequirement>();
            req.Item = chaos;
            req.MinimumNumber = 1;
            quest.RequiredItems.Add(req);
        }

        for (var i = 0; i < killRequirements; i++)
        {
            var kill = ctx.CreateNew<QuestMonsterKillRequirement>();
            kill.Monster = spider;
            kill.MinimumNumber = 1;
            quest.RequiredMonsterKills.Add(kill);
        }

        for (var r = 0; r < wireRewards; r++)
        {
            var rew = ctx.CreateNew<HNMO.DataModel.Configuration.Quests.QuestReward>();
            rew.RewardType = QuestRewardType.Experience;
            rew.Value = 100 + r;
            quest.Rewards.Add(rew);
        }

        for (var r = 0; r < nonWireRewards; r++)
        {
            var rew = ctx.CreateNew<HNMO.DataModel.Configuration.Quests.QuestReward>();
            rew.RewardType = r % 2 == 0 ? QuestRewardType.Skill : QuestRewardType.Attribute;
            rew.Value = 1;
            if (rew.RewardType == QuestRewardType.Skill)
            {
                rew.SkillReward = skill;
            }

            quest.Rewards.Add(rew);
        }

        npc.Quests.Add(quest);
        await ctx.SaveChangesAsync().ConfigureAwait(false);
        return provider;
    }

    private static IAdminUserRepository CreateAdminUserRepositoryMock()
    {
        var mock = new Mock<IAdminUserRepository>();
        mock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        return mock.Object;
    }

    private static async ValueTask AssertItemConditionPacketAsync(
        RemotePlayer player,
        MemoryStream output,
        int season,
        QuestDefinition quest,
        uint expectedCurrentCount,
        byte expectedLevel,
        GameConfiguration configuration)
    {
        var rawPacket = await CaptureSingleQuestPacketAsync(
            player,
            output,
            QuestProgress.SubCode,
            () => player.ViewPlugIns.GetPlugIn<IQuestProgressPlugIn>()!.ShowQuestProgressAsync(quest, true)).ConfigureAwait(false);

        if (season > 100)
        {
            QuestProgressExtended packet = rawPacket.AsMemory();
            Assert.That(packet.ConditionCount, Is.EqualTo(1));
            var condition = packet.GetQuestConditionExtended(0);
            Assert.That(condition.Type, Is.EqualTo(ConditionType.Item));
            Assert.That(condition.CurrentCount, Is.EqualTo(expectedCurrentCount));
            var deserialized = player.ItemSerializer.DeserializeItem(condition.RequiredItemData, configuration, player.PersistenceContext);
            Assert.That(deserialized.Level, Is.EqualTo(expectedLevel));
        }
        else
        {
            QuestProgress packet = rawPacket.AsMemory();
            Assert.That(packet.ConditionCount, Is.EqualTo(1));
            var condition = packet.GetQuestCondition(0);
            Assert.That(condition.Type, Is.EqualTo(ConditionType.Item));
            Assert.That(condition.CurrentCount, Is.EqualTo(expectedCurrentCount));
            var deserialized = player.ItemSerializer.DeserializeItem(condition.RequiredItemData, configuration, player.PersistenceContext);
            Assert.That(deserialized.Level, Is.EqualTo(expectedLevel));
        }
    }

    private static async ValueTask<byte[]> CaptureSingleQuestPacketAsync(
        RemotePlayer player,
        MemoryStream output,
        byte expectedSubCode,
        Func<ValueTask> action)
    {
        output.SetLength(0);
        output.Position = 0;
        await action().ConfigureAwait(false);
        await player.Connection!.Output.FlushAsync().ConfigureAwait(false);

        var data = output.ToArray();
        var packets = new List<byte[]>();
        var offset = 0;
        while (offset < data.Length)
        {
            var length = data[offset] is 0xC1 or 0xC3
                ? data[offset + 1]
                : (data[offset + 1] << 8) | data[offset + 2];
            packets.Add(data[offset..(offset + length)]);
            offset += length;
        }

        return packets.Single(p =>
            (p[0] is 0xC1 or 0xC3 && p.Length >= 4 && p[2] == 0xF6 && p[3] == expectedSubCode)
            || (p[0] is 0xC2 or 0xC4 && p.Length >= 5 && p[3] == 0xF6 && p[4] == expectedSubCode));
    }

    private async ValueTask<(RemotePlayer Player, MemoryStream Output, Character Character)> CreateRemotePlayerAsync(
        CharacterClass characterClass,
        ClientVersion clientVersion,
        GameConfiguration? overrideConfig = null)
    {
        var output = new MemoryStream();
        var writer = PipeWriter.Create(output, new StreamPipeWriterOptions(leaveOpen: true));
        var connection = new Mock<IConnection>();
        connection.SetupGet(c => c.Connected).Returns(true);
        connection.SetupGet(c => c.Output).Returns(writer);
        connection.SetupGet(c => c.OutputLock).Returns(new AsyncLock());

        var gameContext = overrideConfig is null
            ? this._seasonSixServerContext
            : CreateServerContext(overrideConfig);

        var config = gameContext.Configuration;
        var player = new RemotePlayer(gameContext, connection.Object, clientVersion);
        using var setupContext = gameContext.PersistenceContextProvider.CreateNewContext();
        var account = setupContext.CreateNew<Account>();
        account.LoginName = $"followup_{Guid.NewGuid():N}";
        var character = setupContext.CreateNew<Character>();
        character.Name = $"Char_{Guid.NewGuid():N}"[..10];
        character.CharacterClass = characterClass;
        var startMap = config.Maps.First(m => m.Number == 0);
        character.CurrentMap = startMap;
        var spawnGate = startMap.ExitGates.FirstOrDefault(g => g.IsSpawnGate);
        character.PositionX = spawnGate?.X1 ?? 135;
        character.PositionY = spawnGate?.Y1 ?? 130;
        character.Inventory = setupContext.CreateNew<ItemStorage>();

        foreach (var attrDef in characterClass.StatAttributes)
        {
            character.Attributes.Add(setupContext.CreateNew<StatAttribute>(attrDef.Attribute!, attrDef.BaseValue));
        }

        account.Characters.Add(character);
        player.Account = account;

        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        return (player, output, character);
    }

    private static GameServerContext CreateServerContext(GameConfiguration configuration)
    {
        configuration.RecoveryInterval = int.MaxValue;
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        plugInManager.DiscoverAndRegisterPlugInsOf<IViewPlugIn>();
        var mapInitializer = new MapInitializer(configuration, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var serverConfig = new BasicModel.GameServerConfiguration();
        foreach (var map in configuration.Maps)
        {
            serverConfig.Maps.Add(map);
        }

        var gameContext = new GameServerContext(
            new BasicModel.GameServerDefinition
            {
                GameConfiguration = configuration,
                ServerConfiguration = serverConfig,
                ExperienceRate = 1.0f,
            },
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }
}
