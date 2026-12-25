// <copyright file="IllusionTempleContextTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.NPC;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using Moq;

/// <summary>
/// Tests the illusion temple event: team assignment, the statue/relic loop, scoring, and the
/// end-of-game reward flow.
/// </summary>
/// <remarks>
/// <see cref="MiniGameContext"/> auto-starts a real-time countdown (via <c>RunGameAsync</c>) as soon as
/// it's constructed, and that countdown is clamped to at least 30 seconds - far too slow for a test
/// suite. Instead, these tests build a fully wired <see cref="IllusionTempleContext"/> and drive its
/// lifecycle hooks (<c>OnGameStartAsync</c>, <c>GameEndedAsync</c>, ...) directly via reflection, so
/// each scenario runs deterministically without waiting on the real timers.
/// </remarks>
[TestFixture]
[NonParallelizable]
public class IllusionTempleContextTest
{
    private const short StatueNumber = 380;
    private const short AlliedStorageNumber = 383;
    private const short IllusionStorageNumber = 384;

    /// <summary>
    /// While the entrance is open, players can join - once it's closed (e.g. because the entrance
    /// duration elapsed), further entries are refused.
    /// </summary>
    [Test]
    public async ValueTask EntranceAcceptsPlayersOnlyWhileOpenAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var player = await CreatePlayerAsync(gameContext).ConfigureAwait(false);

        var resultWhileOpen = await illusionTemple.TryEnterAsync(player).ConfigureAwait(false);

        await InvokePrivateAsync(illusionTemple, "CloseEntranceAsync").ConfigureAwait(false);
        var latePlayer = await CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var resultAfterClose = await illusionTemple.TryEnterAsync(latePlayer).ConfigureAwait(false);

        Assert.That(resultWhileOpen, Is.EqualTo(EnterResult.Success));
        Assert.That(resultAfterClose, Is.EqualTo(EnterResult.NotOpen));

    }

    /// <summary>
    /// If the player count drops below the configured minimum while a match is running (e.g. a player
    /// disconnects), the event is finished right away instead of continuing with too few participants.
    /// </summary>
    [Test]
    public async ValueTask FinishesWhenTooFewPlayersRemainAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        await SetPlayingStateAsync(illusionTemple).ConfigureAwait(false);
        var gameEnded = GetGameEndedToken(illusionTemple);
        Assert.That(gameEnded.IsCancellationRequested, Is.False);

        await illusionTemple.Map.RemoveAsync(players[0]).ConfigureAwait(false);

        // The leaving player is gone from the event...
        Assert.That(illusionTemple.PlayerCount, Is.LessThan(2));

        // ...and the match is actually finished, rather than continuing with a single participant.
        Assert.That(gameEnded.IsCancellationRequested, Is.True);
    }

    /// <summary>
    /// An even number of players is split into two equally sized teams.
    /// </summary>
    [TestCase(2)]
    [TestCase(4)]
    [TestCase(10)]
    public async ValueTask SplitsAnEvenPlayerCountIntoEqualTeamsAsync(int playerCount)
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, playerCount).ConfigureAwait(false);

        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);

        var teamCounts = players
            .Select(p => GetTeamOf(illusionTemple, p))
            .GroupBy(t => t)
            .ToDictionary(g => g.Key, g => g.Count());

        Assert.That(teamCounts.Values, Has.All.EqualTo(playerCount / 2));
        Assert.That(teamCounts.Keys, Is.EquivalentTo(new[] { IllusionTempleTeam.AlliedForces, IllusionTempleTeam.IllusionForces }));

    }

    /// <summary>
    /// An odd number of players still gets split as evenly as possible - one team gets one extra
    /// member, the difference between the two teams is never more than one.
    /// </summary>
    [TestCase(3)]
    [TestCase(5)]
    [TestCase(9)]
    public async ValueTask SplitsAnOddPlayerCountAsEvenlyAsPossibleAsync(int playerCount)
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, playerCount).ConfigureAwait(false);

        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);

        var teamCounts = players
            .Select(p => GetTeamOf(illusionTemple, p))
            .GroupBy(t => t)
            .ToDictionary(g => g.Key, g => g.Count());

        Assert.That(teamCounts.Values.Sum(), Is.EqualTo(playerCount));
        Assert.That(Math.Abs(teamCounts.Values.Max() - teamCounts.Values.Min()), Is.LessThanOrEqualTo(1));

    }

    /// <summary>
    /// Starting the game assigns every player a team - <see cref="MiniGameContext.GetSpawnGate"/> only
    /// resolves to a gate for players who made it into a team.
    /// </summary>
    [Test]
    public async ValueTask GameStartAssignsEveryPlayerASpawnGateAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);

        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);

        foreach (var player in players)
        {
            Assert.That(illusionTemple.GetSpawnGate(player), Is.Not.Null);
        }

    }

    /// <summary>
    /// Talking to the stone statue grants the sacred relic item and marks the player as its carrier -
    /// the client is informed who the new carrier is.
    /// </summary>
    [Test]
    public async ValueTask TalkingToTheStatueGrantsTheRelicAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var player = players[0];
        player.OpenedNpc = CreateStatueNpc(illusionTemple);

        await illusionTemple.TalkToNpcStoneStatueAsync(player).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Any(IsRelicItem), Is.True);
        Assert.That(GetRelicCarrier(illusionTemple), Is.EqualTo(player));

    }

    /// <summary>K4: the sacred relic given by the statue gets a MiniGame origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask TheRelicGetsAnOriginAsync()
    {
        HNMO.Interfaces.ItemTraceRegistry.ResetForTests();
        try
        {
            var gameContext = CreateGameContext();
            var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
            await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
            var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
            await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
            var player = players[0];
            player.OpenedNpc = CreateStatueNpc(illusionTemple);

            await illusionTemple.TalkToNpcStoneStatueAsync(player).ConfigureAwait(false);

            var relic = player.Inventory!.Items.Single(IsRelicItem);
            var origin = await K4Trace.OriginAsync(relic).ConfigureAwait(false);
            Assert.That(origin?.SourceKind, Is.EqualTo(HNMO.Interfaces.ItemOriginKinds.MiniGame));
            Assert.That(origin!.SourceDetail, Does.Contain("Illusion Temple"));
        }
        finally
        {
            HNMO.Interfaces.ItemTraceRegistry.ResetForTests();
        }
    }

    /// <summary>K4: with a full bag the statue gives no relic, and no origin is written.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask AFullBagGetsNoRelicAndNoOriginAsync()
    {
        HNMO.Interfaces.ItemTraceRegistry.ResetForTests();
        try
        {
            var gameContext = CreateGameContext();
            var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
            await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
            var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
            await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
            var player = players[0];
            player.OpenedNpc = CreateStatueNpc(illusionTemple);
            await K4Trace.FillBagAsync(player).ConfigureAwait(false);

            await illusionTemple.TalkToNpcStoneStatueAsync(player).ConfigureAwait(false);

            Assert.That(player.Inventory!.Items.Any(IsRelicItem), Is.False);
            Assert.That(await K4Trace.QueuedAsync().ConfigureAwait(false), Is.Zero, "no origin");
        }
        finally
        {
            HNMO.Interfaces.ItemTraceRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// When the relic carrier dies, the relic is dropped on the ground and can be picked up by another
    /// participant, who then becomes the new carrier.
    /// </summary>
    [Test]
    public async ValueTask DyingDropsTheRelicAndItCanBePickedUpAgainAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var carrier = players[0];
        var otherPlayer = players[1];
        carrier.OpenedNpc = CreateStatueNpc(illusionTemple);
        await illusionTemple.TalkToNpcStoneStatueAsync(carrier).ConfigureAwait(false);

        // OnPlayerDied is "async void" in production (it's a plain event handler), so its relic-drop
        // logic - including the fire-and-forget continuation which finally clears _relicCarrier once
        // the dropped item lands on the map - keeps running after the reflection call above already
        // returned. Poll briefly instead of asserting immediately.
        await InvokeProtectedAsync(illusionTemple, "OnPlayerDied", [carrier, new DeathInformation(otherPlayer.Id, otherPlayer.Name, default, 0)]).ConfigureAwait(false);
        await WaitUntilAsync(() => GetRelicCarrier(illusionTemple) is null).ConfigureAwait(false);

        Assert.That(carrier.Inventory!.Items.Any(IsRelicItem), Is.False);
        Assert.That(GetRelicCarrier(illusionTemple), Is.Null);

        var droppedRelic = illusionTemple.Map.GetDropsInRange(carrier.Position, 5).OfType<DroppedItem>().FirstOrDefault(d => IsRelicItem(d.Item));
        Assert.That(droppedRelic, Is.Not.Null);

        await InvokeProtectedAsync(illusionTemple, "OnPlayerPickedUpItemAsync", [(otherPlayer, (ILocateable)droppedRelic!)]).ConfigureAwait(false);

        Assert.That(GetRelicCarrier(illusionTemple), Is.EqualTo(otherPlayer));

    }

    /// <summary>
    /// When nobody picks up the dropped relic, a new statue appears. When somebody picks it up, there is none.
    /// </summary>
    /// <param name="isPickedUp">Whether the relic is picked up.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask ADisappearedRelicBringsANewStatueAsync(bool isPickedUp)
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        await EventTestHelper.SetStateAsync(illusionTemple, MiniGameState.Playing).ConfigureAwait(false);
        players[0].OpenedNpc = CreateStatueNpc(illusionTemple);
        await illusionTemple.TalkToNpcStoneStatueAsync(players[0]).ConfigureAwait(false);
        await InvokeProtectedAsync(illusionTemple, "OnPlayerDied", [players[0], new DeathInformation(players[1].Id, players[1].Name, default, 0)]).ConfigureAwait(false);
        await WaitUntilAsync(() => GetRelicCarrier(illusionTemple) is null).ConfigureAwait(false);
        var relic = illusionTemple.Map.GetDropsInRange(players[0].Position, 5).OfType<DroppedItem>().First(d => IsRelicItem(d.Item));
        var statues = 0;
        illusionTemple.Map.ObjectAdded += args =>
        {
            statues += args.Object is NonPlayerCharacter { Definition.Number: StatueNumber } ? 1 : 0;
            return ValueTask.CompletedTask;
        };

        if (isPickedUp)
        {
            Assert.That((await relic.TryPickUpByAsync(players[0]).ConfigureAwait(false)).Success, Is.True);
        }
        else
        {
            await relic.DisposeAsync().ConfigureAwait(false);
        }

        Assert.That(statues, Is.EqualTo(isPickedUp ? 0 : 1));
    }

    /// <summary>
    /// Delivering the relic to the carrier's own team storage scores a point for that team and clears
    /// the carrier state, so the relic can be granted again from the next statue.
    /// </summary>
    [Test]
    public async ValueTask DeliveringTheRelicScoresAPointAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var carrier = players.First(p => GetTeamOf(illusionTemple, p) == IllusionTempleTeam.AlliedForces);
        carrier.OpenedNpc = CreateStatueNpc(illusionTemple);
        await illusionTemple.TalkToNpcStoneStatueAsync(carrier).ConfigureAwait(false);

        await illusionTemple.TalkToNpcTeamStorageAsync(AlliedStorageNumber, carrier).ConfigureAwait(false);

        Assert.That(illusionTemple.Score.AlliedForcesScore, Is.EqualTo(1));
        Assert.That(carrier.Inventory!.Items.Any(IsRelicItem), Is.False);
        Assert.That(GetRelicCarrier(illusionTemple), Is.Null);

    }

    /// <summary>
    /// The team which reaches 7 points wins at once - delivering the 7th relic ends the game.
    /// </summary>
    [Test]
    public async ValueTask DeliveringTheSeventhPointEndsTheGameAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var carrier = players.First(p => GetTeamOf(illusionTemple, p) == IllusionTempleTeam.AlliedForces);
        illusionTemple.Score.IncreaseScore(IllusionTempleTeam.AlliedForces, 6);
        carrier.OpenedNpc = CreateStatueNpc(illusionTemple);
        await illusionTemple.TalkToNpcStoneStatueAsync(carrier).ConfigureAwait(false);
        var gameEnded = GetGameEndedToken(illusionTemple);
        Assert.That(gameEnded.IsCancellationRequested, Is.False);

        await illusionTemple.TalkToNpcTeamStorageAsync(AlliedStorageNumber, carrier).ConfigureAwait(false);

        Assert.That(illusionTemple.Score.AlliedForcesScore, Is.EqualTo(7));
        Assert.That(gameEnded.IsCancellationRequested, Is.True);
    }

    /// <summary>
    /// Delivering the relic to the OTHER team's storage doesn't score anything - a carrier can only
    /// score for his own side.
    /// </summary>
    [Test]
    public async ValueTask DeliveringTheRelicToTheEnemyStorageDoesNotScoreAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var carrier = players.First(p => GetTeamOf(illusionTemple, p) == IllusionTempleTeam.AlliedForces);
        carrier.OpenedNpc = CreateStatueNpc(illusionTemple);
        await illusionTemple.TalkToNpcStoneStatueAsync(carrier).ConfigureAwait(false);

        await illusionTemple.TalkToNpcTeamStorageAsync(IllusionStorageNumber, carrier).ConfigureAwait(false);

        Assert.That(illusionTemple.Score.AlliedForcesScore, Is.EqualTo(0));
        Assert.That(illusionTemple.Score.IllusionForcesScore, Is.EqualTo(0));
        Assert.That(GetRelicCarrier(illusionTemple), Is.EqualTo(carrier));

    }

    /// <summary>
    /// When the game ends, the winning team's members are granted experience, which is reported back
    /// per player - a losing player gets nothing.
    /// </summary>
    [Test]
    public async ValueTask GameEndGrantsExperienceToTheWinningTeamAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var winner = players.First(p => GetTeamOf(illusionTemple, p) == IllusionTempleTeam.AlliedForces);
        var loser = players.First(p => GetTeamOf(illusionTemple, p) == IllusionTempleTeam.IllusionForces);
        illusionTemple.Score.IncreaseScore(IllusionTempleTeam.AlliedForces, 2);
        var winnerExperienceBefore = winner.SelectedCharacter!.Experience;
        var loserExperienceBefore = loser.SelectedCharacter!.Experience;

        await InvokeProtectedAsync(illusionTemple, "GameEndedAsync", [(ICollection<Player>)players]).ConfigureAwait(false);

        Assert.That(winner.SelectedCharacter!.Experience, Is.GreaterThan(winnerExperienceBefore));
        Assert.That(loser.SelectedCharacter!.Experience, Is.EqualTo(loserExperienceBefore));

        await illusionTemple.ClaimRewardAsync(winner).ConfigureAwait(false);
        await illusionTemple.ClaimRewardAsync(loser).ConfigureAwait(false);

    }

    /// <summary>
    /// Besides experience, a winner can also be rewarded with an item (e.g. a jewel). Unlike experience,
    /// which is granted right away, the item is only handed out once the winner actually claims his
    /// reward (<see cref="IllusionTempleContext.ClaimRewardAsync"/>) - matching the "close the result
    /// dialog to get compensated" flow of the original event. A losing player gets neither.
    /// </summary>
    [Test]
    public async ValueTask GameEndGrantsExperienceAndAnItemRewardToTheWinnerAsync()
    {
        var jewelDefinition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 16, Name = "Jewel of Life" };
        var gameContext = CreateGameContext(dropGenerator: new SingleItemDropGenerator(jewelDefinition));
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2, includeItemReward: true);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var winner = players.First(p => GetTeamOf(illusionTemple, p) == IllusionTempleTeam.AlliedForces);
        var loser = players.First(p => GetTeamOf(illusionTemple, p) == IllusionTempleTeam.IllusionForces);
        illusionTemple.Score.IncreaseScore(IllusionTempleTeam.AlliedForces, 2);

        await InvokeProtectedAsync(illusionTemple, "GameEndedAsync", [(ICollection<Player>)players]).ConfigureAwait(false);

        // The item isn't granted yet at game-end time - only the experience is.
        Assert.That(winner.Inventory!.Items.Any(i => i.Definition == jewelDefinition), Is.False);

        await illusionTemple.ClaimRewardAsync(winner).ConfigureAwait(false);
        await illusionTemple.ClaimRewardAsync(loser).ConfigureAwait(false);

        Assert.That(winner.Inventory!.Items.Any(i => i.Definition == jewelDefinition), Is.True);
        Assert.That(loser.Inventory!.Items.Any(i => i.Definition == jewelDefinition), Is.False);

    }

    /// <summary>
    /// Every winner gets the Zen and the drawn item right when the game ends, without closing the result, and only once.
    /// A losing player gets nothing.
    /// </summary>
    [Test]
    public async ValueTask GameEndGivesThePrizeToEveryWinnerOnceAsync()
    {
        var gameContext = CreateGameContext();
        var jewel = AddPrizeJewel(gameContext);
        SetPrize(gameContext, new PrizeBag { Zen = 1234, Groups = [new PrizeGroup { Chance = 100, Items = [new PrizeItem { Group = 14, Number = 13 }] }] });
        await using var illusionTemple = await CreateContextAsync(gameContext, CreateDefinition(gameContext, minimumPlayerCount: 2)).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 4).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var winners = players.Where(p => GetTeamOf(illusionTemple, p) == IllusionTempleTeam.AlliedForces).ToList();
        var losers = players.Except(winners).ToList();
        illusionTemple.Score.IncreaseScore(IllusionTempleTeam.AlliedForces, 2);
        var moneyBefore = players.ToDictionary(p => p, p => p.Money);

        await InvokeProtectedAsync(illusionTemple, "GameEndedAsync", [(ICollection<Player>)players]).ConfigureAwait(false);

        Assert.That(winners, Has.Count.EqualTo(2));
        AssertPrizes();
        foreach (var player in players)
        {
            await illusionTemple.ClaimRewardAsync(player).ConfigureAwait(false);
        }

        AssertPrizes();

        void AssertPrizes()
        {
            Assert.That(winners.Select(p => p.Money - moneyBefore[p]), Is.All.EqualTo(1234));
            Assert.That(winners.Select(p => p.Inventory!.Items.Count(i => i.Definition == jewel)), Is.All.EqualTo(1));
            Assert.That(losers.Select(p => p.Money - moneyBefore[p]), Is.All.EqualTo(0));
            Assert.That(losers.Select(p => p.Inventory!.Items.Count(i => i.Definition == jewel)), Is.All.EqualTo(0));
        }
    }

    /// <summary>
    /// A host who takes all items off the list leaves only the Zen; the original prize gives 300,000.
    /// </summary>
    /// <param name="isOriginal">Whether the settings are the original ones.</param>
    /// <param name="zen">The expected Zen.</param>
    [TestCase(true, 300_000)]
    [TestCase(false, 0)]
    public async ValueTask ThePrizeIsWhatTheHostSetAsync(bool isOriginal, int zen)
    {
        var gameContext = CreateGameContext();
        if (!isOriginal)
        {
            SetPrize(gameContext, new PrizeBag());
        }

        await using var illusionTemple = await CreateContextAsync(gameContext, CreateDefinition(gameContext, minimumPlayerCount: 2)).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var winner = players.First(p => GetTeamOf(illusionTemple, p) == IllusionTempleTeam.AlliedForces);
        illusionTemple.Score.IncreaseScore(IllusionTempleTeam.AlliedForces, 2);
        var before = (winner.Money, winner.Inventory!.Items.Count());

        await InvokeProtectedAsync(illusionTemple, "GameEndedAsync", [(ICollection<Player>)players]).ConfigureAwait(false);

        Assert.That((winner.Money, winner.Inventory!.Items.Count()), Is.EqualTo((before.Money + zen, before.Item2)));
    }

    /// <summary>
    /// Talking to the entrance npc opens the illusion temple dialog and reports how many players are
    /// currently in each temple, so the client can show it next to the invite.
    /// </summary>
    [Test]
    public async ValueTask TalkingToTheEntranceNpcShowsTheUserCountsAsync()
    {
        var gameContext = CreateGameContext();
        var player = await CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var map = await gameContext.GetMapAsync(0).ConfigureAwait(false);
        var npcDefinition = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = 229,
            NpcWindow = NpcWindow.IllusionTemple,
        };
        var npc = new NonPlayerCharacter(new HNMO.Persistence.BasicModel.MonsterSpawnArea { GameMap = map!.Definition }, npcDefinition, map);

        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        // No illusion temple is configured in this game context, so the dialog opens without throwing
        // and simply reports no members - the important part is that talking to the npc is routed here
        // at all and doesn't fall into the "talking not implemented" fallback.
        Assert.That(player.OpenedNpc, Is.EqualTo(npc));

        await gameContext.RemovePlayerAsync(player).ConfigureAwait(false);
    }

    /// <summary>
    /// A player who leaves the waiting room doesn't end the event for the others. When there are too few players in the
    /// end, the waiting one gets the fee and the ticket back.
    /// </summary>
    /// <param name="ticketUses">The uses of the ticket.</param>
    [TestCase(1)]
    [TestCase(3)]
    public async ValueTask LeavingTheWaitingRoomDoesNotCostTheOthersTheirTicketAsync(byte ticketUses)
    {
        var gameContext = CreateGameContext();
        gameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        definition.EntranceFee = 100;
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        var waiting = players[1];
        waiting.SelectedCharacter!.Id = Guid.NewGuid();
        var ticketDefinition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 13, Number = 51, Width = 1, Height = 1, Durability = 1, MaximumItemLevel = 6 };
        var ticket = new HNMO.Persistence.BasicModel.Item { Definition = ticketDefinition, Level = 3, Durability = ticketUses };
        await waiting.Inventory!.AddItemAsync(ticket).ConfigureAwait(false);
        await MiniGameTickets.UseAsync(waiting, ticket).ConfigureAwait(false);
        Assert.That(waiting.Inventory.Items.Count(), Is.EqualTo(ticketUses > 1 ? 1 : 0), "test setup");

        await illusionTemple.Map.RemoveAsync(players[0]).ConfigureAwait(false);

        Assert.That(GetGameEndedToken(illusionTemple).IsCancellationRequested, Is.False);
        await StartGameAsync(illusionTemple, [waiting]).ConfigureAwait(false);
        Assert.That(waiting.Money, Is.EqualTo(100));
        var returned = waiting.Inventory.Items.Single();
        Assert.That((returned.Definition, returned.Level, returned.Durability), Is.EqualTo(((ItemDefinition)ticketDefinition, (byte)3, (double)ticketUses)));
        await illusionTemple.Tickets.ReturnAsync(waiting).ConfigureAwait(false);
        Assert.That(waiting.Inventory.Items.Single().Durability, Is.EqualTo((double)ticketUses), "only once");
    }

    /// <summary>
    /// A player who loses the connection and comes back is in his team again, with his skill points, the party and the
    /// prize of the winners.
    /// </summary>
    [Test]
    public async ValueTask AReconnectedPlayerIsInHisTeamAgainAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 4).ConfigureAwait(false);
        foreach (var player in players)
        {
            player.SelectedCharacter!.Id = Guid.NewGuid();
        }

        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var lost = players[0];
        var team = GetTeamOf(illusionTemple, lost);
        var teamMate = players.Skip(1).Single(p => GetTeamOf(illusionTemple, p) == team);
        await InvokePrivateAsync(illusionTemple, "AwardSkillPointsAsync", lost, 7).ConfigureAwait(false);
        illusionTemple.RememberDisconnectedPlayer(lost);
        await illusionTemple.Map.RemoveAsync(lost).ConfigureAwait(false);

        var reconnected = await CreatePlayerAsync(gameContext, "Player0").ConfigureAwait(false);
        reconnected.SelectedCharacter!.Id = lost.SelectedCharacter!.Id;
        Assert.That(await illusionTemple.TryRejoinAsync(reconnected).ConfigureAwait(false), Is.True);
        await illusionTemple.Map.AddAsync(reconnected).ConfigureAwait(false);

        Assert.That(GetTeamOf(illusionTemple, reconnected), Is.EqualTo(team));
        Assert.That(reconnected.Party, Is.Not.Null.And.SameAs(teamMate.Party));
        Mock.Get(reconnected.ViewPlugIns.GetPlugIn<IIllusionTempleSkillPointUpdateViewPlugin>()!)
            .Verify(v => v.UpdateSkillPointsAsync(17), Times.Once);

        illusionTemple.Score.IncreaseScore(team, 2);
        var experience = reconnected.SelectedCharacter.Experience;
        await InvokeProtectedAsync(illusionTemple, "GameEndedAsync", [(ICollection<Player>)[reconnected]]).ConfigureAwait(false);
        Assert.That(reconnected.SelectedCharacter.Experience, Is.GreaterThan(experience));
    }

    /// <summary>
    /// The barriers between the bases and the arena are the water tiles of the map. They open on the server
    /// when the battle starts, like in the client, while the other blocked tiles stay blocked.
    /// </summary>
    [Test]
    public async ValueTask GameStartOpensTheArenaBarriersAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 1);
        var terrainData = definition.Entrance!.Map!.TerrainData!;
        terrainData[TerrainDataOffset(143, 51)] = (byte)TerrainAttributeType.Water;
        terrainData[TerrainDataOffset(196, 118)] = (byte)TerrainAttributeType.Water;
        terrainData[TerrainDataOffset(150, 60)] = (byte)TerrainAttributeType.Blocked;
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 1).ConfigureAwait(false);
        var walkMap = illusionTemple.Map.Terrain.WalkMap;
        var barriersClosedBeforeStart = !walkMap[143, 51] && !walkMap[196, 118];

        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);

        Assert.That(barriersClosedBeforeStart, Is.True);
        Assert.That(walkMap[143, 51], Is.True);
        Assert.That(walkMap[196, 118], Is.True);
        Assert.That(walkMap[150, 60], Is.False);
    }

    /// <summary>
    /// Killing one of the roaming arena monsters of any temple, from the first one (386) to the ones of
    /// temple 6 (401 to 403), grants the killer skill points.
    /// </summary>
    /// <param name="monsterNumber">The number of the killed arena monster.</param>
    [TestCase((short)386)]
    [TestCase((short)399)]
    [TestCase((short)400)]
    [TestCase((short)403)]
    public async ValueTask KillingAnArenaMonsterGrantsSkillPointsAsync(short monsterNumber)
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 1);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 1).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var killer = players[0];
        var skillPoints = GetSkillPoints(illusionTemple);
        var pointsBefore = skillPoints[killer];
        var monster = await CreateMonsterAsync(illusionTemple, gameContext, monsterNumber).ConfigureAwait(false);

        await InvokeProtectedAsync(
            illusionTemple,
            "OnMonsterDied",
            [monster, new DeathInformation(killer.Id, killer.Name, default, 0)]).ConfigureAwait(false);

        await WaitUntilAsync(() => skillPoints[killer] > pointsBefore).ConfigureAwait(false);
        Assert.That(skillPoints[killer], Is.EqualTo(pointsBefore + 2));
    }

    /// <summary>
    /// Restraint ends the walk of its target at once, instead of letting it walk the steps which are still queued.
    /// </summary>
    [Test]
    public async ValueTask RestraintStopsTheWalkOfTheTargetAsync()
    {
        const ushort restraint = 211;
        var gameContext = CreateGameContext();
        gameContext.Configuration.MagicEffects.Add(new HNMO.Persistence.BasicModel.MagicEffectDefinition { Number = (short)restraint });
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        await SetPlayingStateAsync(illusionTemple).ConfigureAwait(false);
        var caster = players[0];
        var target = players.Single(p => GetTeamOf(illusionTemple, p) != GetTeamOf(illusionTemple, caster));
        target.Attributes!.AddElement(new SimpleElement(0.0001f, AggregateType.AddRaw), Stats.MovementSpeedFactor);
        var from = target.Position;
        await caster.MoveAsync(from).ConfigureAwait(false);
        var middle = new Point((byte)(from.X + 1), from.Y);
        var to = new Point((byte)(from.X + 2), from.Y);
        await target.WalkToAsync(to, new WalkingStep[] { new(from, middle, from.GetDirectionTo(middle)), new(middle, to, middle.GetDirectionTo(to)) }).ConfigureAwait(false);
        Assert.That(target.IsWalking, Is.True);

        await illusionTemple.UseSkillAsync(caster, restraint, target.Id).ConfigureAwait(false);

        var view = Mock.Get(caster.ViewPlugIns.GetPlugIn<IIllusionTempleSkillUsageResultViewPlugin>()!);
        view.Verify(v => v.ShowSkillUsageResultAsync(true, restraint, It.IsAny<ushort>(), It.IsAny<ushort>()), Times.Once);
        Assert.That(target.IsWalking, Is.False);
    }

    /// <summary>
    /// A player who leaves the waiting room before the start doesn't end the event for the others: they can
    /// still enter until the entrance closes.
    /// </summary>
    [Test]
    public async ValueTask LeavingBeforeTheStartKeepsTheEventOpenAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 1).ConfigureAwait(false);

        await illusionTemple.Map.RemoveAsync(players[0]).ConfigureAwait(false);

        Assert.That(GetGameEndedToken(illusionTemple).IsCancellationRequested, Is.False);
        Assert.That(illusionTemple.State, Is.EqualTo(MiniGameState.Open));
        var latePlayer = await CreatePlayerAsync(gameContext).ConfigureAwait(false);
        Assert.That(await illusionTemple.TryEnterAsync(latePlayer).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
    }

    /// <summary>
    /// The client names its own player by the constant player id: a player who casts the Order of Protection on
    /// himself gets it, and the result names him by that id as source and target, so his client shows the effect.
    /// </summary>
    [Test]
    public async ValueTask OrderOfProtectionOnHimselfIsAnsweredWithTheConstantPlayerIdAsync()
    {
        const ushort orderOfProtection = 210;
        var gameContext = CreateGameContext();
        gameContext.Configuration.MagicEffects.Add(new HNMO.Persistence.BasicModel.MagicEffectDefinition { Number = (short)orderOfProtection });
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 1);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 1).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var player = players[0];
        Assert.That(player.Id, Is.Not.EqualTo(ViewExtensions.ConstantPlayerId), "the map id must differ for this test to mean anything");
        await SetPlayingStateAsync(illusionTemple).ConfigureAwait(false);

        await illusionTemple.UseSkillAsync(player, orderOfProtection, ViewExtensions.ConstantPlayerId).ConfigureAwait(false);

        var view = Mock.Get(player.ViewPlugIns.GetPlugIn<IIllusionTempleSkillUsageResultViewPlugin>()!);
        view.Verify(v => v.ShowSkillUsageResultAsync(true, orderOfProtection, ViewExtensions.ConstantPlayerId, ViewExtensions.ConstantPlayerId), Times.Once);
    }

    /// <summary>
    /// The cyclic state names the receiving player by the constant player id when he carries the relic, and his team
    /// mates by their ids on the map, which is how his client knows them.
    /// </summary>
    [Test]
    public async ValueTask StateNamesTheReceiverByTheConstantPlayerIdAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 4).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var receiver = players[0];
        var teamMate = players.Skip(1).First(p => GetTeamOf(illusionTemple, p) == GetTeamOf(illusionTemple, receiver));
        Assert.That(receiver.Id, Is.Not.EqualTo(ViewExtensions.ConstantPlayerId), "the map id must differ for this test to mean anything");
        SetRelicCarrier(illusionTemple, receiver);
        var view = Mock.Get(receiver.ViewPlugIns.GetPlugIn<IIllusionTempleStateViewPlugin>()!);
        view.Invocations.Clear();

        await InvokePrivateAsync(illusionTemple, "UpdateStateAsync", receiver).ConfigureAwait(false);

        view.Verify(
            v => v.UpdateStateAsync(
                It.IsAny<TimeSpan>(),
                It.IsAny<byte>(),
                It.IsAny<byte>(),
                It.IsAny<IllusionTempleTeam>(),
                It.Is<IReadOnlyCollection<(ushort PlayerId, byte MapNumber, byte PositionX, byte PositionY)>>(members =>
                    members.Any(m => m.PlayerId == teamMate.Id)),
                It.Is<(ushort PlayerId, byte PositionX, byte PositionY)?>(carrier =>
                    carrier.HasValue && carrier.Value.PlayerId == ViewExtensions.ConstantPlayerId)),
            Times.AtLeastOnce,
            "the running game may send its cyclic update as well");
    }

    /// <summary>
    /// A successful skill is shown on the client of every player in the temple, not only on the caster's, and each
    /// one gets the ids as he knows them: the caster by the constant player id, the others by the caster's map id.
    /// </summary>
    [Test]
    public async ValueTask SuccessfulSkillResultGoesToEveryPlayerAsync()
    {
        const ushort orderOfProtection = 210;
        var gameContext = CreateGameContext();
        gameContext.Configuration.MagicEffects.Add(new HNMO.Persistence.BasicModel.MagicEffectDefinition { Number = (short)orderOfProtection });
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        await SetPlayingStateAsync(illusionTemple).ConfigureAwait(false);
        var caster = players[0];
        var onlooker = players[1];

        await illusionTemple.UseSkillAsync(caster, orderOfProtection, ViewExtensions.ConstantPlayerId).ConfigureAwait(false);

        var casterView = Mock.Get(caster.ViewPlugIns.GetPlugIn<IIllusionTempleSkillUsageResultViewPlugin>()!);
        casterView.Verify(v => v.ShowSkillUsageResultAsync(true, orderOfProtection, ViewExtensions.ConstantPlayerId, ViewExtensions.ConstantPlayerId), Times.Once);
        var onlookerView = Mock.Get(onlooker.ViewPlugIns.GetPlugIn<IIllusionTempleSkillUsageResultViewPlugin>()!);
        onlookerView.Verify(v => v.ShowSkillUsageResultAsync(true, orderOfProtection, caster.Id, caster.Id), Times.Once);
    }

    /// <summary>
    /// A failed skill is only answered to the caster; the other players' clients have nothing to show.
    /// </summary>
    [Test]
    public async ValueTask FailedSkillResultGoesOnlyToTheCasterAsync()
    {
        const ushort restraint = 211;
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        await SetPlayingStateAsync(illusionTemple).ConfigureAwait(false);
        var caster = players[0];
        var onlooker = players[1];

        // Restraint without a target fails.
        await illusionTemple.UseSkillAsync(caster, restraint, 0).ConfigureAwait(false);

        var casterView = Mock.Get(caster.ViewPlugIns.GetPlugIn<IIllusionTempleSkillUsageResultViewPlugin>()!);
        casterView.Verify(v => v.ShowSkillUsageResultAsync(false, restraint, ViewExtensions.ConstantPlayerId, It.IsAny<ushort>()), Times.Once);
        var onlookerView = Mock.Get(onlooker.ViewPlugIns.GetPlugIn<IIllusionTempleSkillUsageResultViewPlugin>()!);
        onlookerView.Verify(v => v.ShowSkillUsageResultAsync(It.IsAny<bool>(), It.IsAny<ushort>(), It.IsAny<ushort>(), It.IsAny<ushort>()), Times.Never);
    }

    /// <summary>
    /// The dropped relic can only be picked up by the participants of the match - a player who is not
    /// part of it can't take it, no matter how long it has been on the ground.
    /// </summary>
    [Test]
    public async ValueTask DroppedRelicCanOnlyBePickedUpByParticipantsAsync()
    {
        var gameContext = CreateGameContext();
        var definition = CreateDefinition(gameContext, minimumPlayerCount: 2);
        await using var illusionTemple = await CreateContextAsync(gameContext, definition).ConfigureAwait(false);
        var players = await EnterPlayersAsync(illusionTemple, gameContext, 2).ConfigureAwait(false);
        await StartGameAsync(illusionTemple, players).ConfigureAwait(false);
        var carrier = players[0];
        var otherParticipant = players[1];
        var outsider = await CreatePlayerAsync(gameContext, "Outsider").ConfigureAwait(false);
        carrier.OpenedNpc = CreateStatueNpc(illusionTemple);
        await illusionTemple.TalkToNpcStoneStatueAsync(carrier).ConfigureAwait(false);

        await InvokeProtectedAsync(illusionTemple, "OnPlayerDied", [carrier, new DeathInformation(otherParticipant.Id, otherParticipant.Name, default, 0)]).ConfigureAwait(false);
        await WaitUntilAsync(() => GetRelicCarrier(illusionTemple) is null).ConfigureAwait(false);
        var droppedRelic = illusionTemple.Map.GetDropsInRange(carrier.Position, 5).OfType<DroppedItem>().First(d => IsRelicItem(d.Item));

        // The owner priority of the first seconds is not what protects the relic: this flag holds for the whole
        // lifetime of the dropped item.
        Assert.That(droppedRelic.OwnersOnly, Is.True);
        Assert.That(droppedRelic.IsPlayerAnOwner(carrier), Is.True);
        Assert.That(droppedRelic.IsPlayerAnOwner(otherParticipant), Is.True);
        Assert.That(droppedRelic.IsPlayerAnOwner(outsider), Is.False);

        var outsiderResult = await droppedRelic.TryPickUpByAsync(outsider).ConfigureAwait(false);
        Assert.That(outsiderResult.Success, Is.False);
        Assert.That(outsider.Inventory!.Items.Any(IsRelicItem), Is.False);

        var participantResult = await droppedRelic.TryPickUpByAsync(otherParticipant).ConfigureAwait(false);
        Assert.That(participantResult.Success, Is.True);
        Assert.That(otherParticipant.Inventory!.Items.Any(IsRelicItem), Is.True);
    }

    private static bool IsRelicItem(HNMO.DataModel.Entities.Item item) => item.Definition?.Group == 14 && item.Definition?.Number == 64;

    private static IllusionTempleTeam GetTeamOf(IllusionTempleContext context, Player player)
    {
        var gate = context.GetSpawnGate(player);
        Assert.That(gate, Is.Not.Null);
        return gate!.X1 < 150 ? IllusionTempleTeam.AlliedForces : IllusionTempleTeam.IllusionForces;
    }

    /// <summary>
    /// Reads the private <c>_relicCarrier</c> field of <see cref="IllusionTempleContext"/> via
    /// reflection. This is test-only code operating on a type from the same solution (no untrusted
    /// input reaches this reflection call), used because the field has no public accessor - exposing
    /// one purely for tests isn't warranted for a single internal implementation detail.
    /// </summary>
    [SuppressMessage("Security Hotspot", "S3011:Reflection should not be used to increase accessibility of classes, methods, or fields", Justification = "Test-only code reading a private field of a type from this same solution. The member name is a hardcoded literal - no external input reaches this call - and exposing a public accessor purely for tests isn't warranted for an internal implementation detail.")]
    private static Player? GetRelicCarrier(IllusionTempleContext context)
    {
        var field = typeof(IllusionTempleContext).GetField("_relicCarrier", BindingFlags.NonPublic | BindingFlags.Instance);
        return (Player?)field!.GetValue(context);
    }

    /// <summary>
    /// Reads the protected <c>GameEndedToken</c> of the <see cref="MiniGameContext"/> via reflection, which tells
    /// whether the game was finished. Test-only, like <see cref="GetRelicCarrier"/>.
    /// </summary>
    [SuppressMessage("Security Hotspot", "S3011:Reflection should not be used to increase accessibility of classes, methods, or fields", Justification = "Test-only code reading a protected property of a type from this same solution. The member name is a hardcoded literal - no external input reaches this call - and exposing a public accessor purely for tests isn't warranted for an internal implementation detail.")]
    private static CancellationToken GetGameEndedToken(MiniGameContext context)
    {
        var property = typeof(MiniGameContext).GetProperty("GameEndedToken", BindingFlags.NonPublic | BindingFlags.Instance);
        return (CancellationToken)property!.GetValue(context)!;
    }

    private static NonPlayerCharacter CreateStatueNpc(IllusionTempleContext context)
    {
        var spawnArea = context.Map.Definition.MonsterSpawns.First(s => s.MonsterDefinition?.Number == StatueNumber);
        var npc = new NonPlayerCharacter(spawnArea, spawnArea.MonsterDefinition!, context.Map);
        npc.Initialize();
        return npc;
    }

    /// <summary>
    /// Sets the private <c>_relicCarrier</c> field of <see cref="IllusionTempleContext"/> via reflection, to test what
    /// the state reports about the carrier without going through the statue and the pick-up.
    /// </summary>
    [SuppressMessage("Security Hotspot", "S3011:Reflection should not be used to increase accessibility of classes, methods, or fields", Justification = "Test-only code setting a private field of a type from this same solution. The member name is a hardcoded literal - no external input reaches this call - and exposing a public setter purely for tests isn't warranted for an internal implementation detail.")]
    private static void SetRelicCarrier(IllusionTempleContext context, Player carrier)
    {
        var field = typeof(IllusionTempleContext).GetField("_relicCarrier", BindingFlags.NonPublic | BindingFlags.Instance);
        field!.SetValue(context, carrier);
    }

    /// <summary>
    /// Sets the state which the game loop sets after <c>OnGameStartAsync</c>: the tests call that one directly.
    /// </summary>
    [SuppressMessage("Security Hotspot", "S3011:Reflection should not be used to increase accessibility of classes, methods, or fields", Justification = "Test-only code reading a private field of a type from this same solution, to set the state which the real-time game loop would set (see the class remarks). The member name is a hardcoded literal - no external input reaches this call.")]
    private static async ValueTask SetPlayingStateAsync(MiniGameContext context)
    {
        var field = typeof(MiniGameContext).GetField("_players", BindingFlags.NonPublic | BindingFlags.Instance);
        await ((MiniGamePlayerRegistry)field!.GetValue(context)!).SetStateAsync(MiniGameState.Playing).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the private <c>_skillPoints</c> field of <see cref="IllusionTempleContext"/> via reflection.
    /// </summary>
    [SuppressMessage("Security Hotspot", "S3011:Reflection should not be used to increase accessibility of classes, methods, or fields", Justification = "Test-only code reading a private field of a type from this same solution. The member name is a hardcoded literal - no external input reaches this call - and exposing a public accessor purely for tests isn't warranted for an internal implementation detail.")]
    private static ConcurrentDictionary<Player, byte> GetSkillPoints(IllusionTempleContext context)
    {
        var field = typeof(IllusionTempleContext).GetField("_skillPoints", BindingFlags.NonPublic | BindingFlags.Instance);
        return (ConcurrentDictionary<Player, byte>)field!.GetValue(context)!;
    }

    private static async ValueTask<Monster> CreateMonsterAsync(IllusionTempleContext context, IGameContext gameContext, short number)
    {
        var monsterDefinition = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = number, ObjectKind = NpcObjectKind.Monster };
        monsterDefinition.Attributes.Add(new HNMO.Persistence.BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 100 });
        var spawnArea = CreateSpawn(context.Map.Definition, 200, monsterDefinition, 150, 80, SpawnTrigger.AutomaticDuringEvent);
        var monster = new Monster(
            spawnArea,
            monsterDefinition,
            context.Map,
            NullDropGenerator.Instance,
            new Mock<INpcIntelligence>().Object,
            gameContext.PlugInManager,
            gameContext.PathFinderPool);
        monster.Initialize();
        await context.Map.AddAsync(monster).ConfigureAwait(false);
        return monster;
    }

    /// <summary>
    /// Gets the index of a tile in <see cref="GameMapDefinition.TerrainData"/>, which starts with a header of 3 bytes.
    /// </summary>
    private static int TerrainDataOffset(byte x, byte y) => 3 + (y * 256) + x;

    private static ItemDefinition AddPrizeJewel(IGameContext gameContext)
    {
        var jewel = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };
        gameContext.Configuration.Items.Add(jewel);
        return jewel;
    }

    private static void SetPrize(IGameContext gameContext, PrizeBag prize)
    {
        var plugIn = gameContext.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(MiniGameType.IllusionTemple);
        var settings = IllusionTempleStartConfiguration.Default;
        settings.WinnerPrize = prize;
        ((ISupportCustomConfiguration<IllusionTempleStartConfiguration>)plugIn!).Configuration = settings;
    }

    private static async ValueTask StartGameAsync(IllusionTempleContext context, IReadOnlyCollection<Player> players)
    {
        await InvokeProtectedAsync(context, "OnGameStartAsync", [(ICollection<Player>)players.ToList()]).ConfigureAwait(false);
    }

    private static async ValueTask<List<Player>> EnterPlayersAsync(IllusionTempleContext context, IGameContext gameContext, int count)
    {
        var players = new List<Player>();
        for (var i = 0; i < count; i++)
        {
            var player = await CreatePlayerAsync(gameContext, $"Player{i}").ConfigureAwait(false);
            var result = await context.TryEnterAsync(player).ConfigureAwait(false);
            Assert.That(result, Is.EqualTo(EnterResult.Success));

            // TryEnterAsync alone doesn't place the player on the event map. Mirror what the server
            // really does on entry: EnterMiniGameAction warps the player to the event's entrance gate,
            // and the client then acknowledges the map change, which is what actually puts him onto the
            // mini game's map instance.
            await player.WarpToAsync(context.Definition.Entrance!).ConfigureAwait(false);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

            players.Add(player);
        }

        return players;
    }

    private static async ValueTask<Player> CreatePlayerAsync(IGameContext gameContext, string? name = null)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        if (name is { })
        {
            player.SelectedCharacter!.Name = name;
        }

        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.IsAlive = true;
        return player;
    }

    private static async ValueTask<IllusionTempleContext> CreateContextAsync(IGameContext gameContext, MiniGameDefinition definition)
    {
        var context = (IllusionTempleContext)await gameContext.MiniGames.GetOrCreateAsync(definition, null!).ConfigureAwait(false);

        // These tests drive the game start directly - without this, every one of them would sit out the
        // real preparation countdown before the match begins.
        context.PreparationDuration = TimeSpan.Zero;
        return context;
    }

    private static MiniGameDefinition CreateDefinition(IGameContext gameContext, int minimumPlayerCount, int maximumPlayerCount = 10, bool includeItemReward = false)
    {
        var map = CreateMapDefinition();
        gameContext.Configuration.Maps.Add(map);

        // The sacred relic (Group 14, Number 64) - TalkToNpcStoneStatueAsync looks this up by
        // Group/Number, so it has to exist in the configuration's item list.
        if (!gameContext.Configuration.Items.Any(i => i.Group == 14 && i.Number == 64))
        {
            gameContext.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 64, Name = "Cursed Castle Water" });
        }

        // Devias (map number 2) - both OnObjectRemovedFromMapAsync and GameEndedAsync warp
        // participants there.
        if (!gameContext.Configuration.Maps.Any(m => m.Number == 2))
        {
            gameContext.Configuration.Maps.Add(new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 2, TerrainData = new byte[ushort.MaxValue + 3] });
        }

        var definition = new HNMO.Persistence.BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.IllusionTemple,
            MinimumPlayerCount = minimumPlayerCount,
            MaximumPlayerCount = maximumPlayerCount,
            EnterDuration = TimeSpan.FromMinutes(5),
            GameDuration = TimeSpan.FromMinutes(15),
            ExitDuration = TimeSpan.FromMinutes(1),
            MapCreationPolicy = MiniGameMapCreationPolicy.Shared,
            Entrance = map.ExitGates.First(),
        };
        definition.Rewards.Add(new HNMO.Persistence.BasicModel.MiniGameReward
        {
            RewardType = MiniGameRewardType.Experience,
            RewardAmount = 100_000,
            RequiredSuccess = MiniGameSuccessFlags.WinnerOrInWinningParty,
        });

        if (includeItemReward)
        {
            definition.Rewards.Add(new HNMO.Persistence.BasicModel.MiniGameReward
            {
                RewardType = MiniGameRewardType.Item,
                RewardAmount = 1,
                RequiredSuccess = MiniGameSuccessFlags.WinnerOrInWinningParty,
                ItemReward = new HNMO.Persistence.BasicModel.DropItemGroup(),
            });
        }

        return definition;
    }

    /// <summary>
    /// A fake drop generator which always hands out a single item of the given definition, regardless
    /// of the reward's drop item group - used to test that a mini game's item reward actually reaches
    /// the player's inventory, without needing a fully configured drop chance/item pool.
    /// </summary>
    [SuppressMessage("Major Code Smell", "S1172:Unused method parameters should be removed", Justification = "The parameters are required by IDropGenerator; this fake deliberately ignores them and always returns the same item.")]
    private sealed class SingleItemDropGenerator : IDropGenerator
    {
        private readonly ItemDefinition _itemDefinition;

        public SingleItemDropGenerator(ItemDefinition itemDefinition) => this._itemDefinition = itemDefinition;

        public ValueTask<(IEnumerable<Item> Items, uint? Money)> GenerateItemDropsAsync(MonsterDefinition monster, int gainedExperience, Player player)
            => ValueTask.FromResult((Enumerable.Empty<Item>(), default(uint?)));

        public Item? GenerateItemDrop(DropItemGroup group) => new HNMO.Persistence.BasicModel.Item { Definition = this._itemDefinition };

        public (Item? Item, uint? Money, ItemDropEffect DropEffect) GenerateItemDrop(IEnumerable<DropItemGroup> groups)
            => (new HNMO.Persistence.BasicModel.Item { Definition = this._itemDefinition }, null, ItemDropEffect.Undefined);
    }

    private static GameMapDefinition CreateMapDefinition()
    {
        var map = new HNMO.Persistence.BasicModel.GameMapDefinition
        {
            Number = 45,
            TerrainData = new byte[ushort.MaxValue + 3],
        };

        var entrance = new HNMO.Persistence.BasicModel.ExitGate
        {
            Map = map,
            IsSpawnGate = true,
            X1 = 141,
            Y1 = 41,
            X2 = 146,
            Y2 = 45,
        };
        map.ExitGates.Add(entrance);

        var statueDefinition = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = StatueNumber, ObjectKind = NpcObjectKind.Statue };
        var alliedStorageDefinition = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = AlliedStorageNumber, ObjectKind = NpcObjectKind.PassiveNpc };
        var illusionStorageDefinition = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = IllusionStorageNumber, ObjectKind = NpcObjectKind.PassiveNpc };

        map.MonsterSpawns.Add(CreateSpawn(map, 100, statueDefinition, 207, 47, SpawnTrigger.ManuallyForEvent));
        map.MonsterSpawns.Add(CreateSpawn(map, 101, statueDefinition, 134, 121, SpawnTrigger.ManuallyForEvent));
        map.MonsterSpawns.Add(CreateSpawn(map, 112, alliedStorageDefinition, 141, 59, SpawnTrigger.AutomaticDuringEvent));
        map.MonsterSpawns.Add(CreateSpawn(map, 113, illusionStorageDefinition, 194, 113, SpawnTrigger.AutomaticDuringEvent));

        return map;
    }

    private static MonsterSpawnArea CreateSpawn(GameMapDefinition map, short number, MonsterDefinition monsterDefinition, byte x, byte y, SpawnTrigger trigger)
    {
        return new HNMO.Persistence.BasicModel.MonsterSpawnArea
        {
            Id = new Guid(0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)map.Number, (byte)number),
            GameMap = map,
            MonsterDefinition = monsterDefinition,
            Quantity = 1,
            SpawnTrigger = trigger,
            X1 = x,
            X2 = x,
            Y1 = y,
            Y2 = y,
        };
    }

    private static IGameContext CreateGameContext(IDropGenerator? dropGenerator = null)
    {
        // The maximum level has to be set, since experience gain is a no-op above it - the reward tests
        // wouldn't see any experience otherwise.
        return GameContextTestHelper.CreateGameContext(dropGenerator: dropGenerator, maximumLevel: 400);
    }

    private static async ValueTask InvokePrivateAsync(object target, string methodName, params object?[] args)
    {
        await InvokeProtectedAsync(target, methodName, args).ConfigureAwait(false);
    }

    private static async ValueTask InvokeProtectedAsync(object target, string methodName, object?[] args)
    {
        var method = FindMethod(target.GetType(), methodName)
                     ?? throw new MissingMethodException(target.GetType().Name, methodName);
        var result = method.Invoke(target, args);
        await AwaitResultAsync(result).ConfigureAwait(false);
    }

    /// <summary>
    /// Looks up a protected or private instance method by name, walking up the type hierarchy. Used to
    /// invoke <see cref="IllusionTempleContext"/>'s lifecycle hooks (e.g. <c>OnGameStartAsync</c>,
    /// <c>GameEndedAsync</c>) directly in tests, bypassing the real-time countdown that normally drives
    /// them (see the class remarks). This is test-only code operating on a type from the same solution -
    /// <paramref name="methodName"/> is always a hardcoded literal from this test file, never external
    /// input.
    /// </summary>
    [SuppressMessage("Security Hotspot", "S3011:Reflection should not be used to increase accessibility of classes, methods, or fields", Justification = "Test-only code invoking lifecycle hooks of a type from this same solution, bypassing the real-time countdown that normally drives them (see the class remarks). Every method name passed in is a hardcoded literal from this file - no external input reaches this call.")]
    private static MethodInfo? FindMethod(Type type, string methodName)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var method = current.GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (method is not null)
            {
                return method;
            }
        }

        return null;
    }

    private static async ValueTask WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private static async ValueTask AwaitResultAsync(object? result)
    {
        if (result is ValueTask valueTask)
        {
            await valueTask.ConfigureAwait(false);
        }
        else if (result is Task task)
        {
            await task.ConfigureAwait(false);
        }
        else
        {
            // The invoked method was synchronous (e.g. "async void") - there is nothing to await.
        }
    }
}
