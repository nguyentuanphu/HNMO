// <copyright file="FinishedQuestsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Views.Quest;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Finished quests stay finished: those which can be done only once can't be started, selected or listed again,
/// whatever was finished after them. It runs with the quests of the four seasons.
/// </summary>
[TestFixture]
public class FinishedQuestsTest
{
    private const short ElfSoldierNumber = 257;

    private const short EpisodeOneGroup = 1;

    private GameContext _gameContext = null!;

    private GameConfiguration _game = null!;

    /// <summary>
    /// Ends the timers of the context. Otherwise they keep the game data and all players of every test in memory.
    /// </summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task DisposeGameAsync()
    {
        if (this._gameContext is { } gameContext)
        {
            await gameContext.DisposeAsync().ConfigureAwait(false);
        }

        this._gameContext = null!;
        this._game = null!;
    }

    /// <summary>
    /// Every class finishes all of its quests. Afterwards none of those which can be done only once can be started
    /// again, and all others can.
    /// </summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task FinishedQuestsCantBeStartedAgainAsync(string season)
    {
        var (once, repeatable) = await this.FinishAllAsync(season, async (player, quest) =>
        {
            await new QuestStartAction().StartQuestAsync(player, quest.Group, quest.Number).ConfigureAwait(false);
            var state = player.GetQuestState(quest.Group)!;
            var isStarted = ReferenceEquals(state.ActiveQuest, quest);
            await state.ClearAsync(player.PersistenceContext).ConfigureAwait(false);
            return isStarted;
        }).ConfigureAwait(false);
        AssertCounts(once, repeatable);
    }

    /// <summary>The same for the selection in the quest list, which shows the next step of a quest.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task FinishedQuestsCantBeSelectedAgainAsync(string season)
    {
        var (once, repeatable) = await this.FinishAllAsync(
            season,
            async (player, quest) =>
            {
                var view = Mock.Get(player.ViewPlugIns.GetPlugIn<IQuestStepInfoPlugIn>()!);
                view.Invocations.Clear();
                await new QuestSelectAction().SelectQuestAsync(player, quest.Group, quest.StartingNumber).ConfigureAwait(false);
                return view.Invocations.Count == 1;
            },
            quest => quest.Group != QuestExtensions.ClassQuestGroup).ConfigureAwait(false);
        AssertCounts(once, repeatable);
    }

    /// <summary>The same for the list of the NPC.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task FinishedQuestsArentListedAgainAsync(string season)
    {
        var (once, repeatable) = await this.FinishAllAsync(
            season,
            (player, quest) => Task.FromResult(player.GetAvailableQuestsOfOpenedNpc().Contains(quest))).ConfigureAwait(false);
        AssertCounts(once, repeatable);
    }

    /// <summary>The reward of a quest is given once, also when another quest of the group was finished after it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RewardIsGivenOnceAsync()
    {
        await this.LoadAsync("s6").ConfigureAwait(false);
        var player = await this.CreatePlayerAsync(CharacterClassNumber.FairyElf, ElfSoldierNumber, 10).ConfigureAwait(false);
        foreach (var number in new short[] { 77, 83, 77, 83, 77 })
        {
            await new QuestStartAction().StartQuestAsync(player, EpisodeOneGroup, number).ConfigureAwait(false);
            await new QuestCompletionAction().CompleteQuestAsync(player, EpisodeOneGroup, number).ConfigureAwait(false);
        }

        Assert.That(player.Money, Is.EqualTo(30_000 + 10_000));
        Assert.That(player.GetQuestState(EpisodeOneGroup)!.FinishedQuestNumbers, Is.EqualTo("77,83"));
    }

    /// <summary>
    /// Two quests of the elf have the same starting number. The second one is reached after the first one, and then
    /// none of them is left.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task QuestsWithTheSameStartingNumberComeOneAfterTheOtherAsync()
    {
        const short startingNumber = 39;
        await this.LoadAsync("s6").ConfigureAwait(false);
        var player = await this.CreatePlayerAsync(CharacterClassNumber.FairyElf, ElfSoldierNumber, 10).ConfigureAwait(false);
        var started = new List<short?>();
        for (var i = 0; i < 3; i++)
        {
            await new QuestStartAction().StartQuestAsync(player, EpisodeOneGroup, startingNumber).ConfigureAwait(false);
            var number = player.GetQuestState(EpisodeOneGroup)?.ActiveQuest?.Number;
            started.Add(number);
            await new QuestCompletionAction().CompleteQuestAsync(player, EpisodeOneGroup, number ?? startingNumber).ConfigureAwait(false);
        }

        Assert.That(started, Is.EqualTo(new short?[] { 40, 41, null }));
        Assert.That(player.GetAvailableQuestsOfOpenedNpc().Any(q => q.Group == EpisodeOneGroup && q.StartingNumber == startingNumber), Is.False);
    }

    /// <summary>
    /// A character of an older version has no list. The last finished quest tells all class quests before it; of the
    /// other groups only this one is known, and it stays finished when others follow.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CharactersOfOlderVersionsKeepWhatIsKnownAsync()
    {
        await this.LoadAsync("s6").ConfigureAwait(false);
        var player = await this.CreatePlayerAsync(CharacterClassNumber.FairyElf, ElfSoldierNumber, 10).ConfigureAwait(false);
        var quests = player.OpenedNpc!.Definition.Quests.Where(q => q.Group == EpisodeOneGroup && q.QualifiedCharacter == player.SelectedCharacter!.CharacterClass).ToDictionary(q => q.Number);
        var state = new BasicModel.CharacterQuestState { Group = EpisodeOneGroup, LastFinishedQuest = quests[77] };
        var classQuests = new BasicModel.CharacterQuestState { Group = QuestExtensions.ClassQuestGroup, LastFinishedQuest = new BasicModel.QuestDefinition { Number = 5 } };
        Assert.Multiple(() =>
        {
            Assert.That(state.HasFinishedForGood(quests[77]), Is.True);
            Assert.That(state.HasFinishedForGood(quests[74]), Is.False, "a smaller number says nothing in this group");
            Assert.That(classQuests.HasFinishedForGood(new BasicModel.QuestDefinition { Number = 4 }), Is.True);
            Assert.That(classQuests.HasFinishedForGood(new BasicModel.QuestDefinition { Number = 6 }), Is.False);
        });

        state.SetFinished(quests[80]);
        Assert.That(state.HasFinishedForGood(quests[77]), Is.True);
        Assert.That(state.LastFinishedQuest, Is.SameAs(quests[80]));
    }

    private static void AssertCounts((int Tested, List<string> Possible) once, (int Tested, List<string> Impossible) repeatable)
    {
        Assert.Multiple(() =>
        {
            Assert.That(once.Tested, Is.GreaterThan(50), "quests which can be done once");
            Assert.That(once.Possible, Is.Empty, "can be done again");
            Assert.That(repeatable.Tested, Is.GreaterThan(100), "quests which can be repeated");
            Assert.That(repeatable.Impossible, Is.Empty, "can't be repeated any more");
        });
    }

    private async Task<((int Tested, List<string> Possible) Once, (int Tested, List<string> Impossible) Repeatable)> FinishAllAsync(
        string season,
        Func<Player, QuestDefinition, Task<bool>> isPossibleAsync,
        Func<QuestDefinition, bool>? filter = null)
    {
        await this.LoadAsync(season).ConfigureAwait(false);
        var tested = (Once: 0, Repeatable: 0);
        var possible = new List<string>();
        var impossible = new List<string>();
        foreach (var characterClass in this._game.CharacterClasses)
        {
            foreach (var npc in this._game.Monsters.Where(m => m.Quests.Count > 0))
            {
                // Players who stay on the map see each other, and every one of them remembers it.
                await using var player = await this.CreatePlayerAsync((CharacterClassNumber)characterClass.Number, npc.Number, 1).ConfigureAwait(false);
                var finished = new List<QuestDefinition>();
                foreach (var quest in npc.Quests.OrderBy(q => q.Group).ThenBy(q => q.Number).Where(filter ?? (_ => true)))
                {
                    player.Attributes![Stats.Level] = Math.Max(1, quest.MinimumCharacterLevel);
                    player.Money = quest.RequiredStartMoney;
                    if (!player.GetAvailableQuestsOfOpenedNpc().Contains(quest))
                    {
                        continue;
                    }

                    Assert.That(await isPossibleAsync(player, quest).ConfigureAwait(false), Is.True, $"{characterClass.Name}: {quest.Group}/{quest.Number} the first time");
                    var state = player.GetQuestState(quest.Group);
                    if (state is null)
                    {
                        state = player.PersistenceContext.CreateNew<CharacterQuestState>();
                        state.Group = quest.Group;
                        player.SelectedCharacter!.QuestStates.Add(state);
                    }

                    state.SetFinished(quest);
                    finished.Add(quest);
                }

                foreach (var quest in finished)
                {
                    player.Attributes![Stats.Level] = Math.Max(1, quest.MinimumCharacterLevel);
                    player.Money = quest.RequiredStartMoney; // Only the finished state may stop it.
                    var isPossible = await isPossibleAsync(player, quest).ConfigureAwait(false);
                    if (quest.Repeatable)
                    {
                        tested.Repeatable++;
                    }
                    else
                    {
                        tested.Once++;
                    }

                    if (isPossible != quest.Repeatable)
                    {
                        (isPossible ? possible : impossible).Add($"{characterClass.Name}: {quest.Group}/{quest.Number}");
                    }
                }
            }
        }

        TestContext.Out.WriteLine($"{season}: {tested.Once} once, {tested.Repeatable} repeatable");
        return ((tested.Once, possible), (tested.Repeatable, impossible));
    }

    private async ValueTask<Player> CreatePlayerAsync(CharacterClassNumber characterClass, short npcNumber, int level)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState>());
        player.SelectedCharacter!.CharacterClass = this._game.CharacterClasses.First(c => c.Number == (byte)characterClass);
        player.Attributes![Stats.Level] = level;
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), this._game.Monsters.First(m => m.Number == npcNumber), player.CurrentMap!);
        return player;
    }

    // Arena runs on Season 6 data, Season 9 on Season 6 data with its own items added.
    private async ValueTask LoadAsync(string season)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initialization = season == "classic"
            ? new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(0, false).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        this._game = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        if (season == "s9")
        {
            await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, this._game).ConfigureAwait(false);
        }

        var mapInitializer = new MapInitializer(this._game, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(this._game, provider, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        this._gameContext = gameContext;
    }
}
