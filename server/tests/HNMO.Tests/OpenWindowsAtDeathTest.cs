// <copyright file="OpenWindowsAtDeathTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.Trade;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Tests that the windows and requests of a character end when it dies.
/// </summary>
[TestFixture]
public class OpenWindowsAtDeathTest
{
    /// <summary>The dialog of an NPC is closed.</summary>
    /// <param name="hasCrafting">If set to <c>true</c>, the NPC offers item craftings.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask NpcDialogIsClosedAsync(bool hasCrafting)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventoryView = Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateInventoryListPlugIn>()!);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateNpc(hasCrafting, false)).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened), "test setup");

        await player.KillInstantlyAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead));
            Assert.That(player.IsAlive, Is.False);
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.BackupInventory, Is.Null);
        });
        Mock.Get(player.ViewPlugIns.GetPlugIn<INpcDialogClosedPlugIn>()!).Verify(p => p.DialogClosedAsync(It.IsAny<MonsterDefinition>()), Times.Once);

        // The close request of the client comes late then, and doesn't change the state of the dead character.
        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead));
    }

    /// <summary>
    /// The windows of all kinds of NPCs close, with the NPCs as they are in the data of the seasons. Season 6.3, Season 9 and
    /// the Arena share theirs; Classic has its own.
    /// </summary>
    /// <param name="isClassic">If set to <c>true</c>, the data of Classic 0.97d.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task WindowsOfAllNpcsAreClosedAsync(bool isClassic)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase data = isClassic
            ? new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, NullLoggerFactory.Instance)
            : new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance);
        await data.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await provider.CreateNewConfigurationContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var npcs = configuration.Monsters
            .Where(m => m.NpcWindow != NpcWindow.Undefined || m.MerchantStore is not null || m.ItemCraftings.Any())
            .DistinctBy(m => (m.NpcWindow, IsMerchant: m.MerchantStore is not null, HasCrafting: m.ItemCraftings.Any()))
            .ToList();
        Assert.That(npcs, Has.Count.GreaterThan(3), "test setup");

        var opened = 0;
        foreach (var npc in npcs)
        {
            var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventoryView = Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateInventoryListPlugIn>()!);
            Mock.Get(player.Account!).Setup(a => a.Vault).Returns(context.CreateNew<ItemStorage>());
            await new TalkNpcAction().TalkToNpcAsync(player, new NonPlayerCharacter(null!, npc, null!)).ConfigureAwait(false);
            opened += player.PlayerState.CurrentState == PlayerState.NpcDialogOpened ? 1 : 0;

            await player.KillInstantlyAsync().ConfigureAwait(false);

            Assert.That((player.PlayerState.CurrentState, player.OpenedNpc), Is.EqualTo((PlayerState.Dead, (NonPlayerCharacter?)null)), $"{npc.Number} {npc.NpcWindow}");
        }

        Assert.That(opened, Is.GreaterThan(npcs.Count / 2), "most of them open a window for this character");
    }

    /// <summary>What lay in the crafting dialog is back in the inventory after the respawn.</summary>
    /// <param name="isInventoryFull">If set to <c>true</c>, there is no space left; then nothing is lost, either.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask ItemsOfCraftingDialogComeBackAsync(bool isInventoryFull)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventoryView = Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateInventoryListPlugIn>()!);
        var map = player.SelectedCharacter!.CurrentMap!;
        Mock.Get(map).Setup(m => m.ExitGates).Returns(new List<ExitGate> { new() { Map = map, IsSpawnGate = true, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100 } });
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        player.RespawnDelay = TimeSpan.FromMilliseconds(50);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateNpc(true, false)).ConfigureAwait(false);
        var item = new Item { Definition = new ItemDefinition { Width = 1, Height = 1, IsActive = true } };
        Assert.That(await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True, "test setup");
        while (isInventoryFull && await player.Inventory!.AddItemAsync(new Item { Definition = item.Definition }).ConfigureAwait(false))
        {
            // Goes on until there is no space left.
        }

        var inventoryView = Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateInventoryListPlugIn>()!);
        inventoryView.Invocations.Clear();
        await player.KillInstantlyAsync().ConfigureAwait(false);
        Assert.That(player.TemporaryStorage!.Items, Has.Member(item), "not while a running crafting could still use it");

        await WaitUntilAsync(() => player.IsAlive
            && player.PlayerState.CurrentState == PlayerState.EnteredWorld
            && inventoryView.Invocations.Any(inv => inv.Method.Name == nameof(IUpdateInventoryListPlugIn.UpdateInventoryListAsync))).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.Inventory!.Items.Contains(item), Is.EqualTo(!isInventoryFull));
            Assert.That(player.TemporaryStorage!.Items.Contains(item), Is.EqualTo(isInventoryFull));
        });
        // TemporaryStorageReturner.ReturnAfterDialogAsync always refreshes the client's inventory list on dialog close.
        inventoryView.Verify(p => p.UpdateInventoryListAsync(), Times.Once());
    }

    /// <summary>
    /// A disconnect while <see cref="TemporaryStorageReturner.PlaceOneByOneAsync"/> is between removing the item from
    /// temporary storage and putting it back does not lose the item.
    /// </summary>
    [Test]
    public async ValueTask DisconnectDuringTemporaryStorageReturn_DoesNotLoseItemAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventoryView = Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateInventoryListPlugIn>()!);
        var item = new Item { Definition = new ItemDefinition { Width = 1, Height = 1, IsActive = true } };
        Assert.That(await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True, "test setup");

        var itemRemovedFromTemp = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowInventoryCheckToFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var fullInventory = new Mock<IInventoryStorage>();
        fullInventory
            .Setup(i => i.AddItemAsync(item))
            .Returns(async () =>
            {
                itemRemovedFromTemp.TrySetResult();
                await allowInventoryCheckToFinish.Task.ConfigureAwait(false);
                return false;
            });

        var returnTask = player.RunPersistenceExclusiveAsync(
            () => TemporaryStorageReturner.PlaceOneByOneAsync(player, player.TemporaryStorage!, fullInventory.Object).AsTask() is var t
                ? new ValueTask(t)
                : ValueTask.CompletedTask)
            .AsTask();

        await itemRemovedFromTemp.Task.ConfigureAwait(false);
        Assert.That(player.TemporaryStorage.Items, Does.Not.Contain(item), "test setup: item is mid-move");

        var disconnectTask = player.DisconnectAsync().AsTask();
        allowInventoryCheckToFinish.TrySetResult();

        await Task.WhenAll(returnTask, disconnectTask).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Contains(item), Is.True, "item must be saved to inventory on disconnect");
    }

    /// <summary>The return of the crafting items after a death waits for another operation of the player, however the death came.</summary>
    /// <param name="diesInOwnRequest">If set to <c>true</c>, the player dies inside of its own request, e.g. by reflected damage.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask ReturnAfterDeathWaitsForRunningOperationAsync(bool diesInOwnRequest)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventoryView = Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateInventoryListPlugIn>()!);
        var map = player.SelectedCharacter!.CurrentMap!;
        Mock.Get(map).Setup(m => m.ExitGates).Returns(new List<ExitGate> { new() { Map = map, IsSpawnGate = true, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100 } });
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        player.RespawnDelay = TimeSpan.FromMilliseconds(200);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateNpc(true, false)).ConfigureAwait(false);
        var item = new Item { Definition = new ItemDefinition { Width = 1, Height = 1, IsActive = true } };
        Assert.That(await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True, "test setup");

        var inventoryView = Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateInventoryListPlugIn>()!);
        inventoryView.Invocations.Clear();
        if (diesInOwnRequest)
        {
            await player.RunPersistenceExclusiveAsync(() => player.KillInstantlyAsync()).ConfigureAwait(false);
        }
        else
        {
            await player.KillInstantlyAsync().ConfigureAwait(false);
        }

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            await Task.Delay(1000).ConfigureAwait(false);
            Assert.That(player.Inventory!.Items.Contains(item), Is.False, "moved while another operation held the lock");
        }).ConfigureAwait(false);

        await WaitUntilAsync(() => player.IsAlive
            && player.PlayerState.CurrentState == PlayerState.EnteredWorld
            && inventoryView.Invocations.Any(inv => inv.Method.Name == nameof(IUpdateInventoryListPlugIn.UpdateInventoryListAsync))).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items.Contains(item), Is.True);
    }

    /// <summary>An invitation to a party ends, and a late answer has no effect.</summary>
    [Test]
    public async ValueTask PartyInvitationEndsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var requester = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await new PartyRequestAction().HandlePartyRequestAsync(requester, player).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.PartyRequest), "test setup");

        await player.KillInstantlyAsync().ConfigureAwait(false);

        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead));
        Assert.That(player.LastPartyRequester, Is.Null);
        await new PartyResponseAction().HandleResponseAsync(player, player.LastPartyRequestDetails.RequesterId, true).ConfigureAwait(false);
        Assert.That(player.Party, Is.Null);
    }

    /// <summary>A trade is cancelled for both players, and the offered zen comes back.</summary>
    /// <param name="step">The step of the trade.</param>
    [TestCase("requested")]
    [TestCase("opened")]
    [TestCase("confirmed")]
    public async ValueTask TradeIsCancelledAsync(string step)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventoryView = Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateInventoryListPlugIn>()!);
        var partner = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = 1_000;
        await new TradeRequestAction().RequestTradeAsync(player, partner).ConfigureAwait(false);
        if (step != "requested")
        {
            await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
            await new TradeMoneyAction().TradeMoneyAsync(player, 400).ConfigureAwait(false);
            Assert.That(player.Money, Is.EqualTo(600), "test setup");
        }

        if (step == "confirmed")
        {
            await new TradeButtonAction().TradeButtonChangedAsync(player, TradeButtonState.Checked).ConfigureAwait(false);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeButtonPressed), "test setup");
        }

        await player.KillInstantlyAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead));
            Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            Assert.That(player.TradingPartner, Is.Null);
            Assert.That(partner.TradingPartner, Is.Null);
            Assert.That(player.Money, Is.EqualTo(1_000));
            Assert.That(player.TradingMoney, Is.EqualTo(0));
        });
    }

    /// <summary>The shop of a merchant doesn't open anymore when its dialog ended before.</summary>
    [Test]
    public async ValueTask MerchantWindowDoesNotOpenAfterItsDialogEndedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventoryView = Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateInventoryListPlugIn>()!);
        var talk = new TalkNpcAction().TalkToNpcAsync(player, CreateNpc(false, true)).AsTask();
        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld), "test setup");

        await talk.ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IOpenNpcWindowPlugIn>()!).Verify(p => p.OpenNpcWindowAsync(It.IsAny<NpcWindow>()), Times.Never);
    }

    /// <summary>A player can't invite itself into a party.</summary>
    [Test]
    public async ValueTask PartyWithItselfIsIgnoredAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(GameContextTestHelper.CreateGameContext()).ConfigureAwait(false);

        await new PartyRequestAction().HandlePartyRequestAsync(player, player).ConfigureAwait(false);

        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var end = DateTime.UtcNow.AddSeconds(20);
        while (!condition() && DateTime.UtcNow < end)
        {
            await Task.Delay(20).ConfigureAwait(false);
        }

        Assert.That(condition(), Is.True);
    }

    private static NonPlayerCharacter CreateNpc(bool hasCrafting, bool isMerchant)
    {
        var definition = new Mock<MonsterDefinition>();
        definition.SetupAllProperties();
        definition.Setup(d => d.ItemCraftings).Returns(hasCrafting ? new List<ItemCrafting> { new() } : new List<ItemCrafting>());
        definition.Object.NpcWindow = hasCrafting ? NpcWindow.ChaosMachine : NpcWindow.Lahap;
        if (isMerchant)
        {
            var store = new Mock<ItemStorage>();
            store.SetupAllProperties();
            store.Setup(s => s.Items).Returns(new List<Item> { new() { Definition = new ItemDefinition { Width = 1, Height = 1, IsActive = true } } });
            definition.Setup(d => d.MerchantStore).Returns(store.Object);
        }

        return new NonPlayerCharacter(null!, definition.Object, null!);
    }
}
