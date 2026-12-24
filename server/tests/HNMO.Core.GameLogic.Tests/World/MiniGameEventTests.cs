// <copyright file="MiniGameEventTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameEvents;
using HNMO.Interfaces;

/// <summary>Tests what other programs are told about mini games.</summary>
[TestFixture]
internal sealed class MiniGameEventTests : MiniGameRunTestBase
{
    /// <summary>The entrance, the beginning and the end of a whole game.</summary>
    /// <param name="isEnabled">Whether they are told.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task WholeGameAsync([Values] bool isEnabled)
    {
        var events = new List<GameEvent>();
        this.World.Servers.Answers["GameEventAsync"] = x =>
        {
            events.Add((GameEvent)x[0]!);
            return null;
        };
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = new ServerGame(this.World, 3, RealmKind.SeasonSix);
        var publisher = new GameEventPublisherPlugIn { Configuration = new() { PublishMiniGameEvents = isEnabled } };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IMiniGameEntranceOpenedPlugIn>(publisher);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IMiniGameStartedPlugIn>(publisher);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IMiniGameEndedPlugIn>(publisher);
        var begin = this.World.Clock.UtcNow;
        var (_, _, game) = await this.PlayAsync(this.Define(MiniGameType.DevilSquare, x => (x.MinimumCharacterLevel, x.EnterDuration) = (0, TimeSpan.FromMinutes(1)))).ConfigureAwait(false);
        await this.PassAsync(20 * Minute).ConfigureAwait(false);
        await this.UntilAsync(() => game.State is not MiniGameState.Playing).ConfigureAwait(false);
        await this.UntilAsync(() => !isEnabled || events.Count > 2).ConfigureAwait(false);
        Assert.That(
            events,
            Is.EqualTo(isEnabled
                ? new GameEvent[]
                {
                    new MiniGameEntranceOpenedEvent(3, begin, "DevilSquare", 0, 400, TimeSpan.FromMinutes(1)),
                    new MiniGameStartedEvent(3, begin.AddSeconds(90), "DevilSquare", 1),
                    new MiniGameEndedEvent(3, begin.AddSeconds(90).AddMinutes(20), "DevilSquare", game.Winner?.Name),
                }
                : []));
        var bare = new MiniGameContext(game.Definition, game.Map);
        await publisher.MiniGameEntranceOpenedAsync(bare).ConfigureAwait(false);
        await publisher.MiniGameStartedAsync(bare, []).ConfigureAwait(false);
        await publisher.MiniGameEndedAsync(bare, null, []).ConfigureAwait(false);
        Assert.That(events, Has.Count.EqualTo(isEnabled ? 3 : 0));
    }
}
