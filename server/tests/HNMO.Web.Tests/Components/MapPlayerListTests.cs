// <copyright file="MapPlayerListTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Components;

using System.Collections.Concurrent;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.Map.Components;
using HNMO.Web.Map.Map;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>Tests that the player list of the live map leaves actions to its page, which checks and records them.</summary>
[TestFixture]
public class MapPlayerListTests
{
    /// <summary>The buttons only report the player; without a page behind them they aren't there.</summary>
    /// <param name="pageHandlesActions">Whether the page handles the actions.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ActionsAreLeftToThePageAsync(bool pageHandlesActions)
    {
        var gameContext = new Mock<IGameServerContext>();
        gameContext.SetupGet(c => c.LoggerFactory).Returns(NullLoggerFactory.Instance);
        gameContext.SetupGet(c => c.Configuration).Returns(new GameConfiguration());
        gameContext.SetupGet(c => c.PersistenceContextProvider).Returns(new InMemoryPersistenceContextProvider());
        gameContext.SetupGet(c => c.PlugInManager).Returns(new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        var account = new Account { LoginName = "tester", State = AccountState.Normal };
        await using var player = new Player(gameContext.Object) { Account = account };
        var controller = new Mock<IMapController>();
        controller.SetupGet(c => c.Players).Returns(new ConcurrentDictionary<int, Player>(new Dictionary<int, Player> { [1] = player }));
        var disconnected = new List<string>();

        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var list = context.Render<MapPlayerList>(parameters =>
        {
            parameters.Add(p => p.MapController, controller.Object);
            if (pageHandlesActions)
            {
                parameters.Add(p => p.OnDisconnectPlayer, (string name) => disconnected.Add(name));
                parameters.Add(p => p.OnBanPlayer, (string _) => { });
            }
        });

        var buttons = list.FindAll("button:has(.oi-account-logout)");
        Assert.That(buttons, Has.Count.EqualTo(pageHandlesActions ? 1 : 0));
        Assert.That(list.FindAll("button:has(.oi-ban)"), Is.Empty, "no character was selected yet");
        if (pageHandlesActions)
        {
            await buttons[0].ClickAsync(new()).ConfigureAwait(false);
            Assert.That(disconnected, Is.EqualTo(new[] { "tester" }));
            Assert.That(account.State, Is.EqualTo(AccountState.Normal));
        }
    }
}
