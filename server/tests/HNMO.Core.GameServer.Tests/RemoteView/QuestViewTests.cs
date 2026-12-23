// <copyright file="QuestViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.RemoteView;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what the client gets to know about quests.</summary>
[TestFixture]
internal class QuestViewTests : ViewTestBase
{
    private readonly Model.MonsterDefinition _hound = new() { Id = Guid.NewGuid(), Number = 0x0102, Designation = "Hound" };

    private TestItems _items = null!;

    /// <summary>Makes the place for the items.</summary>
    [SetUp]
    public void SetUpItems() => this._items = new();

    /// <summary>Takes it away.</summary>
    [TearDown]
    public void TearDownItems() => this._items.Dispose();

    /// <summary>Which quests are active, and which the NPC offers.</summary>
    [Test]
    public async Task ListsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<ICurrentlyActiveQuestsPlugIn>(x => x.ShowActiveQuestsAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 F6 1A 00")));
        this.Start(Quest(0x0304, 0x0102));
        this.AddState(9, null);
        this.Start(Quest(5, 6));
        Assert.That(await this.ShowOneAsync<ICurrentlyActiveQuestsPlugIn>(x => x.ShowActiveQuestsAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 0D F6 1A 02 02 01 04 03 06 00 05 00")));
        for (short group = 10; group < 100; group++)
        {
            this.Start(Quest(group, 1));
        }

        var many = await this.ShowOneAsync<ICurrentlyActiveQuestsPlugIn>(x => x.ShowActiveQuestsAsync()).ConfigureAwait(false);
        Assert.That((many.Length, many[4]), Is.EqualTo((253, 62)));

        Assert.That(await this.ShowAsync<IShowAvailableQuestsPlugIn>(x => x.ShowAvailableQuestsAsync()).ConfigureAwait(false), Is.Empty);
        await this.TalkAsync(Quest(200, 7, 3), Quest(200, 8, 3), Quest(201, 1, 0x0102), Quest(5, 9, 9)).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IShowAvailableQuestsPlugIn>(x => x.ShowAvailableQuestsAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 10 F6 0A 03 01 02 00 03 00 C8 00 02 01 C9 00")));
    }

    /// <summary>Old quests have their own packets.</summary>
    [Test]
    public async Task LegacyStatesAsync()
    {
        await this.EnterAsync(Classic).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IQuestStateResponsePlugIn>(x => x.ShowQuestStateAsync(null)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 A0 06 FF 3F")));
        var state = this.Start(Quest(0, 5));
        state.LastFinishedQuest = Quest(0, 4);
        Assert.That(await this.ShowOneAsync<IQuestStateResponsePlugIn>(x => x.ShowQuestStateAsync(state)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 A0 06 AA 36")));
        Assert.That(await this.ShowOneAsync<IQuestCancelledPlugIn>(x => x.QuestCancelledAsync(state.ActiveQuest!)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 A0 06 AA 36")));
        Assert.That(await this.ShowOneAsync<IQuestStartedPlugIn>(x => x.QuestStartedAsync(state.ActiveQuest!)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 A2 05 00 F6")));
        Assert.That(await this.ShowOneAsync<IQuestCompletionResponsePlugIn>(x => x.QuestCompletedAsync(Quest(0, 2))).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 A2 02 00 AA")));
        state.LastFinishedQuest = null;
        state.ActiveQuest = Quest(0, 1);
        Assert.That(await this.ShowOneAsync<IQuestStateResponsePlugIn>(x => x.ShowQuestStateAsync(state)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 A0 06 F7 3F")));
    }

    /// <summary>The window of an NPC with old quests.</summary>
    [Test]
    public async Task LegacyDialogAsync()
    {
        await this.EnterAsync(Classic).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<ILegacyQuestStateDialogPlugIn>(x => x.ShowAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 A1 00 FF")));
        var quest = Quest(0, 5, 5);
        this.AddKills(quest, 3);
        await this.TalkAsync(Quest(0, 6, 6), Quest(1, 1, 1), quest).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<ILegacyQuestStateDialogPlugIn>(x => x.ShowAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 A1 05 FF")));
        var state = this.Start(quest);
        state.RequirementStates.Add(new Model.QuestMonsterKillRequirementState { Id = Guid.NewGuid(), Requirement = quest.RequiredMonsterKills.First(), KillCount = 2 });
        var packets = await this.ShowAsync<ILegacyQuestStateDialogPlugIn>(x => x.ShowAsync()).ConfigureAwait(false);
        Assert.That(packets, Is.EqualTo(new[] { Hex("C1 05 A1 05 F7"), Hex($"C1 30 A4 00 01 05 00 00 02 01 00 00 02 00 00 00 {Zeros(32)}") }));
        (state.ActiveQuest, state.LastFinishedQuest) = (null, Quest(0, 6));
        Assert.That(await this.ShowOneAsync<ILegacyQuestStateDialogPlugIn>(x => x.ShowAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 A1 06 EA")));
        (state.ActiveQuest, state.LastFinishedQuest) = (Quest(0, 1), null);
        Assert.That(await this.ShowOneAsync<ILegacyQuestStateDialogPlugIn>(x => x.ShowAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 A1 01 F7")));
    }

    /// <summary>What somebody gets for an old quest.</summary>
    [Test]
    public async Task LegacyRewardAsync()
    {
        foreach (var (reward, attribute, expected) in new (QuestRewardType, AttributeDefinition?, int?)[]
        {
            (QuestRewardType.LevelUpPoints, null, 200),
            (QuestRewardType.CharacterEvolutionFirstToSecond, null, 201),
            (QuestRewardType.CharacterEvolutionSecondToThird, null, 204),
            (QuestRewardType.Attribute, Stats.IsSkillComboAvailable, 203),
            (QuestRewardType.Attribute, Stats.PointsPerLevelUp, 202),
            (QuestRewardType.Attribute, Stats.GainHeroStatusQuestCompleted, 202),
            (QuestRewardType.Attribute, Stats.MaximumHealth, null),
            (QuestRewardType.Attribute, null, null),
            (QuestRewardType.Money, null, null),
        })
        {
            var packets = await this.ShowAsync<ILegacyQuestRewardPlugIn>(x => x.ShowAsync(this.Player, reward, 10, attribute)).ConfigureAwait(false);
            Assert.That(packets, expected is null ? Is.Empty : Is.EqualTo(new[] { Hex($"C1 07 A3 02 00 {expected:X2} 0A") }));
        }
    }

    /// <summary>Newer quests are shown with their group.</summary>
    [Test]
    public async Task StepsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var quest = Quest(0x0304, 0x0102);
        Assert.That(await this.ShowOneAsync<IQuestStepInfoPlugIn>(x => x.ShowQuestStepInfoAsync(0x0304, 0x0102)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0B F6 0B 02 01 04 03 00 00 00")));
        Assert.That(await this.ShowOneAsync<IQuestCancelledPlugIn>(x => x.QuestCancelledAsync(quest)).ConfigureAwait(false), Is.EqualTo(Hex("C1 08 F6 0F 02 01 04 03")));
        Assert.That(await this.ShowOneAsync<IQuestCompletionResponsePlugIn>(x => x.QuestCompletedAsync(quest)).ConfigureAwait(false), Is.EqualTo(Hex("C1 09 F6 0D 02 01 04 03 01")));
        var packets = await this.ShowAsync<IQuestStartedPlugIn>(x => x.QuestStartedAsync(quest)).ConfigureAwait(false);
        Assert.That(packets, Is.EqualTo(new[] { Hex("C1 0B F6 0B 02 01 04 03 00 00 00"), Hex($"C1 FB F6 0C 02 01 04 03 {Zeros(243)}") }));
        Assert.That(await this.ShowAsync<IQuestStateResponsePlugIn>(x => x.ShowQuestStateAsync(this.AddState(7, null))).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The conditions and the rewards of a quest.</summary>
    /// <param name="isExtended">Whether the client is an extended one.</param>
    [Test]
    public async Task ProgressAsync([Values] bool isExtended)
    {
        await this.EnterAsync(isExtended ? Extended : SeasonSix).ConfigureAwait(false);
        var quest = Quest(0x0304, 0x0102);
        quest.RequiresClientAction = true;
        this.AddKills(quest, 3);
        var requested = this._items.Item(14, 3);
        quest.RequiredItems.Add(new Model.QuestItemRequirement { Id = Guid.NewGuid(), Item = requested.Definition, MinimumNumber = 2 });
        Reward(quest, QuestRewardType.Experience, 0x01020304);
        Reward(quest, QuestRewardType.LevelUpPoints, 9);
        Reward(quest, QuestRewardType.Money, 5);
        var given = this._items.Item(12, 15, 0, 1);
        Reward(quest, QuestRewardType.Item, 1).ItemReward = given;
        Reward(quest, QuestRewardType.GensAttribution, 7);
        var state = this.Start(quest);
        state.RequirementStates.Add(new Model.QuestMonsterKillRequirementState { Id = Guid.NewGuid(), Requirement = quest.RequiredMonsterKills.First(), KillCount = 2 });

        var serializer = this.Player.ViewPlugIns.GetPlugIn<IItemSerializer>()!;
        string Data(Item item)
        {
            var bytes = new byte[isExtended ? 15 : 12];
            serializer.SerializeItem(bytes, item);
            return Convert.ToHexString(bytes);
        }

        string[] conditions = isExtended
            ? [$"01 00 02 01 03 00 00 00 02 00 00 00 {Zeros(16)}", $"04 00 03 1C 02 00 00 00 00 00 00 00 {Data(requested)} 00"]
            : [$"01 00 00 00 02 01 03 00 00 00 02 00 00 00 {Zeros(12)}", $"04 00 00 00 03 1C 02 00 00 00 00 00 00 00 {Data(requested)}"];
        string[] rewards = isExtended
            ? [$"01 00 00 00 04 03 02 01 {Zeros(16)}", $"02 00 00 00 05 00 00 00 {Zeros(16)}", $"04 00 0F 18 01 00 00 00 {Data(given)} 00", $"10 00 00 00 07 00 00 00 {Zeros(16)}"]
            : [$"01 00 00 00 00 00 04 03 02 01 {Zeros(12)}", $"02 00 00 00 00 00 05 00 00 00 {Zeros(12)}", $"04 00 00 00 0F 18 01 00 00 00 {Data(given)}", $"10 00 00 00 00 00 07 00 00 00 {Zeros(12)}"];
        var body = isExtended
            ? $"02 04 00 02 01 04 03 {string.Concat(conditions)} {Zeros(84)} {string.Concat(rewards)} {Zeros(24)}"
            : $"02 01 04 03 02 04 00 {string.Concat(conditions)} {Zeros(78)} {string.Concat(rewards)} {Zeros(22)}";
        var head = isExtended ? "C2 01 10 F6" : "C1 FB F6";
        Assert.That(Convert.ToHexString(await this.ShowOneAsync<IQuestProgressPlugIn>(x => x.ShowQuestProgressAsync(quest, false)).ConfigureAwait(false)), Is.EqualTo(Convert.ToHexString(Hex($"{head} 0C {body}"))));
        Assert.That(Convert.ToHexString(await this.ShowOneAsync<IQuestStateResponsePlugIn>(x => x.ShowQuestStateAsync(state)).ConfigureAwait(false)), Is.EqualTo(Convert.ToHexString(Hex($"{head} 1B {body}"))));
    }

    /// <summary>There is place for five conditions and five rewards.</summary>
    /// <param name="isExtended">Whether the client is an extended one.</param>
    [Test]
    public async Task ManyAsync([Values] bool isExtended)
    {
        await this.EnterAsync(isExtended ? Extended : SeasonSix).ConfigureAwait(false);
        var quest = Quest(1, 1);
        for (var i = 1; i <= 6; i++)
        {
            this.AddKills(quest, i);
            Reward(quest, QuestRewardType.Money, i);
        }

        var packet = await this.ShowOneAsync<IQuestProgressPlugIn>(x => x.ShowQuestProgressAsync(quest, false)).ConfigureAwait(false);
        Assert.That(packet[isExtended ? 5..7 : 8..10], Is.EqualTo(new byte[] { 5, 5 }));
        Assert.That((packet[isExtended ? 12 + (4 * 28) + 4 : 11 + (4 * 26) + 6], packet[isExtended ? 152 + (4 * 24) + 4 : 141 + (4 * 22) + 6]), Is.EqualTo((5, 5)));
    }

    /// <summary>Only new characters see the quests with which they begin.</summary>
    /// <param name="level">The level.</param>
    /// <param name="requirement">The level which is needed for a character of this class.</param>
    /// <param name="isShown">Whether they see them.</param>
    [TestCase(1, 0, true)]
    [TestCase(2, 0, false)]
    [TestCase(1, 1, false)]
    public async Task FirstQuestsAsync(int level, int requirement, bool isShown)
    {
        Assert.That(await this.ShowAsync<IQuestEventResponsePlugIn>(x => x.ShowActiveEventQuestsAsync()).ConfigureAwait(false), Is.Empty);
        this.World.Class.LevelRequirementByCreation = (short)requirement;
        this.SetStat(Stats.Level, level);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var packets = await this.ShowAsync<IQuestEventResponsePlugIn>(x => x.ShowActiveEventQuestsAsync()).ConfigureAwait(false);
        Assert.That(packets, isShown ? Is.EqualTo(new[] { Hex("C1 0C F6 03 00 00 01 00 00 00 01 00") }) : Is.Empty);
    }

    private static string Zeros(int count) => new('0', count * 2);

    private static Model.QuestDefinition Quest(short group, short number, short startingNumber = 100)
        => new() { Id = Guid.NewGuid(), Group = group, Number = number, StartingNumber = startingNumber, MaximumCharacterLevel = 400 };

    private static Model.QuestReward Reward(Model.QuestDefinition quest, QuestRewardType type, int value)
    {
        var result = new Model.QuestReward { Id = Guid.NewGuid(), RewardType = type, Value = value };
        quest.Rewards.Add(result);
        return result;
    }

    private void AddKills(Model.QuestDefinition quest, int count)
        => quest.RequiredMonsterKills.Add(new Model.QuestMonsterKillRequirement { Id = Guid.NewGuid(), Monster = this._hound, MinimumNumber = count });

    private Model.CharacterQuestState Start(QuestDefinition quest) => this.AddState(quest.Group, quest);

    private Model.CharacterQuestState AddState(short group, QuestDefinition? quest)
    {
        var result = new Model.CharacterQuestState { Id = Guid.NewGuid(), Group = group, ActiveQuest = quest };
        this.Character.QuestStates.Add(result);
        return result;
    }

    private async Task TalkAsync(params QuestDefinition[] quests)
    {
        var definition = new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.NpcDialog, Number = 0x0103, Designation = "Smith" };
        foreach (var quest in quests)
        {
            definition.Quests.Add(quest);
        }

        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), definition, this.World.FirstMap) { Position = new Point(101, 110) };
        await new TalkNpcAction().TalkToNpcAsync(this.Player, npc).ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc, Is.SameAs(npc));
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
    }
}
