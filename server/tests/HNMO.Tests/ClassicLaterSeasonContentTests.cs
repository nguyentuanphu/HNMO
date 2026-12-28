// <copyright file="ClassicLaterSeasonContentTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests that Classic 0.97d refuses the skills and quests of later seasons on the server, that the characters which already
/// have them lose nothing, and that Season 6.3, Season 9 and Arena are unchanged.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicLaterSeasonContentTests
{
    private const short OriginalSkill = 41;

    private const short LaterSkill = 700;

    private const short LaterMasterSkill = 300;

    /// <summary>Resets the realm override.</summary>
    [TearDown]
    public void TearDown() => ClassicRules.ActiveOverride = null;

    /// <summary>
    /// The rules are only active in the Classic realm; Season 6.3, Season 9 and Arena have everything.
    /// </summary>
    /// <param name="season">The season of the realm.</param>
    /// <param name="expected">If set to <c>true</c>, the later content is available.</param>
    [TestCase(null, true)]
    [TestCase("s6", true)]
    [TestCase("s9", true)]
    [TestCase("arena", true)]
    [TestCase("classic", false)]
    public void OnlyTheClassicRealmBlocksLaterContent(string? season, bool expected)
    {
        // The season is read once when the program starts, so it can't be changed here by the environment variable.
        ClassicRules.ActiveOverride = HnmoSeasonInstance.Parse(season) == HnmoSeasonInstance.Classic;
        Assert.Multiple(() =>
        {
            Assert.That(ClassicRules.IsSkillAllowed(OriginalSkill), Is.True);
            Assert.That(ClassicRules.IsQuestAllowed(0, 1), Is.True);
            Assert.That(ClassicRules.IsSkillAllowed(LaterSkill), Is.EqualTo(expected));
            Assert.That(ClassicRules.IsSkillAllowed(LaterMasterSkill), Is.EqualTo(expected));
            Assert.That(ClassicRules.IsQuestAllowed(0, 2), Is.EqualTo(expected));
            Assert.That(ClassicRules.IsQuestAllowed(18, 1), Is.EqualTo(expected));
            Assert.That(ClassicRules.IsSkillComboAllowed, Is.EqualTo(expected));
        });
    }

    /// <summary>
    /// The skills which are learned by level in the other realms are not learned on Classic.
    /// </summary>
    /// <param name="classic">If set to <c>true</c>, the realm is Classic.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task LevelDoesNotTeachLaterSkillsAsync(bool classic)
    {
        ClassicRules.ActiveOverride = classic;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        AddSkill(player, LaterSkill);
        player.Attributes![Stats.Level] = 350;

        await new LearnSkillsByLevelPlugIn().LearnSkillsAsync(player).ConfigureAwait(false);

        Assert.That(player.SkillList!.ContainsSkill((ushort)LaterSkill), Is.Not.EqualTo(classic));
        Assert.That(player.SelectedCharacter!.LearnedSkills, Has.Count.EqualTo(classic ? 0 : 1));
    }

    /// <summary>
    /// A scroll of a later skill is refused on Classic and not used up; a scroll of an original skill works in every realm.
    /// </summary>
    /// <param name="classic">If set to <c>true</c>, the realm is Classic.</param>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <param name="expected">If set to <c>true</c>, the skill is learned.</param>
    [TestCase(true, (short)40, false)]
    [TestCase(true, OriginalSkill, true)]
    [TestCase(false, (short)40, true)]
    public async Task ScrollOfLaterSkillIsRefusedAndKeptAsync(bool classic, short skillNumber, bool expected)
    {
        ClassicRules.ActiveOverride = classic;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var scroll = new Item { Definition = CreateItemDefinition(player, AddSkill(player, skillNumber)), Durability = 1 };
        await player.Inventory!.AddItemAsync(12, scroll).ConfigureAwait(false);

        var consumed = await new LearnablesConsumeHandlerPlugIn().ConsumeItemAsync(player, scroll, null, FruitUsage.Undefined).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(consumed, Is.EqualTo(expected));
            Assert.That(player.SkillList!.ContainsSkill((ushort)skillNumber), Is.EqualTo(expected));
            Assert.That(scroll.Durability, Is.EqualTo(expected ? 0 : 1));
        });
    }

    /// <summary>
    /// An equipped item gives its later skill only outside of Classic, and taking it off works in every realm.
    /// </summary>
    /// <param name="classic">If set to <c>true</c>, the realm is Classic.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task EquippedItemDoesNotGiveLaterSkillAsync(bool classic)
    {
        ClassicRules.ActiveOverride = classic;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = CreateItemDefinition(player, AddSkill(player, 76));
        item.HasSkill = true;
        item.Durability = 1;

        await player.Inventory!.AddItemAsync(0, item).ConfigureAwait(false);
        Assert.That(player.SkillList!.ContainsSkill(76), Is.Not.EqualTo(classic));

        await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(player.SkillList.ContainsSkill(76), Is.False);
    }

    /// <summary>
    /// No other server path (quest reward, admin, master points) can add a later skill on Classic.
    /// </summary>
    [Test]
    public async Task SkillListRefusesToLearnLaterSkillsAsync()
    {
        ClassicRules.ActiveOverride = true;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var later = AddSkill(player, LaterSkill);

        await player.SkillList!.AddLearnedSkillAsync(later).ConfigureAwait(false);
        await player.SkillList.AddLearnedSkillAsync(AddSkill(player, OriginalSkill)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter!.LearnedSkills.Select(entry => entry.Skill!.Number), Is.EqualTo(new[] { OriginalSkill }));
            Assert.That(HnmoSkills.GetSkillsOf(player.GameContext.Configuration, player.SelectedCharacter.CharacterClass!), Is.Empty, "the admin panel can't grant them");
            Assert.That(BotProgression.MayBotOwnSkill(later), Is.False);
        });

        ClassicRules.ActiveOverride = false;
        Assert.That(HnmoSkills.GetSkillsOf(player.GameContext.Configuration, player.SelectedCharacter!.CharacterClass!), Is.EqualTo(new[] { later }));
        Assert.That(BotProgression.MayBotOwnSkill(later), Is.True);
    }

    /// <summary>
    /// An existing character which already has later skills and quests enters Classic, can't use them, and keeps them stored
    /// with its zen, items and points. In another realm the same character can use them.
    /// </summary>
    [Test]
    public async Task ExistingCharacterWithLaterContentLoadsAndLosesNothingAsync()
    {
        ClassicRules.ActiveOverride = true;
        var first = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var gameContext = first.GameContext;
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        var original = new SkillEntry { Skill = CreateSkill(OriginalSkill, character.CharacterClass!) };
        var later = new SkillEntry { Skill = CreateSkill(LaterSkill, character.CharacterClass!), Level = 3 };
        character.LearnedSkills.Add(original);
        character.LearnedSkills.Add(later);
        character.MasterLevelUpPoints = 7;
        character.LevelUpPoints = 9;
        character.Inventory!.Money = 123456;
        var item = new Item { Definition = CreateItemDefinition(first, later.Skill!), ItemSlot = 12, Durability = 1 };
        character.Inventory.Items.Add(item);
        var (quest, state) = CreateQuest(18, 1);
        Mock.Get(character).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState> { state });

        var player = await EnterAsync(gameContext, character).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter, Is.SameAs(character));
            Assert.That(player.CurrentMap, Is.Not.Null);
            Assert.That(player.SkillList!.ContainsSkill((ushort)OriginalSkill), Is.True);
            Assert.That(player.SkillList.ContainsSkill((ushort)LaterSkill), Is.False);
            Assert.That(player.SkillList.GetSkill((ushort)LaterSkill), Is.Null);
            Assert.That(player.SkillList.Skills, Is.EqualTo(new[] { original }));
            Assert.That(player.SkillList.SkillCount, Is.EqualTo(1));
        });

        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(character.LearnedSkills, Is.EquivalentTo(new[] { original, later }));
            Assert.That(later.Level, Is.EqualTo(3));
            Assert.That(character.MasterLevelUpPoints, Is.EqualTo(7));
            Assert.That(character.LevelUpPoints, Is.EqualTo(9));
            Assert.That(character.Inventory.Money, Is.EqualTo(123456));
            Assert.That(character.Inventory.Items, Does.Contain(item));
            Assert.That(state.ActiveQuest, Is.SameAs(quest));
            Assert.That(state.RequirementStates.Single().KillCount, Is.EqualTo(1));
        });

        ClassicRules.ActiveOverride = false;
        var elsewhere = await EnterAsync(gameContext, character).ConfigureAwait(false);
        Assert.That(elsewhere.SkillList!.GetSkill((ushort)LaterSkill), Is.SameAs(later));
    }

    /// <summary>
    /// A later quest can't be found, started or completed on Classic, and its stored progress stays; the quests of Sevina work.
    /// </summary>
    /// <param name="classic">If set to <c>true</c>, the realm is Classic.</param>
    /// <param name="group">The group of the quest.</param>
    /// <param name="number">The number of the quest.</param>
    /// <param name="expected">If set to <c>true</c>, the quest is available.</param>
    [TestCase(true, (short)0, (short)1, true)]
    [TestCase(true, (short)0, (short)2, false)]
    [TestCase(true, (short)0, (short)3, false)]
    [TestCase(true, (short)18, (short)1, false)]
    [TestCase(true, (short)40, (short)1, false)]
    [TestCase(false, (short)0, (short)2, true)]
    [TestCase(false, (short)18, (short)1, true)]
    public async Task LaterQuestIsRefusedAndKeptAsync(bool classic, short group, short number, bool expected)
    {
        ClassicRules.ActiveOverride = classic;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var (quest, state) = CreateQuest(group, number);
        var states = new List<CharacterQuestState>();
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(states);
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), quest.QuestGiver!, player.CurrentMap!);

        await new QuestStartAction().StartQuestAsync(player, group, number).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.GetAvailableQuestsOfOpenedNpc().Any(), Is.EqualTo(expected));
            Assert.That(player.GetQuest(group, number), expected ? Is.SameAs(quest) : Is.Null);
            Assert.That(states.Any(s => s.ActiveQuest is not null), Is.EqualTo(expected));
        });

        // An existing character which has the quest active with one of one kill.
        states.Clear();
        states.Add(state);
        var pointsBefore = player.SelectedCharacter!.LevelUpPoints;
        await new QuestCompletionAction().CompleteQuestAsync(player, group, number).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(state.ActiveQuest, expected ? Is.Null : Is.SameAs(quest));
            Assert.That(state.LastFinishedQuest, expected ? Is.SameAs(quest) : Is.Null);
            Assert.That(player.SelectedCharacter.LevelUpPoints - pointsBefore, Is.EqualTo(expected ? 10 : 0));
            Assert.That(state.RequirementStates.Count, Is.EqualTo(expected ? 0 : 1));
        });
    }

    /// <summary>
    /// The skill combo of the Blade Knight came with 0.97p: it never completes on Classic, but does in the other realms.
    /// </summary>
    /// <param name="classic">If set to <c>true</c>, the realm is Classic.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SkillComboDoesNotCompleteOnClassicAsync(bool classic)
    {
        ClassicRules.ActiveOverride = classic;
        var skills = Enumerable.Range(41, 2).Select(number => new BasicModel.Skill { Number = (short)number, Name = number.ToString() }).ToList();
        var definition = new BasicModel.SkillComboDefinition { Id = Guid.NewGuid(), MaximumCompletionTime = TimeSpan.FromMinutes(1) };
        definition.Steps.Add(new BasicModel.SkillComboStep { Order = 1, Skill = skills[0] });
        definition.Steps.Add(new BasicModel.SkillComboStep { Order = 2, Skill = skills[1], IsFinalStep = true });
        var combo = ComboStateMachine.Create(definition);

        Assert.That(await combo.RegisterSkillAsync(skills[0]).ConfigureAwait(false), Is.False);
        Assert.That(await combo.RegisterSkillAsync(skills[1]).ConfigureAwait(false), Is.Not.EqualTo(classic));
    }

    private static async Task<Player> EnterAsync(IGameContext gameContext, Character character)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        return player;
    }

    private static Skill AddSkill(Player player, short number)
    {
        var skill = CreateSkill(number, player.SelectedCharacter!.CharacterClass!);
        player.GameContext.Configuration.Skills.Add(skill);
        return skill;
    }

    private static Skill CreateSkill(short number, CharacterClass characterClass)
    {
        var mock = new Mock<Skill>();
        mock.SetupAllProperties();
        mock.Setup(s => s.QualifiedCharacters).Returns(new List<CharacterClass> { characterClass });
        mock.Setup(s => s.Requirements).Returns(new List<AttributeRequirement>());
        mock.Setup(s => s.ConsumeRequirements).Returns(new List<AttributeRequirement>());
        mock.Object.Number = number;
        mock.Object.Name = $"Skill {number}";
        mock.Object.SkillType = SkillType.DirectHit;
        mock.Object.AttackDamage = 10;
        return mock.Object;
    }

    private static ItemDefinition CreateItemDefinition(Player player, Skill skill)
    {
        var mock = new Mock<ItemDefinition>();
        mock.SetupAllProperties();
        mock.Setup(d => d.QualifiedCharacters).Returns(new List<CharacterClass> { player.SelectedCharacter!.CharacterClass! });
        mock.Setup(d => d.Requirements).Returns(new List<AttributeRequirement>());
        mock.Setup(d => d.BasePowerUpAttributes).Returns(new List<ItemBasePowerUpDefinition>());
        mock.Setup(d => d.PossibleItemSetGroups).Returns(new List<ItemSetGroup>());
        mock.Setup(d => d.PossibleItemOptions).Returns(new List<ItemOptionDefinition>());
        mock.Object.Width = 1;
        mock.Object.Height = 1;
        mock.Object.Durability = 1;
        mock.Object.Skill = skill;
        return mock.Object;
    }

    private static (BasicModel.QuestDefinition Quest, BasicModel.CharacterQuestState State) CreateQuest(short group, short number)
    {
        var npc = new BasicModel.MonsterDefinition { Number = 235, Designation = "Quest giver" };
        var kills = new BasicModel.QuestMonsterKillRequirement { MinimumNumber = 1, Monster = new BasicModel.MonsterDefinition { Number = 3 } };
        var quest = new BasicModel.QuestDefinition { Group = group, Number = number, QuestGiver = npc };
        quest.RequiredMonsterKills.Add(kills);
        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.LevelUpPoints, Value = 10 });
        npc.Quests.Add(quest);
        var state = new BasicModel.CharacterQuestState { Group = group, ActiveQuest = quest };
        state.RequirementStates.Add(new BasicModel.QuestMonsterKillRequirementState { Requirement = kills, KillCount = 1 });
        return (quest, state);
    }
}
