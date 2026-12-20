// <copyright file="QuestParityFollowupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.ComponentModel.DataAnnotations;
using System.ComponentModel.Design;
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
using HNMO.GameServer.MessageHandler.Quests;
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
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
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
    /// Verifies that <see cref="BackupService.RestoreBackupAsync"/> and model validation reject quest definitions
    /// over 5 conditions or 5 wire rewards in both English and Vietnamese, while loading via
    /// <see cref="GameConfigurationDataSource"/> logs a warning without crashing.
    /// </summary>
    [Test]
    public async Task LoadImportAndModelValidation_RejectQuestsOverFiveConditionsOrFiveWireRewardsAsync()
    {
        var baseProvider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(baseProvider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);

        // Built-in Season 6 data loads cleanly under validation with zero warnings.
        var validLogger = new CapturingLogger<GameConfigurationDataSource>();
        var validDataSource = new GameConfigurationDataSource(validLogger, baseProvider);
        var loadedValid = await validDataSource.GetOwnerAsync().ConfigureAwait(false);
        Assert.That(loadedValid, Is.Not.Null);
        Assert.That(validLogger.Warnings, Is.Empty);

        // Adding 5 conditions (2 items + 3 kills) and 5 wire rewards + 2 non-wire rewards is allowed across load, import, and DataAnnotations.
        var boundaryOkProvider = await CreateInitializedProviderWithCustomQuestAsync(
            itemRequirements: 2,
            killRequirements: 3,
            wireRewards: 5,
            nonWireRewards: 2).ConfigureAwait(false);
        var okLogger = new CapturingLogger<GameConfigurationDataSource>();
        var okDataSource = new GameConfigurationDataSource(okLogger, boundaryOkProvider);
        Assert.That(await okDataSource.GetOwnerAsync().ConfigureAwait(false), Is.Not.Null);
        Assert.That(okLogger.Warnings, Is.Empty);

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

        // Over-limit conditions (3 items + 3 kills = 6 > 5) must warn on load and fail backup import and model validation in EN and VI.
        await AssertRejectedOnAllPathsAsync(itemRequirements: 3, killRequirements: 3, wireRewards: 1, nonWireRewards: 0).ConfigureAwait(false);

        // Over-limit items alone (6 > 5) must warn on load and fail backup import and model validation in EN and VI.
        await AssertRejectedOnAllPathsAsync(itemRequirements: 6, killRequirements: 0, wireRewards: 1, nonWireRewards: 0).ConfigureAwait(false);

        // Over-limit wire rewards (6 > 5) must warn on load and fail backup import and model validation in EN and VI.
        await AssertRejectedOnAllPathsAsync(itemRequirements: 1, killRequirements: 0, wireRewards: 6, nonWireRewards: 0).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies that an already-stored <see cref="GameConfiguration"/> with an oversized quest (more than 5 conditions
    /// and/or more than 5 wire rewards) still loads cleanly on startup/upgrade, logs an English warning per bad quest
    /// naming the quest and its actual counts, keeps all other quests working, and truncates wire packets to 5 entries.
    /// </summary>
    [Test]
    public async Task Load_StoredConfigWithOversizedQuest_LogsWarningAndKeepsQuestsWorkingAsync()
    {
        var provider = await CreateInitializedProviderWithCustomQuestAsync(
            itemRequirements: 3,
            killRequirements: 3,
            wireRewards: 6,
            nonWireRewards: 1,
            questName: "Host Oversized Quest").ConfigureAwait(false);

        using (var setupCtx = provider.CreateNewContext())
        {
            var cfg = (await setupCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            var marlon = cfg.Monsters.First(m => m.Number == 229);
            var spider = cfg.Monsters.First(m => m.Number == 3);
            var oversizedLegacy = setupCtx.CreateNew<QuestDefinition>();
            oversizedLegacy.Group = QuestConstants.LegacyQuestGroup;
            oversizedLegacy.Number = 77;
            oversizedLegacy.Name = "Oversized Legacy Quest";
            oversizedLegacy.QuestGiver = marlon;
            for (var i = 0; i < 6; i++)
            {
                var kill = setupCtx.CreateNew<QuestMonsterKillRequirement>();
                kill.Monster = spider;
                kill.MinimumNumber = i + 1;
                oversizedLegacy.RequiredMonsterKills.Add(kill);
            }

            marlon.Quests.Add(oversizedLegacy);
            await setupCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var logger = new CapturingLogger<GameConfigurationDataSource>();
        var dataSource = new GameConfigurationDataSource(logger, provider);
        var loaded = (GameConfiguration)await dataSource.GetOwnerAsync().ConfigureAwait(false);

        Assert.That(loaded, Is.Not.Null);
        Assert.That(logger.Warnings, Has.Count.EqualTo(2));

        var customWarning = logger.Warnings.Single(w => w.Contains("Host Oversized Quest", StringComparison.Ordinal));
        var legacyWarning = logger.Warnings.Single(w => w.Contains("Oversized Legacy Quest", StringComparison.Ordinal));
        Assert.Multiple(() =>
        {
            Assert.That(customWarning, Does.Contain("6"));
            Assert.That(customWarning, Does.Contain("(99, 1)"));
            Assert.That(legacyWarning, Does.Contain("6"));
            Assert.That(legacyWarning, Does.Contain("(0, 77)"));
        });

        // Other quests and truncated wire packets for the oversized quest still work without throwing.
        var elfSoldier = loaded.Monsters.Single(m => m.Number == HnmoTrialQuestsInitializer.ElfSoldierNumber);
        var oversizedQuest = elfSoldier.Quests.Single(q => q.Group == 99 && q.Number == 1);
        var validTrialQuest = elfSoldier.Quests.First(q => q.Group == HnmoTrialQuestsInitializer.TrialQuestGroup);
        var knightClass = loaded.CharacterClasses.First(c => c.Number == (byte)CharacterClassNumber.BladeKnight);

        foreach (var version in new[] { ExtendedClientVersion, ClassicClientVersion })
        {
            var (player, output, character) = await this.CreateRemotePlayerAsync(knightClass, version, loaded).ConfigureAwait(false);
            try
            {
                var customState = new BasicModel.CharacterQuestState { Group = oversizedQuest.Group, ActiveQuest = oversizedQuest };
                character.QuestStates.Add(customState);

                var progressData = await CaptureSingleQuestPacketAsync(
                    player,
                    output,
                    version.Season > 100 ? QuestProgressExtended.SubCode : QuestProgress.SubCode,
                    () => player.ViewPlugIns.GetPlugIn<IQuestProgressPlugIn>()!.ShowQuestProgressAsync(oversizedQuest, true)).ConfigureAwait(false);

                if (version.Season > 100)
                {
                    QuestProgressExtended progress = progressData.AsMemory();
                    Assert.That(progress.ConditionCount, Is.EqualTo(QuestDefinitionValidation.MaximumWireConditions));
                    Assert.That(progress.RewardCount, Is.EqualTo(QuestDefinitionValidation.MaximumWireRewards));
                }
                else
                {
                    QuestProgress progress = progressData.AsMemory();
                    Assert.That(progress.ConditionCount, Is.EqualTo(QuestDefinitionValidation.MaximumWireConditions));
                    Assert.That(progress.RewardCount, Is.EqualTo(QuestDefinitionValidation.MaximumWireRewards));
                }

                // Legacy 6-kill quest dialog truncates cleanly to 5 monster slots instead of overflowing.
                var marlonQuest = loaded.Monsters.First(m => m.Number == 229).Quests.Single(q => q.Group == QuestConstants.LegacyQuestGroup && q.Number == 77);
                character.QuestStates.Add(new BasicModel.CharacterQuestState { Group = QuestConstants.LegacyQuestGroup, ActiveQuest = marlonQuest });
                Assert.DoesNotThrowAsync(async () =>
                    await player.ViewPlugIns.GetPlugIn<ILegacyQuestStateDialogPlugIn>()!.ShowAsync().ConfigureAwait(false));

                // Other valid quests continue working cleanly.
                var trialState = new BasicModel.CharacterQuestState { Group = validTrialQuest.Group, ActiveQuest = validTrialQuest };
                character.QuestStates.Add(trialState);
                await CaptureSingleQuestPacketAsync(
                    player,
                    output,
                    version.Season > 100 ? QuestProgressExtended.SubCode : QuestProgress.SubCode,
                    () => player.ViewPlugIns.GetPlugIn<IQuestProgressPlugIn>()!.ShowQuestProgressAsync(validTrialQuest, true)).ConfigureAwait(false);
            }
            finally
            {
                await player.DisconnectAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Verifies that applying an unrelated configuration update during an upgrade does not crash when an existing
    /// database already contains a pre-existing over-limit quest.
    /// </summary>
    [Test]
    public async Task ApplyUpdates_ExistingConfigWithOversizedQuest_DoesNotCrashUpgradeAsync()
    {
        var provider = await CreateInitializedProviderWithCustomQuestAsync(
            itemRequirements: 6,
            killRequirements: 0,
            wireRewards: 1,
            nonWireRewards: 0,
            questName: "Pre-108 Oversized Quest").ConfigureAwait(false);

        var plugInManager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var updateService = new DataUpdateService(provider, plugInManager);
        var update = new NoOpTestConfigurationUpdatePlugIn();

        Assert.DoesNotThrowAsync(async () =>
            await updateService.ApplyUpdatesAsync([update], new Progress<(Guid, bool)>()).ConfigureAwait(false));
    }

    /// <summary>
    /// Verifies that all shipped realm initial data sets present in the repository (Season 6.3, Season 9, Arena,
    /// and Classic 0.95d / 0.75) load without validation errors or warnings.
    /// </summary>
    [Test]
    public async Task ShippedRealmSeeds_AllAvailableRealms_LoadWithoutValidationErrorsOrWarningsAsync()
    {
        // Season 6.3
        var s6Provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(s6Provider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);
        await AssertRealmLoadsWithoutWarningsAsync("Season 6.3", s6Provider).ConfigureAwait(false);

        // Season 9 (Season 6.3 base + all SeasonNine updates active)
        var s9Provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(s9Provider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);
        using (var s9Ctx = s9Provider.CreateNewContext())
        {
            var s9Config = (await s9Ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            var seasonNineUpdates = typeof(SeasonNineUpdatePlugInBase).Assembly.GetTypes()
                .Where(t => !t.IsAbstract && typeof(SeasonNineUpdatePlugInBase).IsAssignableFrom(t))
                .Select(t => (IConfigurationUpdatePlugIn)Activator.CreateInstance(
                    t,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                    binder: null,
                    args: [(Func<bool>)(() => true)],
                    culture: null)!)
                .OrderBy(u => u.UpdatedAt)
                .ToList();
            Assert.That(seasonNineUpdates, Is.Not.Empty);
            foreach (var update in seasonNineUpdates)
            {
                await update.ApplyUpdateAsync(s9Ctx, s9Config).ConfigureAwait(false);
            }

            await s9Ctx.SaveChangesAsync().ConfigureAwait(false);
            Assert.That(s9Config.MaximumMasterLevel, Is.EqualTo(330));
        }

        await AssertRealmLoadsWithoutWarningsAsync("Season 9", s9Provider).ConfigureAwait(false);

        // Arena (Season 6.3 base + Arena Herald / Arena Guard Shop / Arena Titles / Duel Arena fixes)
        var arenaProvider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(arenaProvider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);
        using (var arenaCtx = arenaProvider.CreateNewContext())
        {
            var arenaConfig = (await arenaCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            IConfigurationUpdatePlugIn[] arenaUpdates =
            [
                new AddArenaHeraldUpdatePlugIn(),
                new ArenaGuardShopUpdatePlugIn(),
                new ArenaTitlesUpdatePlugIn(),
                new FixDuelArenaSafezoneMapUpdate(),
            ];
            foreach (var update in arenaUpdates)
            {
                await update.ApplyUpdateAsync(arenaCtx, arenaConfig).ConfigureAwait(false);
            }

            await arenaCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        await AssertRealmLoadsWithoutWarningsAsync("Arena", arenaProvider).ConfigureAwait(false);

        // Classic / earlier shipped IDataInitializationPlugIn realms (0.95d and 0.75 + verify every discovered plugin)
        var serviceContainer = new ServiceContainer();
        serviceContainer.AddService(typeof(ILoggerFactory), NullLoggerFactory.Instance);
        serviceContainer.AddService(typeof(IPersistenceContextProvider), arenaProvider);
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, serviceContainer, null);
        plugInManager.DiscoverAndRegisterPlugInsOf<IDataInitializationPlugIn>();
        var discoveredKeys = plugInManager.GetStrategyProvider<string, IDataInitializationPlugIn>()!.AvailableStrategies
            .Select(s => s.Key)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();
        Assert.That(discoveredKeys, Is.EquivalentTo(new[] { "0.75", "0.95d", "0.97d", "season6" }));

        foreach (var (realmLabel, initializer) in new (string, Func<IPersistenceContextProvider, IDataInitializationPlugIn>)[]
        {
            ("0.95d", p => new HNMO.Persistence.Initialization.Version095d.DataInitialization(p, NullLoggerFactory.Instance)),
            ("0.75", p => new HNMO.Persistence.Initialization.Version075.DataInitialization(p, NullLoggerFactory.Instance)),
        })
        {
            var provider = new InMemoryPersistenceContextProvider();
            await initializer(provider).CreateInitialDataAsync(1, createTestAccounts: false).ConfigureAwait(false);
            await AssertRealmLoadsWithoutWarningsAsync(realmLabel, provider).ConfigureAwait(false);
        }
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

    private static async ValueTask AssertRealmLoadsWithoutWarningsAsync(string realmLabel, IPersistenceContextProvider provider)
    {
        var logger = new CapturingLogger<GameConfigurationDataSource>();
        var dataSource = new GameConfigurationDataSource(logger, provider);
        var loaded = (GameConfiguration)await dataSource.GetOwnerAsync().ConfigureAwait(false);
        Assert.That(loaded, Is.Not.Null, $"Expected {realmLabel} GameConfiguration to load.");
        Assert.That(
            logger.Warnings,
            Is.Empty,
            $"Unexpected quest validation warnings for {realmLabel}: {string.Join(" | ", logger.Warnings)}");

        Assert.DoesNotThrow(() => QuestDefinitionValidation.Validate(loaded), $"Unexpected quest limit error in {realmLabel}.");

        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            var quests = loaded.Monsters.SelectMany(m => m.Quests).Distinct().ToList();
            foreach (var cultureCode in new[] { "en", "vi" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureCode);
                foreach (var quest in quests)
                {
                    var results = new List<ValidationResult>();
                    var isValid = Validator.TryValidateObject(quest, new ValidationContext(quest), results, validateAllProperties: true);
                    Assert.That(isValid, Is.True, $"Quest '{quest.Name.ValueInNeutralLanguage}' in {realmLabel} failed validation ({cultureCode}): {string.Join(" ", results.Select(r => r.ErrorMessage))}");
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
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

        // 1. Load path (GameConfigurationDataSource.GetOwnerAsync) must warn in EN with quest name & counts, NOT throw.
        var logger = new CapturingLogger<GameConfigurationDataSource>();
        var dataSource = new GameConfigurationDataSource(logger, invalidProvider);
        var loaded = await dataSource.GetOwnerAsync().ConfigureAwait(false);
        Assert.That(loaded, Is.Not.Null);
        Assert.That(logger.Warnings, Has.Count.EqualTo(1));
        Assert.That(logger.Warnings[0], Does.Contain("Limit Check Quest"));
        Assert.That(logger.Warnings[0], Does.Contain(Math.Max(itemRequirements + killRequirements, wireRewards).ToString(CultureInfo.InvariantCulture)));

        using var invalidBackup = new MemoryStream();
        await new BackupService(invalidProvider, CreateAdminUserRepositoryMock()).CreateBackupAsync(invalidBackup).ConfigureAwait(false);

        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var cultureCode in new[] { "en", "vi" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureCode);

                // 2. Import validation (BackupService.RestoreBackupAsync) must fail before persisting GameConfiguration in both EN & VI.
                invalidBackup.Position = 0;
                var restoreTarget = new InMemoryPersistenceContextProvider();
                var backupEx = Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await new BackupService(restoreTarget, CreateAdminUserRepositoryMock()).RestoreBackupAsync(invalidBackup).ConfigureAwait(false));
                AssertLocalizedLimitMessage(backupEx!.Message, cultureCode, itemRequirements + killRequirements, wireRewards);
                using (var targetCtx = restoreTarget.CreateNewContext())
                {
                    Assert.That(await targetCtx.GetAsync<GameConfiguration>().ConfigureAwait(false), Is.Empty, "Failed import must not leave GameConfiguration persisted.");
                }

                // 3. Model/Admin validation (Validator.TryValidateObject) must reject in both EN & VI.
                using var inspectCtx = invalidProvider.CreateNewContext();
                var config = (await inspectCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
                var offendingQuest = config.Monsters.SelectMany(m => m.Quests).First(q => q.Group == 99);
                var validationResults = new List<ValidationResult>();
                var isValid = Validator.TryValidateObject(offendingQuest, new ValidationContext(offendingQuest), validationResults, validateAllProperties: true);
                Assert.That(isValid, Is.False, "Validator.TryValidateObject must reject over-limit quest definitions.");
                var combinedErrors = string.Join(" ", validationResults.Select(r => r.ErrorMessage));
                AssertLocalizedLimitMessage(combinedErrors, cultureCode, itemRequirements + killRequirements, wireRewards);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    private static void AssertLocalizedLimitMessage(string message, string cultureCode, int conditionCount, int wireRewardCount)
    {
        Assert.That(message, Does.Contain("Limit Check Quest"));
        if (cultureCode == "vi")
        {
            Assert.That(message, Does.Contain("Nhiệm vụ"));
            if (conditionCount > QuestDefinitionValidation.MaximumWireConditions)
            {
                Assert.That(message, Does.Contain($"{conditionCount} điều kiện"));
            }

            if (wireRewardCount > QuestDefinitionValidation.MaximumWireRewards)
            {
                Assert.That(message, Does.Contain($"{wireRewardCount} phần thưởng hiển thị"));
            }
        }
        else
        {
            Assert.That(message, Does.Contain("Quest "));
            if (conditionCount > QuestDefinitionValidation.MaximumWireConditions)
            {
                Assert.That(message, Does.Contain($"{conditionCount} conditions"));
            }

            if (wireRewardCount > QuestDefinitionValidation.MaximumWireRewards)
            {
                Assert.That(message, Does.Contain($"{wireRewardCount} wire rewards"));
            }
        }
    }

    private static async ValueTask<InMemoryPersistenceContextProvider> CreateInitializedProviderWithCustomQuestAsync(
        int itemRequirements,
        int killRequirements,
        int wireRewards,
        int nonWireRewards,
        string questName = "Limit Check Quest")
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
        quest.Name = questName;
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

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }

    private sealed class NoOpTestConfigurationUpdatePlugIn : UpdatePlugInBase
    {
        public override string DataInitializationKey => DataInitialization.Id;

        public override string Name => "No-op test update";

        public override string Description => "Verifies host upgrades succeed even if an existing quest exceeds packet caps.";

        public override bool IsMandatory => false;

        public override DateTime CreatedAt => new(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);

        protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
            => ValueTask.CompletedTask;
    }
}
