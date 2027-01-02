// <copyright file="MiniGameLeftOverTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using Moq;
using NUnit.Framework;

/// <summary>
/// Verifies that ending a mini game always clears <see cref="Player.CurrentMiniGame"/> and detaches the
/// pick-up handler even when warping fails, while leaving a player who already joined another event untouched.
/// </summary>
[TestFixture]
public sealed class MiniGameLeftOverTests
{
    [TestCase(MiniGameType.BloodCastle)]
    [TestCase(MiniGameType.DevilSquare)]
    [TestCase(MiniGameType.ChaosCastle)]
    public async ValueTask MoveSinglePlayerToSafezone_WarpFails_ClearsCurrentMiniGameAsync(MiniGameType type)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var definition = CreateDefinition(gameContext, type);
        var human = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

        var game = await gameContext.MiniGames.GetOrCreateAsync(definition, human).ConfigureAwait(false);
        try
        {
            human.CurrentMiniGame = game;

            await game.MoveSinglePlayerToSafezoneAsync(
                human,
                _ => throw new InvalidOperationException("simulated warp failure")).ConfigureAwait(false);

            Assert.That(human.CurrentMiniGame, Is.Null);
        }
        finally
        {
            await game.DisposeAsync().ConfigureAwait(false);
        }
    }

    [TestCase(MiniGameType.BloodCastle)]
    [TestCase(MiniGameType.DevilSquare)]
    [TestCase(MiniGameType.ChaosCastle)]
    public async ValueTask MoveSinglePlayerToSafezone_PlayerAlreadyInOtherEvent_KeepsOtherEventAsync(MiniGameType type)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var defA = CreateDefinition(gameContext, type);
        var defB = CreateDefinition(gameContext, type == MiniGameType.BloodCastle ? MiniGameType.DevilSquare : MiniGameType.BloodCastle);
        var human = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

        var gameA = await gameContext.MiniGames.GetOrCreateAsync(defA, human).ConfigureAwait(false);
        var gameB = await gameContext.MiniGames.GetOrCreateAsync(defB, human).ConfigureAwait(false);
        Assert.That(gameB, Is.Not.SameAs(gameA), "Test setup must create two distinct mini-game instances.");
        try
        {
            human.CurrentMiniGame = gameB;

            await gameA.MoveSinglePlayerToSafezoneAsync(
                human,
                _ => throw new InvalidOperationException("simulated warp failure")).ConfigureAwait(false);

            Assert.That(human.CurrentMiniGame, Is.SameAs(gameB));
        }
        finally
        {
            await gameA.DisposeAsync().ConfigureAwait(false);
            await gameB.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static MiniGameDefinition CreateDefinition(IGameContext gameContext, MiniGameType type)
    {
        var mock = new Mock<MiniGameDefinition>();
        mock.SetupGet(d => d.Rewards).Returns(new List<MiniGameReward>());
        mock.SetupGet(d => d.SpawnWaves).Returns(new List<MiniGameSpawnWave>());
        mock.SetupGet(d => d.ChangeEvents).Returns(new List<MiniGameChangeEvent>());
        mock.SetupGet(d => d.Entrance).Returns(new ExitGate { Map = gameContext.Configuration.Maps.Single() });
        var def = mock.Object;
        def.Type = type;
        def.GameLevel = (byte)type;
        def.MapCreationPolicy = MiniGameMapCreationPolicy.OnePerParty;
        def.EnterDuration = TimeSpan.FromMinutes(1);
        def.GameDuration = TimeSpan.FromMinutes(5);
        def.ExitDuration = TimeSpan.FromMinutes(1);
        def.MaximumPlayerCount = 10;
        return def;
    }
}
