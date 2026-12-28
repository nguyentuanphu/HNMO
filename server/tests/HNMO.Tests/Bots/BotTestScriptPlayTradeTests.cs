// <copyright file="BotTestScriptPlayTradeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Bots;

using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Persistence.InMemory;
using Moq;

/// <summary>
/// Unit tests for <see cref="BotTestScript"/>'s <c>PlayTradeAsync</c> flow (row 22).
/// </summary>
[TestFixture]
[NonParallelizable]
public class BotTestScriptPlayTradeTests
{
    private static readonly byte BagStart = InventoryConstants.EquippableSlotsCount;

    /// <summary>
    /// Verifies that <see cref="BotTestScript.PlayAsync"/> moves two free bots to their home town,
    /// trades a tradable bag item and 10% of the giver's zen, and logs success for both bots.
    /// </summary>
    [Test]
    public async Task PlayTrade_TransfersTradableItemAndTenPercentZenAsync()
    {
        var (world, town, tradableDef) = CreateWorld();
        await using var _ = world;

        var giver = await CreateBotInWorldAsync(world, town, "GiverBot", 10_000).ConfigureAwait(false);
        var taker = await CreateBotInWorldAsync(world, town, "TakerBot", 0).ConfigureAwait(false);

        var item = giver.PersistenceContext.CreateNew<Item>();
        item.Definition = tradableDef;
        item.ItemSlot = BagStart;
        item.Durability = 10;
        item.EnsureSerial();
        Assert.That(await giver.Inventory!.AddItemAsync(BagStart, item).ConfigureAwait(false), Is.True);

        var p1 = new BotTestParticipant("Dark Knight") { CharacterName = "GiverBot" };
        p1.Watch(giver);
        var p2 = new BotTestParticipant("Dark Knight") { CharacterName = "TakerBot" };
        p2.Watch(taker);

        var script = new BotTestScript(world, [p1, p2], TimeSpan.FromMinutes(1));
        await script.PlayAsync(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false);

        var report = world.PartLog.GetReport(BotTestParts.Trade).Single();
        Assert.Multiple(() =>
        {
            Assert.That(world.Problems.Problems.Where(p => p.Source == "Trade"), Is.Empty, string.Join(" | ", world.Problems.Problems.Where(p => p.Source == "Trade").Select(p => $"{p.Source}: {p.Text}")));
            Assert.That(report.Faults, Is.Zero, report.LastFault);
            Assert.That(report.Worked, Is.EqualTo(2), () => $"stateG={giver.PlayerState.CurrentState}, stateT={taker.PlayerState.CurrentState}, mapG={giver.CurrentMap?.Definition.Number}, home={giver.SelectedCharacter?.CharacterClass?.HomeMap?.Name}, start={BotTestWorld.FindStart(town)}, problems={string.Join("; ", world.Problems.Problems.Select(p => p.Text))}");
            Assert.That(giver.Money, Is.EqualTo(9_000));
            Assert.That(taker.Money, Is.EqualTo(1_000));
            Assert.That(giver.Inventory.Items, Is.Empty);
            Assert.That(taker.Inventory!.Items.Count(), Is.EqualTo(1));
            Assert.That(taker.Inventory.Items.Single().Definition, Is.SameAs(tradableDef));
        });
    }

    /// <summary>
    /// Verifies that when the giver starts with 0 zen and no tradable items,
    /// <see cref="BotTestScript"/> seeds 1,000 zen and completes a 100 zen trade cleanly.
    /// </summary>
    [Test]
    public async Task PlayTrade_SeedsZeroMoneyGiverAndTradesZenWithoutItemAsync()
    {
        var (world, town, _) = CreateWorld();
        await using var _ = world;

        var giver = await CreateBotInWorldAsync(world, town, "BrokeGiver", 0).ConfigureAwait(false);
        var taker = await CreateBotInWorldAsync(world, town, "ZenTaker", 500).ConfigureAwait(false);

        var p1 = new BotTestParticipant("Dark Knight") { CharacterName = "BrokeGiver" };
        p1.Watch(giver);
        var p2 = new BotTestParticipant("Dark Knight") { CharacterName = "ZenTaker" };
        p2.Watch(taker);

        var script = new BotTestScript(world, [p1, p2], TimeSpan.FromMinutes(1));
        await script.PlayAsync(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false);

        var report = world.PartLog.GetReport(BotTestParts.Trade).Single();
        Assert.Multiple(() =>
        {
            Assert.That(world.Problems.Problems.Where(p => p.Source == "Trade"), Is.Empty, string.Join(" | ", world.Problems.Problems.Where(p => p.Source == "Trade").Select(p => $"{p.Source}: {p.Text}")));
            Assert.That(report.Faults, Is.Zero, report.LastFault);
            Assert.That(report.Worked, Is.EqualTo(2), () => $"stateG={giver.PlayerState.CurrentState}, stateT={taker.PlayerState.CurrentState}, mapG={giver.CurrentMap?.Definition.Number}, home={giver.SelectedCharacter?.CharacterClass?.HomeMap?.Name}, start={BotTestWorld.FindStart(town)}, problems={string.Join("; ", world.Problems.Problems.Select(p => p.Text))}");
            Assert.That(giver.Money, Is.EqualTo(900));
            Assert.That(taker.Money, Is.EqualTo(600));
        });
    }

    /// <summary>
    /// Verifies that when fewer than two bots are free (e.g. one is paused), no trade is attempted.
    /// </summary>
    [Test]
    public async Task PlayTrade_SkipsWhenPartnerIsPausedAsync()
    {
        var (world, town, _) = CreateWorld();
        await using var _ = world;

        var giver = await CreateBotInWorldAsync(world, town, "FreeBot", 5_000).ConfigureAwait(false);
        var taker = await CreateBotInWorldAsync(world, town, "PausedBot", 0).ConfigureAwait(false);
        taker.IsPaused = true;

        var p1 = new BotTestParticipant("Dark Knight") { CharacterName = "FreeBot" };
        p1.Watch(giver);
        var p2 = new BotTestParticipant("Dark Knight") { CharacterName = "PausedBot" };
        p2.Watch(taker);

        var script = new BotTestScript(world, [p1, p2], TimeSpan.FromMinutes(1));
        await script.PlayAsync(TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false);

        var report = world.PartLog.GetReport(BotTestParts.Trade).Single();
        Assert.Multiple(() =>
        {
            Assert.That(report.Worked, Is.Zero);
            Assert.That(report.Faults, Is.Zero);
            Assert.That(giver.Money, Is.EqualTo(5_000));
            Assert.That(taker.Money, Is.Zero);
        });
    }

    private static (BotTestWorld World, GameMapDefinition Town, ItemDefinition TradableDef) CreateWorld()
    {
        var memory = new InMemoryPersistenceContextProvider();
        var config = PlayerTestHelper.CreateGameConfiguration();
        config.MaximumInventoryMoney = 2_000_000_000;
        config.RecoveryInterval = 1000;

        var town = config.Maps.First();
        town.Number = 0;
        town.Name = "Lorencia";
        town.TerrainData = BuildWalkableSafezoneTerrain();
        town.ExitGates.Add(new ExitGate
        {
            Map = town,
            X1 = 130,
            X2 = 135,
            Y1 = 130,
            Y2 = 135,
        });

        var tradableDef = new ItemDefinition
        {
            Group = 0,
            Number = 0,
            Name = "Kris",
            Width = 1,
            Height = 2,
            IsTradable = true,
            Durability = 20,
        };
        config.Items.Add(tradableDef);

        var world = BotTestWorld.Create(config, memory, 1);
        world.Parts = BotTestParts.Trade;
        var sampleChar = PlayerTestHelper.CreateCharacter(world);
        var charClass = sampleChar.CharacterClass!;
        Mock.Get(charClass).SetupProperty(c => c.HomeMap, town);
        config.CharacterClasses.Add(charClass);
        return (world, town, tradableDef);
    }

    private static async ValueTask<BotPlayer> CreateBotInWorldAsync(BotTestWorld world, GameMapDefinition town, string name, int money)
    {
        var bot = new BotPlayer(world);
        var character = PlayerTestHelper.CreateCharacter(world);
        character.Name = name;
        character.CharacterClass = world.Configuration.CharacterClasses.First();
        character.CurrentMap = town;
        character.PositionX = 130;
        character.PositionY = 130;
        character.Inventory!.Money = money;
        await PlayerTestHelper.EnterWorldAsync(bot, character).ConfigureAwait(false);
        Assert.That(bot.IsAlive, Is.True, "bot.IsAlive");
        Assert.That(bot.CurrentMap, Is.Not.Null, "bot.CurrentMap");
        Assert.That(bot.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld), "EnteredWorld");
        return bot;
    }

    private static byte[] BuildWalkableSafezoneTerrain()
    {
        // Standard 256x256 MU terrain: 3-byte header + 65536 attribute bytes (0x01 = safezone, walkable).
        var data = new byte[3 + (256 * 256)];
        Array.Fill(data, (byte)0x01, 3, 256 * 256);
        return data;
    }
}
