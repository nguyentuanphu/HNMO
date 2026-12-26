// <copyright file="HolidayGiftsPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.HolidayGifts;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit and integration tests for <see cref="HolidayGiftsPlugIn"/> (as-110).
/// </summary>
[TestFixture]
public class HolidayGiftsPlugInTests
{
    [Test]
    public async Task Fireworks_WithRealGameServer_LaunchesForHumanPlayersOnlyAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var cfgCtx = persistence.CreateNewConfigurationContext();
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        var mapDef = cfgCtx.CreateNew<GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.Name = "Lorencia";
        gameConfig.Maps.Add(mapDef);

        var serverConfig = cfgCtx.CreateNew<GameServerConfiguration>();
        serverConfig.MaximumPlayers = 100;
        serverConfig.Maps.Add(mapDef);
        var serverDef = new GameServerDefinition
        {
            ServerID = 1,
            GameConfiguration = gameConfig,
            ServerConfiguration = serverConfig,
        };
        var plugInManager = new PlugInManager(new List<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null);
        var gs = new HNMO.GameServer.GameServer(
            serverDef,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            persistence,
            Mock.Of<IFriendServer>(),
            NullLoggerFactory.Instance,
            plugInManager,
            new ConfigurationChangeMediator());

        Assert.That(gs, Is.InstanceOf<IGameServerContextProvider>());
        var human = await PlayerTestHelper.CreatePlayerAsync(gs.Context).ConfigureAwait(false);
        await gs.Context.AddPlayerAsync(human).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

        var count = await HolidayGiftsPlugIn.LaunchFireworksAsync(((IGameServerContextProvider)gs).Context, christmas: true).ConfigureAwait(false);
        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public async Task Drop_UsesTemporaryItem_And_SaveLeavesNoItemInDatabaseAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        using var cfgCtx = context.PersistenceContextProvider.CreateNewConfigurationContext();
        var boxDef = cfgCtx.CreateNew<ItemDefinition>();
        boxDef.Group = 14;
        boxDef.Number = 63;
        boxDef.Name = "Firecracker";
        var dropGroup = cfgCtx.CreateNew<ItemDropItemGroup>();
        dropGroup.SourceItemLevel = 0;
        dropGroup.Chance = 1.0;
        boxDef.DropItems.Add(dropGroup);
        context.Configuration.Items.Add(boxDef);

        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var monsterDef = cfgCtx.CreateNew<MonsterDefinition>();
        monsterDef.Number = 0;
        monsterDef.Designation = "Bull Fighter";
        monsterDef.ObjectKind = NpcObjectKind.Monster;
        var monster = new Monster(new MonsterSpawnArea { MonsterDefinition = monsterDef, GameMap = player.CurrentMap!.Definition }, monsterDef, player.CurrentMap, NullDropGenerator.Instance, Mock.Of<INpcIntelligence>(), context.PlugInManager, context.PathFinderPool);

        var plugIn = new HolidayGiftsPlugIn
        {
            Configuration = new HolidayGiftsConfiguration
            {
                Rules =
                [
                    new HolidayGiftDropRule
                    {
                        Key = "firecracker",
                        Enabled = true,
                        DropRatePercent = 100.0,
                    },
                ],
            },
        };

        await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);

        var dropped = player.CurrentMap.GetDropsInRange(monster.Position, 20).OfType<DroppedItem>().ToList();
        Assert.That(dropped, Has.Count.EqualTo(1));
        Assert.That(dropped[0].Item, Is.InstanceOf<TemporaryItem>());

        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
        var persistedItems = await player.PersistenceContext.GetAsync<Item>().ConfigureAwait(false);
        Assert.That(persistedItems.Where(i => i.Definition?.Group == 14 && i.Definition?.Number == 63), Is.Empty);
    }

    [Test]
    public async Task BotPlayer_GetsNothing_OnMonsterKillAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        using var cfgCtx = context.PersistenceContextProvider.CreateNewConfigurationContext();
        var boxDef = cfgCtx.CreateNew<ItemDefinition>();
        boxDef.Group = 14;
        boxDef.Number = 63;
        boxDef.Name = "Firecracker";
        var dropGroup = cfgCtx.CreateNew<ItemDropItemGroup>();
        dropGroup.SourceItemLevel = 0;
        dropGroup.Chance = 1.0;
        boxDef.DropItems.Add(dropGroup);
        context.Configuration.Items.Add(boxDef);

        var bot = new BotPlayer(context);
        var map = await context.GetMapAsync(0).ConfigureAwait(false);
        Assert.That(map, Is.Not.Null);
        var monsterDef = cfgCtx.CreateNew<MonsterDefinition>();
        monsterDef.Number = 0;
        monsterDef.Designation = "Bull Fighter";
        monsterDef.ObjectKind = NpcObjectKind.Monster;
        var monster = new Monster(new MonsterSpawnArea { MonsterDefinition = monsterDef, GameMap = map!.Definition }, monsterDef, map, NullDropGenerator.Instance, Mock.Of<INpcIntelligence>(), context.PlugInManager, context.PathFinderPool);

        var plugIn = new HolidayGiftsPlugIn
        {
            Configuration = new HolidayGiftsConfiguration
            {
                Rules = [new HolidayGiftDropRule { Key = "firecracker", Enabled = true, DropRatePercent = 100.0 }],
            },
        };

        await plugIn.AttackableGotKilledAsync(monster, bot).ConfigureAwait(false);
        var dropped = map.GetDropsInRange(monster.Position, 20).OfType<DroppedItem>().ToList();
        Assert.That(dropped, Is.Empty);
    }

    [Test]
    public async Task FirstAndLastDay_WithSettableClock_DropsOnlyInsideInclusiveRangeAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        using var cfgCtx = context.PersistenceContextProvider.CreateNewConfigurationContext();
        var boxDef = cfgCtx.CreateNew<ItemDefinition>();
        boxDef.Group = 14;
        boxDef.Number = 63;
        boxDef.Name = "Firecracker";
        var dropGroup = cfgCtx.CreateNew<ItemDropItemGroup>();
        dropGroup.SourceItemLevel = 0;
        dropGroup.Chance = 1.0;
        boxDef.DropItems.Add(dropGroup);
        context.Configuration.Items.Add(boxDef);

        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var monsterDef = cfgCtx.CreateNew<MonsterDefinition>();
        monsterDef.Number = 0;
        monsterDef.Designation = "Bull Fighter";
        monsterDef.ObjectKind = NpcObjectKind.Monster;
        var monster = new Monster(new MonsterSpawnArea { MonsterDefinition = monsterDef, GameMap = player.CurrentMap!.Definition }, monsterDef, player.CurrentMap, NullDropGenerator.Instance, Mock.Of<INpcIntelligence>(), context.PlugInManager, context.PathFinderPool);

        var clock = new SettableTimeProvider(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
        var plugIn = new HolidayGiftsPlugIn
        {
            Clock = clock,
            Configuration = new HolidayGiftsConfiguration
            {
                Rules =
                [
                    new HolidayGiftDropRule
                    {
                        Key = "firecracker",
                        Enabled = true,
                        DropRatePercent = 100.0,
                        FirstDay = "2026-12-25",
                        LastDay = "2026-12-26",
                    },
                ],
            },
        };

        // Before FirstDay
        await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);
        Assert.That(player.CurrentMap.GetDropsInRange(monster.Position, 20).OfType<DroppedItem>().ToList(), Is.Empty);

        // On FirstDay
        clock.UtcNow = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);
        Assert.That(player.CurrentMap.GetDropsInRange(monster.Position, 20).OfType<DroppedItem>().ToList(), Has.Count.EqualTo(1));

        // On LastDay
        clock.UtcNow = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);
        Assert.That(player.CurrentMap.GetDropsInRange(monster.Position, 20).OfType<DroppedItem>().ToList(), Has.Count.EqualTo(2));

        // After LastDay (well past any timezone offset)
        clock.UtcNow = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);
        Assert.That(player.CurrentMap.GetDropsInRange(monster.Position, 20).OfType<DroppedItem>().ToList(), Has.Count.EqualTo(2));
    }

    private sealed class SettableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = initial;

        public override DateTimeOffset GetUtcNow() => this.UtcNow;
    }
}
