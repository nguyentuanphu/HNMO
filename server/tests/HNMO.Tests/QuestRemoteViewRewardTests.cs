// <copyright file="QuestRemoteViewRewardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.IO.Pipelines;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.Quest;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Persistence.Initialization.Skills;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Nito.AsyncEx;
using BasicModel = HNMO.Persistence.BasicModel;
using DataInitialization = HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization;

/// <summary>
/// Tests for quest progress and quest state packet serialization across wire and non-wire
/// <see cref="QuestRewardType"/> values, including Group 40 <see cref="HnmoTrialQuestsInitializer"/> skill quests.
/// </summary>
[TestFixture]
public class QuestRemoteViewRewardTests
{
    private static readonly ClientVersion ExtendedClientVersion = new(106, 3, ClientLanguage.Invariant);

    private static readonly ClientVersion ClassicClientVersion = new(6, 3, ClientLanguage.Invariant);

    private GameConfiguration _seasonSixConfiguration = null!;

    private IReadOnlyDictionary<byte, CharacterClass> _characterClassesByNumber = null!;

    private GameServerContext _seasonSixServerContext = null!;

    /// <summary>
    /// Initializes a Season 6 configuration (including Group 40 trial quests) once for all tests.
    /// </summary>
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(contextProvider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        this._seasonSixConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        this._seasonSixConfiguration.RecoveryInterval = int.MaxValue;
        this._characterClassesByNumber = this._seasonSixConfiguration.CharacterClasses.ToDictionary(c => c.Number);

        var plugInManager = new PlugInManager(new List<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null);
        plugInManager.DiscoverAndRegisterPlugInsOf<IViewPlugIn>();
        var mapInitializer = new MapInitializer(this._seasonSixConfiguration, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        this._seasonSixServerContext = new GameServerContext(
            new GameServerDefinition
            {
                GameConfiguration = this._seasonSixConfiguration,
                ServerConfiguration = new GameServerConfiguration(),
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
        mapInitializer.PlugInManager = this._seasonSixServerContext.PlugInManager;
        mapInitializer.PathFinderPool = this._seasonSixServerContext.PathFinderPool;
    }

    /// <summary>
    /// Disposes the shared Season 6 server context after all tests finish.
    /// </summary>
    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        this._seasonSixServerContext.Dispose();
    }

    /// <summary>
    /// Verifies that <see cref="EnumExtensions.Convert"/> maps all wire and non-wire
    /// <see cref="QuestRewardType"/> values and still throws on undefined numeric values.
    /// </summary>
    [Test]
    public void EnumExtensionsConvert_MapsAllQuestRewardTypes_AndRejectsUndefinedValues()
    {
        Assert.Multiple(() =>
        {
            Assert.That(QuestRewardType.Item.Convert(), Is.EqualTo(RewardType.Item));
            Assert.That(QuestRewardType.Experience.Convert(), Is.EqualTo(RewardType.Experience));
            Assert.That(QuestRewardType.Money.Convert(), Is.EqualTo(RewardType.Money));
            Assert.That(QuestRewardType.GensAttribution.Convert(), Is.EqualTo(RewardType.GensContribution));
            Assert.That(QuestRewardType.Undefined.Convert(), Is.EqualTo(RewardType.None));
            Assert.That(QuestRewardType.LevelUpPoints.Convert(), Is.EqualTo(RewardType.None));
            Assert.That(QuestRewardType.CharacterEvolutionFirstToSecond.Convert(), Is.EqualTo(RewardType.None));
            Assert.That(QuestRewardType.CharacterEvolutionSecondToThird.Convert(), Is.EqualTo(RewardType.None));
            Assert.That(QuestRewardType.Attribute.Convert(), Is.EqualTo(RewardType.None));
            Assert.That(QuestRewardType.Skill.Convert(), Is.EqualTo(RewardType.None));
            Assert.Throws<ArgumentException>(() => ((QuestRewardType)999).Convert());
        });
    }

    /// <summary>
    /// Verifies all Group 40 <see cref="HnmoTrialQuestsInitializer"/> trial quests serialize cleanly in
    /// extended packets (<c>0xC2 0xF6 0x0C</c> and <c>0xC2 0xF6 0x1B</c>) without throwing, emit both
    /// item and monster-kill requirements, and report zero wire rewards.
    /// </summary>
    [Test]
    public async Task Group40TrialQuests_ExtendedProgressAndStatePackets_DoNotThrow_EmitBothConditionsAndNoWireRewardsAsync()
    {
        var elfSoldier = this._seasonSixConfiguration.Monsters.Single(m => m.Number == HnmoTrialQuestsInitializer.ElfSoldierNumber);
        var group40Quests = elfSoldier.Quests
            .Where(q => q.Group == HnmoTrialQuestsInitializer.TrialQuestGroup)
            .ToList();
        Assert.That(group40Quests, Is.Not.Empty);

        var coveredSkills = new HashSet<short>();
        foreach (var trial in HnmoTrialQuestsInitializer.Trials)
        {
            var trialQuests = group40Quests
                .Where(q => q.Rewards.Any(r => r.RewardType == QuestRewardType.Skill && r.SkillReward?.Number == (short)trial.Skill))
                .ToList();
            Assert.That(trialQuests, Is.Not.Empty, $"Missing Group 40 quest for {trial.Skill}.");
            coveredSkills.Add((short)trial.Skill);

            foreach (var quest in trialQuests)
            {
                var (player, output, _) = await this.CreateSeasonSixRemotePlayerAsync(quest.QualifiedCharacter!, ExtendedClientVersion).ConfigureAwait(false);
                try
                {
                    var killReq = quest.RequiredMonsterKills.Single();
                    var questState = AttachActiveQuest(player, quest, killReq, currentKills: 123);
                    await AddChaosJewelsAsync(player, 3).ConfigureAwait(false);

                    var progressPacket = await CaptureSingleQuestPacketAsync(
                        player,
                        output,
                        QuestProgressExtended.SubCode,
                        () => player.ViewPlugIns.GetPlugIn<IQuestProgressPlugIn>()!.ShowQuestProgressAsync(quest, true)).ConfigureAwait(false);

                    AssertExtendedPacket(
                        progressPacket,
                        QuestProgressExtended.SubCode,
                        quest.Group,
                        quest.Number,
                        expectedMonsterId: (ushort)trial.MonsterNumber,
                        expectedKills: 123,
                        expectedJewels: 3);

                    var statePacket = await CaptureSingleQuestPacketAsync(
                        player,
                        output,
                        QuestStateExtended.SubCode,
                        () => player.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!.ShowQuestStateAsync(questState)).ConfigureAwait(false);

                    AssertExtendedPacket(
                        statePacket,
                        QuestStateExtended.SubCode,
                        quest.Group,
                        quest.Number,
                        expectedMonsterId: (ushort)trial.MonsterNumber,
                        expectedKills: 123,
                        expectedJewels: 3);
                }
                finally
                {
                    await player.DisconnectAsync().ConfigureAwait(false);
                }
            }
        }

        Assert.That(coveredSkills, Has.Count.EqualTo(HnmoTrialQuestsInitializer.Trials.Count));
    }

    /// <summary>
    /// Verifies Group 40 trial quests also serialize cleanly in classic packets (<c>0xC1 0xF6 0x0C</c> and
    /// <c>0xC1 0xF6 0x1B</c>) without throwing, with both conditions and zero wire rewards.
    /// </summary>
    [Test]
    public async Task Group40TrialQuest_ClassicProgressAndStatePackets_DoNotThrow_EmitBothConditionsAndNoWireRewardsAsync()
    {
        var trial = HnmoTrialQuestsInitializer.Trials[0];
        var elfSoldier = this._seasonSixConfiguration.Monsters.Single(m => m.Number == HnmoTrialQuestsInitializer.ElfSoldierNumber);
        var quest = elfSoldier.Quests.First(q =>
            q.Group == HnmoTrialQuestsInitializer.TrialQuestGroup
            && q.Rewards.Any(r => r.RewardType == QuestRewardType.Skill && r.SkillReward?.Number == (short)trial.Skill));

        var (player, output, _) = await this.CreateSeasonSixRemotePlayerAsync(quest.QualifiedCharacter!, ClassicClientVersion).ConfigureAwait(false);
        try
        {
            var killReq = quest.RequiredMonsterKills.Single();
            var questState = AttachActiveQuest(player, quest, killReq, currentKills: 77);
            await AddChaosJewelsAsync(player, 2).ConfigureAwait(false);

            var progressPacket = await CaptureSingleQuestPacketAsync(
                player,
                output,
                QuestProgress.SubCode,
                () => player.ViewPlugIns.GetPlugIn<IQuestProgressPlugIn>()!.ShowQuestProgressAsync(quest, true)).ConfigureAwait(false);

            AssertClassicPacket(
                progressPacket,
                QuestProgress.SubCode,
                quest.Group,
                quest.Number,
                expectedMonsterId: (ushort)trial.MonsterNumber,
                expectedKills: 77,
                expectedJewels: 2);

            var statePacket = await CaptureSingleQuestPacketAsync(
                player,
                output,
                QuestState.SubCode,
                () => player.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!.ShowQuestStateAsync(questState)).ConfigureAwait(false);

            AssertClassicPacket(
                statePacket,
                QuestState.SubCode,
                quest.Group,
                quest.Number,
                expectedMonsterId: (ushort)trial.MonsterNumber,
                expectedKills: 77,
                expectedJewels: 2);
        }
        finally
        {
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies that all non-wire <see cref="QuestRewardType"/> values (<c>LevelUpPoints</c>,
    /// <c>CharacterEvolutionFirstToSecond</c>, <c>CharacterEvolutionSecondToThird</c>, <c>Attribute</c>,
    /// <c>Skill</c>, and <c>Undefined</c>) serialize without throwing, skip non-wire slots when mixed with
    /// wire rewards, and cap conditions and rewards at 5 entries.
    /// </summary>
    /// <param name="season">Client season (<c>106</c> extended, <c>6</c> classic).</param>
    [TestCase(106)]
    [TestCase(6)]
    public async Task NonWireAndOverflowingRewardsAndConditions_AreSkippedOrCappedCleanlyAsync(int season)
    {
        var version = season > 100 ? ExtendedClientVersion : ClassicClientVersion;
        var knightClass = this._characterClassesByNumber[(byte)CharacterClassNumber.DarkKnight];
        var (player, output, _) = await this.CreateSeasonSixRemotePlayerAsync(knightClass, version).ConfigureAwait(false);
        try
        {
            var nonWireTypes = new[]
            {
                QuestRewardType.Undefined,
                QuestRewardType.LevelUpPoints,
                QuestRewardType.CharacterEvolutionFirstToSecond,
                QuestRewardType.CharacterEvolutionSecondToThird,
                QuestRewardType.Attribute,
                QuestRewardType.Skill,
            };

            foreach (var rewardType in nonWireTypes)
            {
                var quest = new BasicModel.QuestDefinition { Group = 18, Number = 1 };
                quest.Rewards.Add(new BasicModel.QuestReward { RewardType = rewardType, Value = 15 });
                var questState = AttachActiveQuest(player, quest);

                var progress = await CaptureSingleQuestPacketAsync(
                    player,
                    output,
                    QuestProgress.SubCode,
                    () => player.ViewPlugIns.GetPlugIn<IQuestProgressPlugIn>()!.ShowQuestProgressAsync(quest, true)).ConfigureAwait(false);
                var state = await CaptureSingleQuestPacketAsync(
                    player,
                    output,
                    QuestState.SubCode,
                    () => player.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!.ShowQuestStateAsync(questState)).ConfigureAwait(false);

                foreach (var raw in new[] { progress, state })
                {
                    if (season > 100)
                    {
                        QuestStateExtended packet = raw.AsMemory();
                        Assert.That(packet.RewardCount, Is.Zero, $"Non-wire reward {rewardType} should yield RewardCount 0.");
                        Assert.That(packet.GetQuestRewardExtended(0).Type, Is.EqualTo(RewardType.None));
                    }
                    else
                    {
                        QuestState packet = raw.AsMemory();
                        Assert.That(packet.RewardCount, Is.Zero, $"Non-wire reward {rewardType} should yield RewardCount 0.");
                        Assert.That(packet.GetQuestReward(0).Type, Is.EqualTo(RewardType.None));
                    }
                }
            }

            // Mixed non-wire + wire rewards: non-wire entries must be skipped so slot 0 isn't RewardType.None.
            var mixedQuest = new BasicModel.QuestDefinition { Group = 18, Number = 2 };
            mixedQuest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Skill, Value = 1 });
            mixedQuest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Experience, Value = 5000 });
            mixedQuest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Attribute, Value = 5 });
            mixedQuest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Money, Value = 12345 });
            mixedQuest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.CharacterEvolutionSecondToThird, Value = 1 });
            var mixedState = AttachActiveQuest(player, mixedQuest);

            var mixedStateBytes = await CaptureSingleQuestPacketAsync(
                player,
                output,
                QuestState.SubCode,
                () => player.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!.ShowQuestStateAsync(mixedState)).ConfigureAwait(false);

            if (season > 100)
            {
                QuestStateExtended packet = mixedStateBytes.AsMemory();
                Assert.Multiple(() =>
                {
                    Assert.That(packet.RewardCount, Is.EqualTo(2));
                    Assert.That(packet.GetQuestRewardExtended(0).Type, Is.EqualTo(RewardType.Experience));
                    Assert.That(packet.GetQuestRewardExtended(0).RewardCount, Is.EqualTo(5000u));
                    Assert.That(packet.GetQuestRewardExtended(1).Type, Is.EqualTo(RewardType.Money));
                    Assert.That(packet.GetQuestRewardExtended(1).RewardCount, Is.EqualTo(12345u));
                    Assert.That(packet.GetQuestRewardExtended(2).Type, Is.EqualTo(RewardType.None));
                });
            }
            else
            {
                QuestState packet = mixedStateBytes.AsMemory();
                Assert.Multiple(() =>
                {
                    Assert.That(packet.RewardCount, Is.EqualTo(2));
                    Assert.That(packet.GetQuestReward(0).Type, Is.EqualTo(RewardType.Experience));
                    Assert.That(packet.GetQuestReward(0).RewardCount, Is.EqualTo(5000u));
                    Assert.That(packet.GetQuestReward(1).Type, Is.EqualTo(RewardType.Money));
                    Assert.That(packet.GetQuestReward(1).RewardCount, Is.EqualTo(12345u));
                    Assert.That(packet.GetQuestReward(2).Type, Is.EqualTo(RewardType.None));
                });
            }

            // More than 5 conditions and more than 5 wire rewards must cap at 5 without throwing.
            var overflowQuest = new BasicModel.QuestDefinition { Group = 18, Number = 3 };
            var chaos = this._seasonSixConfiguration.Items.Single(i => i.Group == 12 && i.Number == 15);
            for (int c = 0; c < 3; c++)
            {
                overflowQuest.RequiredItems.Add(new BasicModel.QuestItemRequirement { Item = chaos, MinimumNumber = c + 1 });
            }

            var monster = this._seasonSixConfiguration.Monsters.First(m => m.Number == 352);
            for (int c = 0; c < 4; c++)
            {
                overflowQuest.RequiredMonsterKills.Add(new BasicModel.QuestMonsterKillRequirement { Monster = monster, MinimumNumber = 10 + c });
            }

            for (int r = 0; r < 7; r++)
            {
                overflowQuest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Experience, Value = 100 + r });
            }

            var overflowState = AttachActiveQuest(player, overflowQuest);
            var overflowBytes = await CaptureSingleQuestPacketAsync(
                player,
                output,
                QuestState.SubCode,
                () => player.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!.ShowQuestStateAsync(overflowState)).ConfigureAwait(false);

            if (season > 100)
            {
                QuestStateExtended packet = overflowBytes.AsMemory();
                Assert.That(packet.ConditionCount, Is.EqualTo(5));
                Assert.That(packet.RewardCount, Is.EqualTo(5));
            }
            else
            {
                QuestState packet = overflowBytes.AsMemory();
                Assert.That(packet.ConditionCount, Is.EqualTo(5));
                Assert.That(packet.RewardCount, Is.EqualTo(5));
            }
        }
        finally
        {
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies stale pooled bytes in <see cref="PipeWriter.GetSpan"/> do not bleed into unused
    /// condition or reward slots of quest progress and quest state packets.
    /// </summary>
    /// <param name="season">Client season (<c>106</c> extended, <c>6</c> classic).</param>
    [TestCase(106)]
    [TestCase(6)]
    public async Task StaleOutputBuffer_IsClearedBeforeSerializingQuestPacketsAsync(int season)
    {
        var version = season > 100 ? ExtendedClientVersion : ClassicClientVersion;
        var knightClass = this._characterClassesByNumber[(byte)CharacterClassNumber.DarkKnight];
        var (player, output, _) = await this.CreateSeasonSixRemotePlayerAsync(knightClass, version).ConfigureAwait(false);
        try
        {
            var quest = new BasicModel.QuestDefinition { Group = 18, Number = 9 };
            quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Skill, Value = 1 });
            var questState = AttachActiveQuest(player, quest);

            var packetLength = season > 100 ? QuestProgressExtendedRef.Length : QuestProgressRef.Length;

            player.Connection!.Output.GetSpan(packetLength)[..packetLength].Fill(0xAA);
            var progressBytes = await CaptureSingleQuestPacketAsync(
                player,
                output,
                QuestProgress.SubCode,
                () => player.ViewPlugIns.GetPlugIn<IQuestProgressPlugIn>()!.ShowQuestProgressAsync(quest, true)).ConfigureAwait(false);

            player.Connection!.Output.GetSpan(packetLength)[..packetLength].Fill(0xAA);
            var stateBytes = await CaptureSingleQuestPacketAsync(
                player,
                output,
                QuestState.SubCode,
                () => player.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!.ShowQuestStateAsync(questState)).ConfigureAwait(false);

            foreach (var raw in new[] { progressBytes, stateBytes })
            {
                if (season > 100)
                {
                    QuestStateExtended packet = raw.AsMemory();
                    Assert.Multiple(() =>
                    {
                        Assert.That(packet.ConditionCount, Is.Zero);
                        Assert.That(packet.RewardCount, Is.Zero);
                        Assert.That(packet.RandomRewardCount, Is.Zero);
                        Assert.That(packet.GetQuestConditionExtended(0).Type, Is.EqualTo(ConditionType.None));
                        Assert.That(packet.GetQuestRewardExtended(0).Type, Is.EqualTo(RewardType.None));
                    });
                }
                else
                {
                    QuestState packet = raw.AsMemory();
                    Assert.Multiple(() =>
                    {
                        Assert.That(packet.ConditionCount, Is.Zero);
                        Assert.That(packet.RewardCount, Is.Zero);
                        Assert.That(packet.RandomRewardCount, Is.Zero);
                        Assert.That(packet.GetQuestCondition(0).Type, Is.EqualTo(ConditionType.None));
                        Assert.That(packet.GetQuestReward(0).Type, Is.EqualTo(RewardType.None));
                    });
                }
            }
        }
        finally
        {
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies the full Group 40 trial flow (accept quest via <see cref="QuestStartAction"/>, request active
    /// quest progress and state packets, and turn in at Elf Soldier via <see cref="QuestCompletionAction"/>)
    /// completes without error and teaches each class family's <see cref="DataModel.Configuration.Quests.QuestReward.SkillReward"/> cleanly.
    /// </summary>
    [Test]
    public async Task Group40TrialQuests_FullFlow_AcceptProgressAndTurnIn_GrantsSkillCleanlyAsync()
    {
        var elfSoldierDef = this._seasonSixConfiguration.Monsters.Single(m => m.Number == HnmoTrialQuestsInitializer.ElfSoldierNumber);
        var questGiverNpcSpawn = new BasicModel.MonsterSpawnArea();

        foreach (var trial in HnmoTrialQuestsInitializer.Trials)
        {
            var quest = elfSoldierDef.Quests.First(q =>
                q.Group == HnmoTrialQuestsInitializer.TrialQuestGroup
                && q.Rewards.Any(r => r.RewardType == QuestRewardType.Skill && r.SkillReward?.Number == (short)trial.Skill));

            var (player, output, _) = await this.CreateSeasonSixRemotePlayerAsync(quest.QualifiedCharacter!, ExtendedClientVersion).ConfigureAwait(false);
            try
            {
                player.Attributes![Stats.Level] = HnmoSkillsInitializer.LevelOfSkillD;
                player.OpenedNpc = new NonPlayerCharacter(questGiverNpcSpawn, elfSoldierDef, player.CurrentMap!);

                await new QuestStartAction().StartQuestAsync(player, quest.Group, quest.Number).ConfigureAwait(false);

                var questState = player.GetQuestState(quest.Group, quest.Number);
                Assert.That(questState, Is.Not.Null);
                Assert.That(questState!.ActiveQuest, Is.SameAs(quest));

                // Opening the active trial on Elf Soldier or opening Quest Info must not throw.
                await CaptureSingleQuestPacketAsync(
                    player,
                    output,
                    QuestProgressExtended.SubCode,
                    () => player.ViewPlugIns.GetPlugIn<IQuestProgressPlugIn>()!.ShowQuestProgressAsync(quest, false)).ConfigureAwait(false);

                // Satisfy monster kill requirement + 5 Jewels of Chaos, then check quest state packet.
                var killReq = quest.RequiredMonsterKills.Single();
                var killState = questState.RequirementStates.FirstOrDefault(s => s.Requirement == killReq);
                if (killState is null)
                {
                    killState = player.PersistenceContext.CreateNew<QuestMonsterKillRequirementState>();
                    killState.Requirement = killReq;
                    questState.RequirementStates.Add(killState);
                }

                killState.KillCount = HnmoTrialQuestsInitializer.RequiredKills;
                var chaosDef = await AddChaosJewelsAsync(player, HnmoTrialQuestsInitializer.RequiredJewels).ConfigureAwait(false);

                var readyStatePacket = await CaptureSingleQuestPacketAsync(
                    player,
                    output,
                    QuestStateExtended.SubCode,
                    () => player.ViewPlugIns.GetPlugIn<IQuestStateResponsePlugIn>()!.ShowQuestStateAsync(questState)).ConfigureAwait(false);
                AssertExtendedPacket(
                    readyStatePacket,
                    QuestStateExtended.SubCode,
                    quest.Group,
                    quest.Number,
                    expectedMonsterId: (ushort)trial.MonsterNumber,
                    expectedKills: HnmoTrialQuestsInitializer.RequiredKills,
                    expectedJewels: HnmoTrialQuestsInitializer.RequiredJewels);

                // Complete quest at Elf Soldier and verify skill reward is taught.
                var turnInPackets = await CapturePacketsAsync(
                    player,
                    output,
                    () => new QuestCompletionAction().CompleteQuestAsync(player, quest.Group, quest.Number)).ConfigureAwait(false);

                Assert.Multiple(() =>
                {
                    Assert.That(player.SkillList!.ContainsSkill((ushort)(short)trial.Skill), Is.True, $"Skill {trial.Skill} should be learned.");
                    Assert.That(questState.ActiveQuest, Is.Null);
                    Assert.That(questState.LastFinishedQuest, Is.SameAs(quest));
                    Assert.That(player.Inventory!.Items.Count(i => i.Definition == chaosDef), Is.Zero, "Required Jewels of Chaos should be consumed.");
                    Assert.That(
                        turnInPackets.Any(p => p.Length >= 5 && p[0] == 0xC1 && p[2] == 0xF6 && p[3] == 0x0D),
                        Is.True,
                        "Quest completion response (0xF6 0x0D) should be sent.");
                });
            }
            finally
            {
                await player.DisconnectAsync().ConfigureAwait(false);
            }
        }
    }

    private static CharacterQuestState AttachActiveQuest(
        RemotePlayer player,
        QuestDefinition quest,
        QuestMonsterKillRequirement? killRequirement = null,
        int currentKills = 0)
    {
        var questState = player.PersistenceContext.CreateNew<CharacterQuestState>();
        questState.Group = quest.Group;
        questState.ActiveQuest = quest;
        if (killRequirement is not null)
        {
            var reqState = player.PersistenceContext.CreateNew<QuestMonsterKillRequirementState>();
            reqState.Requirement = killRequirement;
            reqState.KillCount = currentKills;
            questState.RequirementStates.Add(reqState);
        }

        player.SelectedCharacter!.QuestStates.Add(questState);
        return questState;
    }

    private static async ValueTask<ItemDefinition> AddChaosJewelsAsync(Player player, int count)
    {
        var jewel = player.GameContext.Configuration.Items.Single(i => i.Group == 12 && i.Number == 15);
        for (int i = 0; i < count; i++)
        {
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = jewel;
            item.Durability = 1;
            Assert.That(await player.Inventory!.AddItemAsync(item).ConfigureAwait(false), Is.True);
        }

        return jewel;
    }

    private static async ValueTask<List<byte[]>> CapturePacketsAsync(RemotePlayer player, MemoryStream output, Func<ValueTask> action)
    {
        await player.Connection!.Output.FlushAsync().ConfigureAwait(false);
        var startOffset = (int)output.Length;
        await action().ConfigureAwait(false);
        await player.Connection!.Output.FlushAsync().ConfigureAwait(false);
        var buffer = output.ToArray();
        return SplitPackets(buffer[startOffset..]);
    }

    private static string DescribePackets(IEnumerable<byte[]> packets)
        => string.Join(", ", packets.Select(p => $"[{string.Join(" ", p.Take(Math.Min(4, p.Length)).Select(b => b.ToString("X2")))}] len={p.Length}"));

    private static async ValueTask<byte[]> CaptureSingleQuestPacketAsync(
        RemotePlayer player,
        MemoryStream output,
        byte expectedSubCode,
        Func<ValueTask> action)
    {
        var packets = await CapturePacketsAsync(player, output, action).ConfigureAwait(false);
        var questPackets = packets
            .Where(p =>
                (p[0] is 0xC1 or 0xC3 && p.Length >= 4 && p[2] == 0xF6 && p[3] == expectedSubCode)
                || (p[0] is 0xC2 or 0xC4 && p.Length >= 5 && p[3] == 0xF6 && p[4] == expectedSubCode))
            .ToList();
        Assert.That(questPackets, Has.Count.EqualTo(1), () => $"Expected 1 quest packet (0xF6 0x{expectedSubCode:X2}), saw: {DescribePackets(packets)}");
        return questPackets[0];
    }

    private static List<byte[]> SplitPackets(byte[] data)
    {
        var result = new List<byte[]>();
        var offset = 0;
        while (offset < data.Length)
        {
            var length = data[offset] is 0xC1 or 0xC3
                ? data[offset + 1]
                : (data[offset + 1] << 8) | data[offset + 2];
            result.Add(data[offset..(offset + length)]);
            offset += length;
        }

        return result;
    }

    private static void AssertExtendedPacket(
        byte[] rawPacket,
        byte expectedSubCode,
        short expectedGroup,
        short expectedNumber,
        ushort expectedMonsterId,
        int expectedKills,
        int expectedJewels)
    {
        Assert.That(rawPacket.Length, Is.EqualTo(QuestStateExtendedRef.Length));
        QuestStateExtended packet = rawPacket.AsMemory();
        Assert.Multiple(() =>
        {
            Assert.That(packet.Header.Type, Is.EqualTo(0xC2));
            Assert.That(packet.Header.Code, Is.EqualTo(0xF6));
            Assert.That(packet.Header.SubCode, Is.EqualTo(expectedSubCode));
            Assert.That(packet.QuestGroup, Is.EqualTo((ushort)expectedGroup));
            Assert.That(packet.QuestNumber, Is.EqualTo((ushort)expectedNumber));
            Assert.That(packet.RewardCount, Is.Zero);
            Assert.That(packet.GetQuestRewardExtended(0).Type, Is.EqualTo(RewardType.None));

            Assert.That(packet.ConditionCount, Is.EqualTo(2));
            var c0 = packet.GetQuestConditionExtended(0);
            var c1 = packet.GetQuestConditionExtended(1);
            var itemCondition = c0.Type == ConditionType.Item ? c0 : c1;
            var killCondition = c0.Type == ConditionType.MonsterKills ? c0 : c1;

            Assert.That(itemCondition.Type, Is.EqualTo(ConditionType.Item));
            Assert.That(itemCondition.RequiredCount, Is.EqualTo((uint)HnmoTrialQuestsInitializer.RequiredJewels));
            Assert.That(itemCondition.CurrentCount, Is.EqualTo((uint)expectedJewels));

            Assert.That(killCondition.Type, Is.EqualTo(ConditionType.MonsterKills));
            Assert.That(killCondition.RequirementId, Is.EqualTo(expectedMonsterId));
            Assert.That(killCondition.RequiredCount, Is.EqualTo((uint)HnmoTrialQuestsInitializer.RequiredKills));
            Assert.That(killCondition.CurrentCount, Is.EqualTo((uint)expectedKills));
        });
    }

    private static void AssertClassicPacket(
        byte[] rawPacket,
        byte expectedSubCode,
        short expectedGroup,
        short expectedNumber,
        ushort expectedMonsterId,
        int expectedKills,
        int expectedJewels)
    {
        Assert.That(rawPacket.Length, Is.EqualTo(QuestStateRef.Length));
        QuestState packet = rawPacket.AsMemory();
        Assert.Multiple(() =>
        {
            Assert.That(packet.Header.Type, Is.EqualTo(0xC1));
            Assert.That(packet.Header.Code, Is.EqualTo(0xF6));
            Assert.That(packet.Header.SubCode, Is.EqualTo(expectedSubCode));
            Assert.That(packet.QuestGroup, Is.EqualTo((ushort)expectedGroup));
            Assert.That(packet.QuestNumber, Is.EqualTo((ushort)expectedNumber));
            Assert.That(packet.RewardCount, Is.Zero);
            Assert.That(packet.GetQuestReward(0).Type, Is.EqualTo(RewardType.None));

            Assert.That(packet.ConditionCount, Is.EqualTo(2));
            var c0 = packet.GetQuestCondition(0);
            var c1 = packet.GetQuestCondition(1);
            var itemCondition = c0.Type == ConditionType.Item ? c0 : c1;
            var killCondition = c0.Type == ConditionType.MonsterKills ? c0 : c1;

            Assert.That(itemCondition.Type, Is.EqualTo(ConditionType.Item));
            Assert.That(itemCondition.RequiredCount, Is.EqualTo((uint)HnmoTrialQuestsInitializer.RequiredJewels));
            Assert.That(itemCondition.CurrentCount, Is.EqualTo((uint)expectedJewels));

            Assert.That(killCondition.Type, Is.EqualTo(ConditionType.MonsterKills));
            Assert.That(killCondition.RequirementId, Is.EqualTo(expectedMonsterId));
            Assert.That(killCondition.RequiredCount, Is.EqualTo((uint)HnmoTrialQuestsInitializer.RequiredKills));
            Assert.That(killCondition.CurrentCount, Is.EqualTo((uint)expectedKills));
        });
    }

    private async ValueTask<(RemotePlayer Player, MemoryStream Output, Character Character)> CreateSeasonSixRemotePlayerAsync(
        CharacterClass characterClass,
        ClientVersion clientVersion)
    {
        var output = new MemoryStream();
        var writer = PipeWriter.Create(output, new StreamPipeWriterOptions(leaveOpen: true));
        var connection = new Mock<IConnection>();
        connection.SetupGet(c => c.Connected).Returns(true);
        connection.SetupGet(c => c.Output).Returns(writer);
        connection.SetupGet(c => c.OutputLock).Returns(new AsyncLock());

        var player = new RemotePlayer(this._seasonSixServerContext, connection.Object, clientVersion);
        using var setupContext = this._seasonSixServerContext.PersistenceContextProvider.CreateNewContext();
        var account = setupContext.CreateNew<Account>();
        account.LoginName = $"trial_{Guid.NewGuid():N}";
        var character = setupContext.CreateNew<Character>();
        character.Name = $"Char_{Guid.NewGuid():N}"[..10];
        character.CharacterClass = characterClass;
        character.CurrentMap = this._seasonSixConfiguration.Maps.First(m => m.Number == 0);
        character.Inventory = setupContext.CreateNew<ItemStorage>();

        foreach (var attrDef in characterClass.StatAttributes)
        {
            var stat = setupContext.CreateNew<StatAttribute>(attrDef.Attribute!, attrDef.BaseValue);
            character.Attributes.Add(stat);
        }

        account.Characters.Add(character);
        player.Account = account;

        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        return (player, output, character);
    }
}
