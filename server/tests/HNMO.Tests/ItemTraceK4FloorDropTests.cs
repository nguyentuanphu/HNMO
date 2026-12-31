// <copyright file="ItemTraceK4FloorDropTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.MiniGames.ImperialGuardian;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.Interfaces;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// K4 origins of items events put on the ground: the Crywolf reward, the Imperial Guardian fragments and the MuRummy
/// card pieces. Like a monster drop, a low-value item gets its origin when a player picks it up, not before.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ItemTraceK4FloorDropTests
{
    /// <summary>Starts every test with an empty registry.</summary>
    [SetUp]
    public void SetUp() => ItemTraceRegistry.ResetForTests();

    /// <summary>Leaves an empty registry.</summary>
    [TearDown]
    public void TearDown() => ItemTraceRegistry.ResetForTests();

    /// <summary>The Crywolf reward goes straight into the player's bag with an Event origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheCrywolfRewardGetsAnOriginAtPickupAsync()
    {
        var gameContext = (GameContext)GameContextTestHelper.CreateGameContext();
        gameContext.Configuration.Items.Add(new BasicModel.ItemDefinition { Group = 14, Number = 200, Name = "Crywolf Box", Width = 1, Height = 1, Durability = 1, IsActive = true });
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var definition = new CrywolfEventDefinition { MapNumber = 0, RewardItemGroup = 14, RewardItemNumber = 200 };
        using var crywolf = (CrywolfContext)Activator.CreateInstance(typeof(CrywolfContext), BindingFlags.Instance | BindingFlags.NonPublic, null, [gameContext, definition, null], null)!;

        await InvokeAsync(crywolf, "DropRewardAsync", player).ConfigureAwait(false);

        Assert.That(player.CurrentMap!.GetDropsInRange(player.Position, 3).OfType<DroppedItem>(), Is.Empty, "reward must go into the bag, not on the ground");
        var reward = player.Inventory!.Items.Single(i => i.Definition is { Group: 14, Number: 200 });
        var origin = await K4Trace.OriginAsync(reward).ConfigureAwait(false);
        Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.Event));
        Assert.That(origin!.SourceDetail, Is.EqualTo("Crywolf reward"));
        Assert.That((origin.OwnerAccount, origin.OwnerCharacter), Is.EqualTo((player.Account!.LoginName, player.SelectedCharacter!.Name)));
    }

    /// <summary>When the player's bag is full, the Crywolf reward goes to Gremory Case (once) and not onto the ground.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheCrywolfRewardWithFullBagGoesToGremoryCaseAsync()
    {
        var gameContext = (GameContext)GameContextTestHelper.CreateGameContext();
        var boxDef = new BasicModel.ItemDefinition { Group = 14, Number = 200, Name = "Crywolf Box", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var fillerDef = new BasicModel.ItemDefinition { Group = 14, Number = 201, Name = "Filler", Width = 1, Height = 1, Durability = 1, IsActive = true };
        gameContext.Configuration.Items.Add(boxDef);
        gameContext.Configuration.Items.Add(fillerDef);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var account = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Account>();
        account.LoginName = "cw-full";
        player.Account = account;
        var accountId = ((HNMO.Persistence.IIdentifiable)account).Id;
        if (player.SelectedCharacter!.Id == Guid.Empty)
        {
            player.SelectedCharacter.Id = Guid.NewGuid();
        }

        // Fill every main inventory slot (12..75).
        for (byte slot = 12; slot < 76; slot++)
        {
            var filler = player.PersistenceContext.CreateNew<Item>();
            filler.Definition = fillerDef;
            filler.Durability = 1;
            await player.Inventory!.AddItemAsync(slot, filler).ConfigureAwait(false);
        }

        var definition = new CrywolfEventDefinition { MapNumber = 0, RewardItemGroup = 14, RewardItemNumber = 200 };
        using var crywolf = (CrywolfContext)Activator.CreateInstance(typeof(CrywolfContext), BindingFlags.Instance | BindingFlags.NonPublic, null, [gameContext, definition, null], null)!;

        await InvokeAsync(crywolf, "DropRewardAsync", player).ConfigureAwait(false);

        Assert.That(player.CurrentMap!.GetDropsInRange(player.Position, 3).OfType<DroppedItem>(), Is.Empty, "reward must not fall on the ground when bag is full");
        Assert.That(player.Inventory!.Items.Where(i => i.Definition is { Group: 14, Number: 200 }), Is.Empty);
        var entries = await HNMO.GameLogic.PlugIns.GremoryCase.GremoryCaseStore.ListAsync(
            gameContext.PersistenceContextProvider,
            gameContext.Configuration,
            accountId,
            player.SelectedCharacter!.Id,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance).ConfigureAwait(false);
        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.That(entries[0].Reward.Item.Group, Is.EqualTo(14));
        Assert.That(entries[0].Reward.Item.Number, Is.EqualTo(200));
    }

    /// <summary>When the bag is full and Gremory Case refuses AddAsync (e.g. empty character id), the reward drops on the ground once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheCrywolfRewardWhenGremoryRefusesDropsOnGroundOnceAsync()
    {
        var gameContext = (GameContext)GameContextTestHelper.CreateGameContext();
        var boxDef = new BasicModel.ItemDefinition { Group = 14, Number = 200, Name = "Crywolf Box", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var fillerDef = new BasicModel.ItemDefinition { Group = 14, Number = 201, Name = "Filler", Width = 1, Height = 1, Durability = 1, IsActive = true };
        gameContext.Configuration.Items.Add(boxDef);
        gameContext.Configuration.Items.Add(fillerDef);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var account = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Account>();
        account.LoginName = "cw-refused";
        player.Account = account;
        // Leave SelectedCharacter.Id == Guid.Empty so GremoryCaseStore.AddAsync returns "invalid".
        player.SelectedCharacter!.Id = Guid.Empty;

        for (byte slot = 12; slot < 76; slot++)
        {
            var filler = player.PersistenceContext.CreateNew<Item>();
            filler.Definition = fillerDef;
            filler.Durability = 1;
            await player.Inventory!.AddItemAsync(slot, filler).ConfigureAwait(false);
        }

        var definition = new CrywolfEventDefinition { MapNumber = 0, RewardItemGroup = 14, RewardItemNumber = 200 };
        using var crywolf = (CrywolfContext)Activator.CreateInstance(typeof(CrywolfContext), BindingFlags.Instance | BindingFlags.NonPublic, null, [gameContext, definition, null], null)!;

        await InvokeAsync(crywolf, "DropRewardAsync", player).ConfigureAwait(false);

        var drops = player.CurrentMap!.GetDropsInRange(player.Position, 3).OfType<DroppedItem>().ToList();
        Assert.That(drops, Has.Count.EqualTo(1));
        Assert.That(drops[0].Item.Definition, Is.SameAs(boxDef));
    }

    /// <summary>When Gremory Case returns <c>uncertain</c>, the reward must NOT drop on the ground (could duplicate).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheCrywolfRewardWhenGremoryIsUncertainDoesNotDropOnGroundAsync()
    {
        var gameContext = (GameContext)GameContextTestHelper.CreateGameContext();
        var boxDef = new BasicModel.ItemDefinition { Group = 14, Number = 200, Name = "Crywolf Box", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var fillerDef = new BasicModel.ItemDefinition { Group = 14, Number = 201, Name = "Filler", Width = 1, Height = 1, Durability = 1, IsActive = true };
        gameContext.Configuration.Items.Add(boxDef);
        gameContext.Configuration.Items.Add(fillerDef);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var account = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Account>();
        account.LoginName = "cw-uncertain";
        player.Account = account;
        player.SelectedCharacter!.Id = Guid.NewGuid();

        for (byte slot = 12; slot < 76; slot++)
        {
            var filler = player.PersistenceContext.CreateNew<Item>();
            filler.Definition = fillerDef;
            filler.Durability = 1;
            await player.Inventory!.AddItemAsync(slot, filler).ConfigureAwait(false);
        }

        // Force GremoryCaseStore.AddAsync to return UncertainError by making the commit throw AND the receipt check throw.
        var failingProvider = new Mock<HNMO.Persistence.IPersistenceContextProvider>();
        failingProvider
            .Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>()))
            .Throws(new IOException("receipt unavailable"));
        failingProvider
            .Setup(p => p.CreateNewContext(It.IsAny<GameConfiguration>()))
            .Throws(new IOException("db unavailable"));
        var readCalls = 0;
        var realProvider = gameContext.PersistenceContextProvider;
        var ctxMock = new Mock<HNMO.Persistence.IPlayerContext>();
        ctxMock.Setup(c => c.GetPendingAssetOperationsAsync(It.IsAny<Guid>(), It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(Array.Empty<AssetOperation>());
        ctxMock.Setup(c => c.SaveChangesWithAssetOperationAsync(It.IsAny<HNMO.Persistence.AssetOperationRequest>(), It.IsAny<System.Threading.CancellationToken>()))
            .ThrowsAsync(new IOException("commit answer lost"));
        failingProvider
            .Setup(p => p.CreateNewContext(It.IsAny<GameConfiguration>()))
            .Returns((GameConfiguration cfg) => System.Threading.Interlocked.Increment(ref readCalls) == 1
                ? realProvider.CreateNewContext(cfg)
                : ctxMock.Object);
        typeof(GameContext).GetField("<PersistenceContextProvider>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(gameContext, failingProvider.Object);

        var definition = new CrywolfEventDefinition { MapNumber = 0, RewardItemGroup = 14, RewardItemNumber = 200 };
        using var crywolf = (CrywolfContext)Activator.CreateInstance(typeof(CrywolfContext), BindingFlags.Instance | BindingFlags.NonPublic, null, [gameContext, definition, null], null)!;

        await InvokeAsync(crywolf, "DropRewardAsync", player).ConfigureAwait(false);

        Assert.That(player.CurrentMap!.GetDropsInRange(player.Position, 3).OfType<DroppedItem>(), Is.Empty, "uncertain Gremory commit must not also drop on the ground");
    }

    /// <summary>A MuRummy card piece dropped by a monster gets an Event origin naming the monster when it is picked up.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AMuRummyCardPieceGetsAnOriginAtPickupAsync()
    {
        var state = Path.Combine(Path.GetTempPath(), $"hnmo-k4-rummy-{Guid.NewGuid():N}.json");
        try
        {
            var gameContext = GameContextTestHelper.CreateGameContext();
            gameContext.Configuration.Items.Add(new BasicModel.ItemDefinition { Group = 14, Number = 215, Name = "Card Piece", Width = 1, Height = 1, Durability = 24, IsActive = true });
            var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
            var plugIn = new S6EventsPlugIn
            {
                Configuration = new S6EventsConfiguration { Enabled = true, MuRummyEnabled = true, MuRummyCardPieceDropRatePer10k = 10_000, FileName = state },
                IsSeasonNineRealm = () => true,
            };
            var monster = CreateMonster(gameContext, player.CurrentMap!, 3, "Spider", player.Position.X, player.Position.Y);

            await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);

            var origin = await PickUpAsync(player).ConfigureAwait(false);
            Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.Event));
            Assert.That(origin!.SourceDetail, Is.EqualTo("MuRummy card piece"));
            Assert.That(origin.MonsterName, Is.EqualTo("Spider"));
        }
        finally
        {
            File.Delete(state);
        }
    }

    /// <summary>
    /// An Imperial Guardian boss's fragments wait for their origin until they are picked up, then get a MiniGame origin
    /// naming the boss.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ImperialGuardianFragmentsGetAnOriginAtPickupAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        gameContext.Configuration.Items.Add(new BasicModel.ItemDefinition { Group = 14, Number = 103, Name = "Secromicon Fragment", Width = 1, Height = 1, Durability = 1, IsActive = true });
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var mapDefinition = new BasicModel.GameMapDefinition { Number = 69, TerrainData = new byte[ushort.MaxValue + 3] };
        var entrance = new BasicModel.ExitGate { Map = mapDefinition, IsSpawnGate = true, X1 = 100, Y1 = 100, X2 = 101, Y2 = 101 };
        mapDefinition.ExitGates.Add(entrance);
        gameContext.Configuration.Maps.Add(mapDefinition);
        var miniGame = new BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.ImperialGuardian,
            GameLevel = 1,
            MinimumPlayerCount = 1,
            MaximumPlayerCount = 5,
            EnterDuration = TimeSpan.FromMinutes(5),
            GameDuration = TimeSpan.FromMinutes(15),
            ExitDuration = TimeSpan.FromMinutes(1),
            MapCreationPolicy = MiniGameMapCreationPolicy.Shared,
            Entrance = entrance,
        };
        await using var imperialGuardian = (ImperialGuardianContext)await gameContext.MiniGames.GetOrCreateAsync(miniGame, null!).ConfigureAwait(false);
        var boss = CreateMonster(gameContext, imperialGuardian.Map, 508, "Gaion Kharein", 120, 120);

        await InvokeAsync(imperialGuardian, "DropFragmentItemsAsync", boss, new DeathInformation(player.Id, player.Name, default, 0)).ConfigureAwait(false);

        var fragments = imperialGuardian.Map.GetDropsInRange(boss.Position, 3).OfType<DroppedItem>().ToList();
        Assert.That(fragments, Is.Not.Empty);
        var fragment = fragments[0].Item;
        Assert.That(await K4Trace.OriginAsync(fragment).ConfigureAwait(false), Is.Null, "a low-value item on the ground has no origin yet");

        ItemTraceHelper.OnPickedUp(fragment, player, "Imperial Guardian");

        var origin = await K4Trace.OriginAsync(fragment).ConfigureAwait(false);
        Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.MiniGame));
        Assert.That(origin!.SourceDetail, Is.EqualTo("Imperial Guardian fragment"));
        Assert.That(origin.MonsterName, Is.EqualTo("Gaion Kharein"));
        Assert.That(origin.OwnerCharacter, Is.EqualTo(player.SelectedCharacter!.Name));
    }

    /// <summary>Checks the drop next to the player has no origin yet, picks it up and reads its origin.</summary>
    private static async Task<ItemOriginRecord?> PickUpAsync(Player player)
    {
        var drop = player.CurrentMap!.GetDropsInRange(player.Position, 3).OfType<DroppedItem>().Single();
        Assert.That(await K4Trace.OriginAsync(drop.Item).ConfigureAwait(false), Is.Null, "a low-value item on the ground has no origin yet");

        await new PickupItemAction().PickupItemAsync(player, drop.Id).ConfigureAwait(false);

        var picked = player.Inventory!.Items.Single(i => i.Serial == drop.Item.Serial);
        return await K4Trace.OriginAsync(picked).ConfigureAwait(false);
    }

    private static Monster CreateMonster(IGameContext gameContext, GameMap map, short number, string name, byte x, byte y)
    {
        var definition = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = number, Designation = name, ObjectKind = NpcObjectKind.Monster };
        definition.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 100 });
        var area = new BasicModel.MonsterSpawnArea { MonsterDefinition = definition, GameMap = map.Definition, X1 = x, X2 = x, Y1 = y, Y2 = y, Quantity = 1 };
        var monster = new Monster(area, definition, map, NullDropGenerator.Instance, new Mock<INpcIntelligence>().Object, gameContext.PlugInManager, gameContext.PathFinderPool);
        monster.Initialize();
        return monster;
    }

    private static async Task InvokeAsync(object target, string method, params object[] args)
    {
        var result = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);
        switch (result)
        {
            case ValueTask valueTask:
                await valueTask.ConfigureAwait(false);
                break;
            case Task task:
                await task.ConfigureAwait(false);
                break;
        }
    }
}
