// <copyright file="SoccerBattleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.NPC;

/// <summary>
/// Tests for the end of a battle soccer match and the <see cref="GuildWarScore"/>.
/// </summary>
[TestFixture]
public class SoccerBattleTests
{
    private const byte PointsPerGoal = 20;

    /// <summary>
    /// Tests that a match without any of its players on the map is cancelled, so that the field is free again.
    /// </summary>
    [Test]
    public async Task AbandonedMatchFreesTheFieldAsync()
    {
        var map = await CreateMapAsync().ConfigureAwait(false);
        map.AbandonedCheckInterval = TimeSpan.FromMilliseconds(10);
        map.AbandonedTimeout = TimeSpan.FromMilliseconds(50);
        var score = CreateScore();
        map.InitializeBattle();
        await map.StartBattleAsync(score).ConfigureAwait(false);
        Assert.That(map.IsBattleOngoing, Is.True);

        Assert.That(() => map.IsBattleOngoing, Is.False.After(5000, 10));
        Assert.That(score.HasEnded, Is.True);
        Assert.That(score.Winners, Is.Null);
    }

    /// <summary>
    /// Tests that a match goes on as long as one of its players is on the map.
    /// </summary>
    [Test]
    public async Task MatchWithAPlayerOnTheMapGoesOnAsync()
    {
        var map = await CreateMapAsync().ConfigureAwait(false);
        map.AbandonedCheckInterval = TimeSpan.FromMilliseconds(10);
        map.AbandonedTimeout = TimeSpan.FromMilliseconds(50);
        var score = CreateScore();
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GuildWarContext = new GuildWarContext(GuildWarType.Soccer, score, GuildWarTeam.First, null);
        await map.AddAsync(player).ConfigureAwait(false);
        map.InitializeBattle();
        await map.StartBattleAsync(score).ConfigureAwait(false);

        await Task.Delay(300).ConfigureAwait(false);

        Assert.That(map.IsBattleOngoing, Is.True);
        Assert.That(score.HasEnded, Is.False);
    }

    /// <summary>
    /// Tests that a cancelled match ends without a winner and doesn't accept goals anymore.
    /// </summary>
    [Test]
    public void CancelledMatchHasNoWinner()
    {
        var score = CreateScore();
        score.IncreaseFirstGuildScore(PointsPerGoal);

        score.Cancel();
        score.IncreaseFirstGuildScore(PointsPerGoal);

        Assert.That(score.HasEnded, Is.True);
        Assert.That(score.Winners, Is.Null);
        Assert.That(score.FirstGuildScore, Is.EqualTo(PointsPerGoal));
    }

    /// <summary>
    /// Tests that the war ends exactly once, with the guild which reached the maximum score as the winner,
    /// when the last kills of both guilds come at the same time.
    /// </summary>
    [Test]
    public async Task ConcurrentScoresEndTheWarOnceAsync()
    {
        for (var round = 0; round < 200; round++)
        {
            var score = new GuildWarScore { FirstGuildName = "RED", SecondGuildName = "BLUE", MaximumScore = 1 };
            var ended = 0;
            score.PropertyChanged += (_, e) => ended += e.PropertyName == nameof(GuildWarScore.HasEnded) ? 1 : 0;
            using var start = new Barrier(2);
            await Task.WhenAll(
                Task.Run(() =>
                {
                    start.SignalAndWait();
                    score.IncreaseFirstGuildScore();
                }),
                Task.Run(() =>
                {
                    start.SignalAndWait();
                    score.IncreaseSecondGuildScore();
                })).ConfigureAwait(false);

            Assert.That(ended, Is.EqualTo(1));
            Assert.That(score.FirstGuildScore + score.SecondGuildScore, Is.EqualTo(1));
            Assert.That(score.Winners, Is.EqualTo(score.FirstGuildScore == 1 ? GuildWarTeam.First : GuildWarTeam.Second));
        }
    }

    private static GuildWarScore CreateScore() => new()
    {
        FirstGuildName = "RED",
        SecondGuildName = "BLUE",
        MaximumScore = 100,
    };

    private static async Task<SoccerGameMap> CreateMapAsync()
    {
        var definition = new HNMO.Persistence.BasicModel.GameMapDefinition
        {
            Number = 6,
            TerrainData = new byte[ushort.MaxValue + 3],
            BattleZone = new HNMO.Persistence.BasicModel.BattleZoneDefinition
            {
                Type = BattleType.Soccer,
                LeftGoal = new HNMO.Persistence.BasicModel.Rectangle { X1 = 60, Y1 = 155, X2 = 61, Y2 = 163 },
                RightGoal = new HNMO.Persistence.BasicModel.Rectangle { X1 = 62, Y1 = 164, X2 = 63, Y2 = 170 },
            },
        };
        var map = new SoccerGameMap(definition, TimeSpan.FromMinutes(1), 8);
        var ballDefinition = new HNMO.Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 200, ObjectKind = NpcObjectKind.SoccerBall };
        var ballSpawn = new HNMO.Persistence.BasicModel.MonsterSpawnArea { GameMap = definition, MonsterDefinition = ballDefinition, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, Quantity = 1 };
        var ball = new SoccerBall(ballSpawn, ballDefinition, map);
        ball.Initialize();
        await map.AddAsync(ball).ConfigureAwait(false);
        return map;
    }
}
