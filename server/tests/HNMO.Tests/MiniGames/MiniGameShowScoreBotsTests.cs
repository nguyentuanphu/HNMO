// <copyright file="MiniGameShowScoreBotsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.MiniGames;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using Moq;
using NUnit.Framework;

/// <summary>
/// Regression tests verifying that <see cref="BloodCastleContext"/> and <see cref="ChaosCastleContext"/>
/// skip finishers omitted from <c>_highScoreTable</c> (such as bots) instead of throwing
/// <see cref="InvalidOperationException"/> and aborting score display for real players.
/// </summary>
[TestFixture]
public sealed class MiniGameShowScoreBotsTests
{
    [Test]
    public async ValueTask BloodCastleShowScore_SkipsBotNotInHighScoreTable_AndShowsRealPlayerAsync()
    {
        var bot = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        bot.SelectedCharacter!.Name = "BotFinisher";
        bot.Account!.IsBot = true;

        var realPlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        realPlayer.SelectedCharacter!.Name = "RealFinisher";
        realPlayer.Account!.IsBot = false;

        var bcView = Mock.Get(realPlayer.ViewPlugIns.GetPlugIn<IBloodCastleScoreTableViewPlugin>()!);

        var gameContext = realPlayer.GameContext;
        var mapInit = new Mock<IMapInitializer>();
        var definition = new HNMO.Persistence.BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.BloodCastle,
            GameLevel = 4,
            Entrance = new HNMO.Persistence.BasicModel.ExitGate { Map = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 14 } },
        };
        mapInit.Setup(m => m.CreateGameMap(It.IsAny<GameMapDefinition>()))
            .Returns((GameMapDefinition mapDef) => new GameMap(mapDef, TimeSpan.FromSeconds(10), 1));

        var context = new BloodCastleContext(
            new MiniGameMapKey(14, 0, "RealFinisher"),
            definition,
            gameContext,
            mapInit.Object);

        var tableField = typeof(BloodCastleContext).GetField("_highScoreTable", BindingFlags.Instance | BindingFlags.NonPublic)!;
        tableField.SetValue(context, new List<(string Name, int Score, int BonusExp, int BonusMoney)>
        {
            ("RealFinisher", 1234, 5000, 10000),
        }.AsReadOnly());

        var showScore = typeof(BloodCastleContext).GetMethod("ShowScoreAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // Bot absent from _highScoreTable must not throw.
        await ((ValueTask)showScore.Invoke(context, [bot])!).ConfigureAwait(false);

        // Real player present in _highScoreTable still receives their score table.
        await ((ValueTask)showScore.Invoke(context, [realPlayer])!).ConfigureAwait(false);

        bcView.Verify(v => v.ShowScoreTableAsync(false, "RealFinisher", 1234, 5000, 10000), Times.Once);
    }

    [Test]
    public async ValueTask ChaosCastleShowScore_SkipsBotNotInHighScoreTable_AndShowsRealPlayerAsync()
    {
        var bot = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        bot.SelectedCharacter!.Name = "BotCcFinisher";
        bot.Account!.IsBot = true;

        var realPlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        realPlayer.SelectedCharacter!.Name = "RealCcFinisher";
        realPlayer.Account!.IsBot = false;

        var ccView = Mock.Get(realPlayer.ViewPlugIns.GetPlugIn<IChaosCastleScoreTableViewPlugin>()!);

        var gameContext = realPlayer.GameContext;
        var mapInit = new Mock<IMapInitializer>();
        var definition = new HNMO.Persistence.BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.ChaosCastle,
            GameLevel = 4,
            Entrance = new HNMO.Persistence.BasicModel.ExitGate { Map = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 21 } },
        };
        mapInit.Setup(m => m.CreateGameMap(It.IsAny<GameMapDefinition>()))
            .Returns((GameMapDefinition mapDef) => new GameMap(mapDef, TimeSpan.FromSeconds(10), 1));

        var context = new ChaosCastleContext(
            new MiniGameMapKey(21, 0, "RealCcFinisher"),
            definition,
            gameContext,
            mapInit.Object);

        var stateType = typeof(ChaosCastleContext).GetNestedType("PlayerGameState", BindingFlags.NonPublic)!;
        var botState = Activator.CreateInstance(stateType, bot)!;
        var realState = Activator.CreateInstance(stateType, realPlayer)!;

        var statesField = typeof(ChaosCastleContext).GetField("_gameStates", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var states = statesField.GetValue(context)!;
        var tryAdd = states.GetType().GetMethod("TryAdd")!;
        tryAdd.Invoke(states, ["BotCcFinisher", botState]);
        tryAdd.Invoke(states, ["RealCcFinisher", realState]);

        var tableField = typeof(ChaosCastleContext).GetField("_highScoreTable", BindingFlags.Instance | BindingFlags.NonPublic)!;
        tableField.SetValue(context, new List<(string Name, int Score, int BonusExp, int BonusMoney)>
        {
            ("RealCcFinisher", 500, 7777, 0),
        }.AsReadOnly());

        var showScore = typeof(ChaosCastleContext).GetMethod("ShowScoreAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // Bot absent from _highScoreTable must not throw.
        await ((ValueTask)showScore.Invoke(context, [bot])!).ConfigureAwait(false);

        // Real player present in _highScoreTable still receives their score table.
        await ((ValueTask)showScore.Invoke(context, [realPlayer])!).ConfigureAwait(false);

        ccView.Verify(v => v.ShowScoreTableAsync(false, "RealCcFinisher", 0, 0, 7777), Times.Once);
    }
}
