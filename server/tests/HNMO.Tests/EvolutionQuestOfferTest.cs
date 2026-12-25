// <copyright file="EvolutionQuestOfferTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.Quest;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests that the quests of a class evolution are only offered to characters which can still evolve. A character can
/// be in its last class without having done them, e.g. when a game master changed its class.
/// </summary>
[TestFixture]
public class EvolutionQuestOfferTest
{
    private const short EvolutionGroup = 0;

    private const short OtherGroup = 18;

    /// <summary>
    /// A character in its last class doesn't get the quests up to the evolution, but the one after it and those of
    /// other groups. The class before gets all of them.
    /// </summary>
    /// <param name="isLastClass">If set to <c>true</c>, the character is in its last class.</param>
    /// <param name="expectedEvolutionQuests">The expected quests of the evolution's group.</param>
    [TestCase(true, new short[] { 7 })]
    [TestCase(false, new short[] { 4, 5, 6, 7 })]
    public async ValueTask EvolutionQuestsAreOfferedToClassesWhichCanEvolveAsync(bool isLastClass, short[] expectedEvolutionQuests)
    {
        var (player, npc) = await CreatePlayerAsync(isLastClass, 7).ConfigureAwait(false);
        player.OpenedNpc = npc;

        var available = player.GetAvailableQuestsOfOpenedNpc().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(available.Where(q => q.Group == EvolutionGroup).Select(q => q.Number), Is.EquivalentTo(expectedEvolutionQuests));
            Assert.That(available.Count(q => q.Group == OtherGroup), Is.EqualTo(1));
            Assert.That(player.GetQuest(EvolutionGroup, 5), isLastClass ? Is.Null : Is.Not.Null);
            Assert.That(player.GetQuest(OtherGroup, 1), Is.Not.Null);
        });
    }

    /// <summary>
    /// The quest NPC tells a character in its last class that there is nothing left to do, instead of opening the
    /// quest dialog.
    /// </summary>
    /// <param name="isLastClass">If set to <c>true</c>, the character is in its last class.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask QuestDialogOpensForClassesWhichCanEvolveAsync(bool isLastClass)
    {
        var (player, npc) = await CreatePlayerAsync(isLastClass, null).ConfigureAwait(false);

        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<ILegacyQuestStateDialogPlugIn>()!).Verify(p => p.ShowAsync(), isLastClass ? Times.Never() : Times.Once());
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(isLastClass ? PlayerState.EnteredWorld : PlayerState.NpcDialogOpened));
    }

    /// <summary>
    /// The quest NPC speaks the language of the player.
    /// </summary>
    /// <param name="culture">The language of the player.</param>
    /// <param name="minimumLevel">The level which the quests need.</param>
    /// <param name="hasQuests">If set to <c>true</c>, the NPC has quests.</param>
    /// <param name="expected">The expected text.</param>
    [TestCase("en", 0, false, "I have no quests for you.")]
    [TestCase("vi", 0, false, "Ta không có nhiệm vụ nào cho ngươi.")]
    [TestCase("en", 401, true, "I have nothing to do for you. Come back with more power.")]
    [TestCase("vi", 401, true, "Ta chưa có việc gì cho ngươi. Hãy quay lại khi mạnh hơn.")]
    public async ValueTask QuestNpcSpeaksTheLanguageOfThePlayerAsync(string culture, int minimumLevel, bool hasQuests, string expected)
    {
        var (player, npc) = await CreatePlayerAsync(false, null).ConfigureAwait(false);
        player.Culture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        if (hasQuests)
        {
            foreach (var quest in npc.Definition.Quests)
            {
                quest.MinimumCharacterLevel = minimumLevel;
            }
        }
        else
        {
            npc.Definition.Quests.Clear();
        }

        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessageOfObjectPlugIn>()!)
            .Verify(p => p.ShowMessageOfObjectAsync(expected, npc), Times.Once);
    }

    /// <summary>
    /// The guild master speaks the language of the player.
    /// </summary>
    /// <param name="culture">The language of the player.</param>
    /// <param name="expected">The beginning of the expected text.</param>
    [TestCase("en", "Your level should be at least level ")]
    [TestCase("vi", "Cấp độ của ngươi phải từ ")]
    public async ValueTask GuildMasterSpeaksTheLanguageOfThePlayerAsync(string culture, string expected)
    {
        var (player, npc) = await CreatePlayerAsync(false, null).ConfigureAwait(false);
        player.Culture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        player.Attributes![Stats.Level] = 1;
        npc.Definition.NpcWindow = NpcWindow.GuildMaster;

        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessageOfObjectPlugIn>()!)
            .Verify(p => p.ShowMessageOfObjectAsync(It.Is<string>(text => text.StartsWith(expected, StringComparison.Ordinal)), npc), Times.Once);
    }

    /// <summary>
    /// A character which got its last class by the quests still hears that it solved all of them.
    /// </summary>
    [Test]
    public async ValueTask FinishedEvolutionQuestsStaySolvedAsync()
    {
        var (player, npc) = await CreatePlayerAsync(true, null).ConfigureAwait(false);
        player.Culture = System.Globalization.CultureInfo.GetCultureInfo("en");
        player.SelectedCharacter!.QuestStates.Add(new BasicModel.CharacterQuestState { Group = EvolutionGroup, LastFinishedQuest = npc.Definition.Quests.Single(q => q.Number == 6) });

        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessageOfObjectPlugIn>()!)
            .Verify(p => p.ShowMessageOfObjectAsync("I have nothing to do for you. You solved all my quests already.", npc), Times.Once);
    }

    private static async ValueTask<(Player Player, NonPlayerCharacter Npc)> CreatePlayerAsync(bool isLastClass, short? questAfterEvolution)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 400;
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<DataModel.Entities.CharacterQuestState>());
        Mock.Get(player.SelectedCharacter!.CharacterClass!).Setup(c => c.NextGenerationClass)
            .Returns(isLastClass ? null : new BasicModel.CharacterClass { Number = 17, IsActive = true });

        var definition = new BasicModel.MonsterDefinition { Number = 406, NpcWindow = NpcWindow.LegacyQuest };
        definition.Quests.Add(new BasicModel.QuestDefinition { Group = EvolutionGroup, Number = 4 });
        definition.Quests.Add(new BasicModel.QuestDefinition { Group = EvolutionGroup, Number = 5 });
        var evolution = new BasicModel.QuestDefinition { Group = EvolutionGroup, Number = 6 };
        evolution.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.CharacterEvolutionSecondToThird });
        definition.Quests.Add(evolution);
        if (questAfterEvolution is { } number)
        {
            definition.Quests.Add(new BasicModel.QuestDefinition { Group = EvolutionGroup, Number = number });
            definition.Quests.Add(new BasicModel.QuestDefinition { Group = OtherGroup, Number = 1 });
        }

        return (player, new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), definition, player.CurrentMap!));
    }
}
