// <copyright file="ServerCoverageRow86Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Behavioral tests for <see cref="BotTestScript"/> trade flow (server row 86).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class ServerCoverageRow86Tests
{
    [Test]
    public async Task TradeAsync_TransfersItemAndZen_AndReportsRefusedWhenBusyAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, false)
            .ConfigureAwait(false);
        using var data = provider.CreateNewContext();
        var original = (await data.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var world = BotTestWorld.Create(original, new InMemoryPersistenceContextProvider(), 10);

        var previous = BotTestRun.EndsOnLoad;
        BotTestRun.EndsOnLoad = false;
        try
        {
            await using var run = await BotTestRun.StartAsync(
                world,
                new BotTestSettings([4], 2, 10, null, TimeSpan.FromMinutes(2), BotTestParts.Trade)).ConfigureAwait(false);
            Assert.That(run.Bots, Has.Count.EqualTo(2));
            var giver = run.Bots[0].Bot!;
            var taker = run.Bots[1].Bot!;
            Assert.That(giver.CurrentMap, Is.Not.Null);
            taker.CurrentMap = giver.CurrentMap;
            giver.Position = new HNMO.Pathfinding.Point(130, 130);
            taker.Position = new HNMO.Pathfinding.Point(131, 130);

            var jewelDef = original.Items.First(i => i.Group == 14 && i.Number == 13);
            var item = giver.PersistenceContext.CreateNew<Item>();
            item.Definition = jewelDef;
            item.Durability = 1;
            var freeSlot = giver.Inventory!.CheckInvSpace(item);
            Assert.That(freeSlot, Is.Not.Null);
            await giver.Inventory.AddItemAsync(freeSlot!.Value, item).ConfigureAwait(false);

            giver.SelectedCharacter!.Inventory!.Money = 5000;
            taker.SelectedCharacter!.Inventory!.Money = 1000;

            var scriptType = typeof(BotTestRun).Assembly.GetType("HNMO.GameLogic.Bots.TestRuns.BotTestScript")!;
            var script = Activator.CreateInstance(scriptType, world, run.Bots, TimeSpan.FromMinutes(2))!;
            var tradeMethod = scriptType.GetMethod("TradeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

            var error = await ((ValueTask<string?>)tradeMethod.Invoke(script, [giver, taker, item, 2000u])!).ConfigureAwait(false);
            Assert.That(error, Is.Null);
            Assert.That(giver.Money, Is.EqualTo(3000));
            Assert.That(taker.Money, Is.EqualTo(3000));
            Assert.That(giver.Inventory!.Items.Contains(item), Is.False);
            Assert.That(taker.Inventory!.Items.Contains(item), Is.True);
            Assert.That(giver.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            Assert.That(taker.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));

            // Busy giver -> trade request refused
            await giver.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
            var refused = await ((ValueTask<string?>)tradeMethod.Invoke(script, [giver, taker, null, 0u])!).ConfigureAwait(false);
            Assert.That(refused, Is.EqualTo("The trade request was refused"));
        }
        finally
        {
            BotTestRun.EndsOnLoad = previous;
        }
    }
}
