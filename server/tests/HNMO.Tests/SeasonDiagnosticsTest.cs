// <copyright file="SeasonDiagnosticsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Moq;

/// <summary>
/// Tests of the characters which a season's server counts for the launcher's season panel.
/// </summary>
[TestFixture]
public class SeasonDiagnosticsTest
{
    /// <summary>Players, bots and maps are counted from the characters in the game; the memory and processor are this program's.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CountsPlayersBotsAndMapsAsync()
    {
        var context = new Mock<IGameServerContext>();
        var player = await CreatePlayerAsync(isBot: false).ConfigureAwait(false);
        var bot = await CreatePlayerAsync(isBot: true).ConfigureAwait(false);
        var atCharacterSelection = await CreatePlayerAsync(isBot: false).ConfigureAwait(false);
        await atCharacterSelection.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        context.Setup(c => c.GetPlayersAsync()).ReturnsAsync(new List<Player> { player, bot, atCharacterSelection });
        var server = new Mock<IGameServer>();
        server.As<IGameServerContextProvider>().Setup(p => p.Context).Returns(context.Object);

        var measured = await SeasonDiagnostics.MeasureAsync([server.Object], CancellationToken.None).ConfigureAwait(false);

        Assert.That((measured.Players, measured.Bots, measured.OfflinePlayers), Is.EqualTo((1, 1, 0)));
        Assert.That(measured.ActiveMaps, Is.EqualTo(new[] { player.CurrentMap, bot.CurrentMap }.OfType<GameMap>().Distinct().Count()).And.GreaterThan(0));
        Assert.That(measured.RamMb, Is.GreaterThan(10));
        Assert.That(measured.Realm, Is.EqualTo(HnmoSeasonInstance.Current));
    }

    private static async ValueTask<Player> CreatePlayerAsync(bool isBot)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.IsBot = isBot;
        return player;
    }
}
