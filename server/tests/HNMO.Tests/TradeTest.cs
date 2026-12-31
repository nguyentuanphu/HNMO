// <copyright file="TradeTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameServer.MessageHandler.Trade;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests for the trade actions.
/// </summary>
[TestFixture]
public class TradeTest
{
    /// <summary>
    /// Tests the trade request.
    /// </summary>
    [Test]
    public async ValueTask TestTradeRequestAsync()
    {
        var player = this.CreateTrader(PlayerState.EnteredWorld); // The player which will send the trade request
        var tradePartner = this.CreateTrader(PlayerState.EnteredWorld); // The player which will receive the trade request

        var packetHandler = new TradeRequestAction();
        var success = await packetHandler.RequestTradeAsync(player, tradePartner).ConfigureAwait(false);
        Assert.AreEqual(true, success);
        Assert.AreSame(tradePartner, player.TradingPartner);
        Assert.AreSame(player, tradePartner.TradingPartner);
        Assert.AreEqual(PlayerState.TradeRequested, player.PlayerState.CurrentState);
        Assert.AreEqual(PlayerState.TradeRequested, tradePartner.PlayerState.CurrentState);
        Mock.Get(tradePartner.ViewPlugIns.GetPlugIn<IShowTradeRequestPlugIn>()!).Verify(view => view!.ShowTradeRequestAsync(player), Times.Once);
    }

    /// <summary>
    /// Tests the trade response.
    /// </summary>
    [Test]
    public async ValueTask TestTradeResponseAsync()
    {
        var requester = this.CreateTrader(PlayerState.TradeRequested);
        var responder = this.CreateTrader(PlayerState.TradeRequested);
        var session = new TradeSession(requester, responder);
        requester.TradeSession = session;
        responder.TradeSession = session;
        requester.TradingPartner = responder;
        responder.TradingPartner = requester;
        var responseHandler = new TradeAcceptAction();
        await responseHandler.HandleTradeAcceptAsync(responder, true).ConfigureAwait(false);
        Assert.AreEqual(requester.PlayerState.CurrentState, PlayerState.TradeOpened);
        Assert.AreEqual(responder.PlayerState.CurrentState, PlayerState.TradeOpened);
        Mock.Get(requester.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!).Verify(view => view!.ShowTradeRequestAnswerAsync(true), Times.Once);
    }

    /// <summary>
    /// Tests the cancellation of a trade.
    /// </summary>
    [Test]
    public async ValueTask TradeCancelTestAsync()
    {
        var trader1 = this.CreateTrader(PlayerState.TradeOpened);
        var trader2 = this.CreateTrader(PlayerState.TradeOpened);
        SetTradePair(trader1, trader2);
        var cancelTrader = new TradeCancelAction();
        await cancelTrader.CancelTradeAsync(trader1).ConfigureAwait(false);
        Assert.AreEqual(PlayerState.EnteredWorld, trader1.PlayerState.CurrentState);
        Assert.AreEqual(PlayerState.EnteredWorld, trader2.PlayerState.CurrentState);

        Mock.Get(trader1.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(view => view!.TradeFinishedAsync(TradeResult.Cancelled), Times.Once);
        Mock.Get(trader2.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(view => view!.TradeFinishedAsync(TradeResult.Cancelled), Times.Once);
    }

    /// <summary>
    /// Tests the finishing of a trade.
    /// </summary>
    [Test]
    public async ValueTask TradeFinishTestAsync()
    {
        var trader1 = this.CreateTrader(PlayerState.TradeOpened);
        var trader2 = this.CreateTrader(PlayerState.TradeOpened);
        SetTradePair(trader1, trader2);

        var gameContext = new Mock<IGameContext>();
        gameContext.Setup(c => c.PlugInManager).Returns(new PlugInManager(null, new NullLoggerFactory(), null, null));
        gameContext.Setup(c => c.PersistenceContextProvider).Returns(new InMemoryPersistenceContextProvider());

        Mock.Get(trader1).Setup(m => m.GameContext).Returns(gameContext.Object);
        Mock.Get(trader2).Setup(m => m.GameContext).Returns(gameContext.Object);

        var tradeButtonHandler = new TradeButtonAction();
        await tradeButtonHandler.TradeButtonChangedAsync(trader1, TradeButtonState.Unchecked).ConfigureAwait(false);
        Assert.AreEqual(trader1.PlayerState.CurrentState, PlayerState.TradeOpened);
        await tradeButtonHandler.TradeButtonChangedAsync(trader1, TradeButtonState.Checked).ConfigureAwait(false);
        Assert.AreEqual(trader1.PlayerState.CurrentState, PlayerState.TradeButtonPressed);
        Assert.AreEqual(trader2.PlayerState.CurrentState, PlayerState.TradeOpened);
        await tradeButtonHandler.TradeButtonChangedAsync(trader2, TradeButtonState.Checked).ConfigureAwait(false);
        Assert.AreEqual(trader1.PlayerState.CurrentState, PlayerState.EnteredWorld);
        Assert.AreEqual(trader2.PlayerState.CurrentState, PlayerState.EnteredWorld);
        Mock.Get(trader1.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(view => view!.TradeFinishedAsync(TradeResult.Success), Times.Once);
        Mock.Get(trader2.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(view => view!.TradeFinishedAsync(TradeResult.Success), Times.Once);
    }

    /// <summary>
    /// The zen which is already offered in a trade still belongs to the player, so the offer can be
    /// changed to any amount up to the inventory money plus the offered money.
    /// </summary>
    [Test]
    public async ValueTask TradeMoneyCanBeChangedWithTheAlreadyOfferedZenAsync()
    {
        var trader = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var partner = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        trader.Money = 1_000;
        await new TradeRequestAction().RequestTradeAsync(trader, partner).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        var action = new TradeMoneyAction();

        await action.TradeMoneyAsync(trader, 1_000).ConfigureAwait(false);
        Assert.That(trader.TradingMoney, Is.EqualTo(1_000));
        Assert.That(trader.Money, Is.EqualTo(0));

        await action.TradeMoneyAsync(trader, 400).ConfigureAwait(false);
        Assert.That(trader.TradingMoney, Is.EqualTo(400));
        Assert.That(trader.Money, Is.EqualTo(600));

        await action.TradeMoneyAsync(trader, 900).ConfigureAwait(false);
        Assert.That(trader.TradingMoney, Is.EqualTo(900));
        Assert.That(trader.Money, Is.EqualTo(100));

        // More than the player owns in total is refused, and changes nothing.
        await action.TradeMoneyAsync(trader, 1_001).ConfigureAwait(false);
        Assert.That(trader.TradingMoney, Is.EqualTo(900));
        Assert.That(trader.Money, Is.EqualTo(100));
    }

    /// <summary>
    /// Tests a trade of items.
    /// </summary>
    [Test]
    public async ValueTask TradeItemsAsync()
    {
        var trader1 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var trader2 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var tradeRequestAction = new TradeRequestAction();
        var tradeResponseAction = new TradeAcceptAction();

        var item1 = this.GetItem();
        var item2 = this.GetItem();
        await trader1.Inventory!.AddItemAsync(20, item1).ConfigureAwait(false);
        await trader1.Inventory.AddItemAsync(21, item2).ConfigureAwait(false);
        await tradeRequestAction.RequestTradeAsync(trader1, trader2).ConfigureAwait(false);
        await tradeResponseAction.HandleTradeAcceptAsync(trader2, true).ConfigureAwait(false);
        var itemMoveAction = new MoveItemAction();
        await itemMoveAction.MoveItemAsync(trader1, 20, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await itemMoveAction.MoveItemAsync(trader1, 21, Storages.Inventory, 2, Storages.Trade).ConfigureAwait(false);
        Assert.That(trader1.TemporaryStorage!.Items.First(), Is.SameAs(item1));

        var tradeButtonHandler = new TradeButtonAction();
        await tradeButtonHandler.TradeButtonChangedAsync(trader1, TradeButtonState.Checked).ConfigureAwait(false);
        await tradeButtonHandler.TradeButtonChangedAsync(trader2, TradeButtonState.Checked).ConfigureAwait(false);
        Assert.That(trader1.Inventory.ItemStorage.Items, Is.Empty);
        Assert.That(trader2.Inventory!.ItemStorage.Items.First(), Is.SameAs(item1));
    }

    /// <summary>
    /// Tests a trade of items, when it failes due to missing inventory space.
    /// </summary>
    [Test]
    public async ValueTask TradeFailedItemsNotFitAsync()
    {
        var trader1 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var trader2 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var tradeRequestAction = new TradeRequestAction();
        var tradeResponseAction = new TradeAcceptAction();

        // Fill up inventory of the receiving player
        for (byte i = (byte)(InventoryConstants.LastEquippableItemSlotIndex + 1); i < 64 + InventoryConstants.LastEquippableItemSlotIndex; i++)
        {
            var item = this.GetItem();
            await trader2.Inventory!.AddItemAsync(i, item).ConfigureAwait(false);
        }

        // Create items which should be traded.
        var item1 = this.GetItem();
        var item2 = this.GetItem();
        await trader1.Inventory!.AddItemAsync(20, item1).ConfigureAwait(false);
        await trader1.Inventory.AddItemAsync(21, item2).ConfigureAwait(false);

        // Set up the trade
        await tradeRequestAction.RequestTradeAsync(trader1, trader2).ConfigureAwait(false);
        await tradeResponseAction.HandleTradeAcceptAsync(trader2, true).ConfigureAwait(false);
        var itemMoveAction = new MoveItemAction();
        await itemMoveAction.MoveItemAsync(trader1, 20, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await itemMoveAction.MoveItemAsync(trader1, 21, Storages.Inventory, 2, Storages.Trade).ConfigureAwait(false);
        Assert.That(trader1.TemporaryStorage!.Items.First(), Is.SameAs(item1));

        // Accept the trade on both ends
        var tradeButtonHandler = new TradeButtonAction();
        await tradeButtonHandler.TradeButtonChangedAsync(trader1, TradeButtonState.Checked).ConfigureAwait(false);
        await tradeButtonHandler.TradeButtonChangedAsync(trader2, TradeButtonState.Checked).ConfigureAwait(false);

        // Check result
        Assert.That(trader1.Inventory.ItemStorage.Items, Is.Not.Empty);
        Assert.That(trader1.Inventory!.ItemStorage.Items.First(), Is.SameAs(item1));
        Assert.That(trader1.Inventory!.ItemStorage.Items.Last(), Is.SameAs(item2));
    }

    /// <summary>
    /// Tests that a trade cancellation still gives all valid items back when one offered item is invalid.
    /// </summary>
    [Test]
    public async ValueTask TradeCancelIgnoresInvalidBackupItemsAsync()
    {
        var trader1 = this.CreateTrader(PlayerState.TradeOpened);
        var trader2 = this.CreateTrader(PlayerState.TradeOpened);
        Mock.Get(trader1).Setup(t => t.Logger).Returns(NullLogger.Instance);
        Mock.Get(trader2).Setup(t => t.Logger).Returns(NullLogger.Instance);
        trader1.TradingPartner = trader2;
        trader2.TradingPartner = trader1;

        var brokenItem = new Mock<Item>();
        brokenItem.SetupAllProperties();
        brokenItem.Object.ItemSlot = 20;

        var validItem = new Mock<Item>();
        validItem.SetupAllProperties();
        validItem.Object.ItemSlot = 21;

        trader1.Inventory!.ItemStorage.Items.Add(brokenItem.Object);
        trader1.Inventory.ItemStorage.Items.Add(validItem.Object);
        trader1.BackupInventory = new BackupItemStorage(trader1.Inventory.ItemStorage);
        trader1.Inventory.ItemStorage.Items.Clear();
        Mock.Get(trader1.TemporaryStorage!).Setup(s => s.Items).Returns(new List<Item> { brokenItem.Object, validItem.Object });

        var inventoryMock = Mock.Get(trader1.Inventory!);
        inventoryMock.Setup(i => i.AddItemAsync(20, brokenItem.Object)).Throws(new InvalidOperationException("broken test item"));
        inventoryMock.Setup(i => i.AddItemAsync(21, validItem.Object)).Returns(new ValueTask<bool>(true));

        var cancelAction = new TradeCancelAction();
        await cancelAction.CancelTradeAsync(trader1).ConfigureAwait(false);

        Assert.That(trader1.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(trader2.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        inventoryMock.Verify(i => i.AddItemAsync(21, validItem.Object), Times.Once);
        Assert.That(trader1.Inventory.ItemStorage.Items, Is.EqualTo(new[] { brokenItem.Object }), "the broken item is kept too");
        Assert.That(trader1.BackupInventory, Is.Null);
    }

    /// <summary>
    /// A trade already persisted to the trade context must never be rolled back because a player
    /// persistence context cannot track the transferred item after the commit.
    /// </summary>
    [Test]
    public async ValueTask CommittedTradeDoesNotRestoreOriginalInventoriesAfterTrackingConflictAsync()
    {
        var trader1 = this.CreateTrader(PlayerState.TradeOpened);
        var trader2 = this.CreateTrader(PlayerState.TradeOpened);
        SetTradePair(trader1, trader2);
        trader1.Money = 1000;
        trader2.Money = 1000;
        trader1.TradingMoney = 100;
        trader2.TradingMoney = 200;

        var offered = this.GetItem();
        offered.Definition = new ItemDefinition { Width = 1, Height = 1, IsTradable = true };
        Mock.Get(trader1.TemporaryStorage!).Setup(s => s.Items).Returns(new List<Item> { offered });
        Mock.Get(trader1.Inventory!).Setup(s => s.TryTakeAllAsync(It.IsAny<IStorage>())).Returns(new ValueTask<bool>(true));
        Mock.Get(trader2.Inventory!).Setup(s => s.TryTakeAllAsync(It.IsAny<IStorage>())).Returns(new ValueTask<bool>(true));

        var tradeContext = new Mock<IContext>();
        tradeContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(new ValueTask<bool>(true));
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewTradeContext()).Returns(tradeContext.Object);
        var gameContext = new Mock<IGameContext>();
        gameContext.Setup(c => c.PersistenceContextProvider).Returns(provider.Object);
        gameContext.Setup(c => c.PlugInManager).Returns(new PlugInManager(null, new NullLoggerFactory(), null, null));
        Mock.Get(trader1).Setup(t => t.GameContext).Returns(gameContext.Object);
        Mock.Get(trader2).Setup(t => t.GameContext).Returns(gameContext.Object);
        Mock.Get(trader2.PersistenceContext).Setup(c => c.AttachWithoutParent(offered))
            .Throws(new InvalidOperationException("An item with the same Id is already tracked."));

        var action = new TradeButtonAction();
        await action.TradeButtonChangedAsync(trader1, TradeButtonState.Checked).ConfigureAwait(false);
        await action.TradeButtonChangedAsync(trader2, TradeButtonState.Checked).ConfigureAwait(false);

        tradeContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        Mock.Get(trader1.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!)
            .Verify(v => v!.TradeFinishedAsync(TradeResult.Success), Times.Once);
        Mock.Get(trader2.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!)
            .Verify(v => v!.TradeFinishedAsync(TradeResult.Success), Times.Once);
        Assert.That(trader1.TradingPartner, Is.Null);
        Assert.That(trader2.TradingPartner, Is.Null);
        Assert.That(trader1.Money, Is.EqualTo(1200));
        Assert.That(trader2.Money, Is.EqualTo(1100));
        Mock.Get(trader1.Inventory!).Verify(i => i.Clear(), Times.Never);
        Mock.Get(trader2.Inventory!).Verify(i => i.Clear(), Times.Never);
    }

    /// <summary>
    /// An unsuccessful trade database save must still cancel safely, before any money
    /// is credited or committed-trade results are reported.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask TradeSaveFailureDoesNotReportSuccessAsync(bool throwsException)
    {
        var trader1 = this.CreateTrader(PlayerState.TradeOpened);
        var trader2 = this.CreateTrader(PlayerState.TradeOpened);
        SetTradePair(trader1, trader2);
        trader1.Money = 1000;
        trader2.Money = 1000;
        trader1.TradingMoney = 100;
        trader2.TradingMoney = 200;

        var offered = this.GetItem();
        offered.Definition = new ItemDefinition { Width = 1, Height = 1, IsTradable = true };
        Mock.Get(trader1.TemporaryStorage!).Setup(s => s.Items).Returns(new List<Item> { offered });
        Mock.Get(trader1.Inventory!).Setup(s => s.TryTakeAllAsync(It.IsAny<IStorage>())).Returns(new ValueTask<bool>(true));
        Mock.Get(trader2.Inventory!).Setup(s => s.TryTakeAllAsync(It.IsAny<IStorage>())).Returns(new ValueTask<bool>(true));
        var tradeContext = new Mock<IContext>();
        if (throwsException)
        {
            tradeContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Throws(new InvalidOperationException("Trade persistence failed before commit."));
        }
        else
        {
            tradeContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(new ValueTask<bool>(false));
        }
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewTradeContext()).Returns(tradeContext.Object);
        var gameContext = new Mock<IGameContext>();
        gameContext.Setup(c => c.PersistenceContextProvider).Returns(provider.Object);
        gameContext.Setup(c => c.PlugInManager).Returns(new PlugInManager(null, new NullLoggerFactory(), null, null));
        Mock.Get(trader1).Setup(t => t.GameContext).Returns(gameContext.Object);
        Mock.Get(trader2).Setup(t => t.GameContext).Returns(gameContext.Object);

        var action = new TradeButtonAction();
        await action.TradeButtonChangedAsync(trader1, TradeButtonState.Checked).ConfigureAwait(false);
        await action.TradeButtonChangedAsync(trader2, TradeButtonState.Checked).ConfigureAwait(false);

        tradeContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        Mock.Get(trader1.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!)
            .Verify(v => v!.TradeFinishedAsync(TradeResult.Cancelled), Times.Once);
        Assert.That(trader1.Money, Is.EqualTo(1000 + 100), "the own offer is back");
        Assert.That(trader2.Money, Is.EqualTo(1000 + 200), "the own offer is back");
        Assert.That(trader1.TradingPartner, Is.Null);
        Assert.That(trader2.TradingPartner, Is.Null);
    }

    /// <summary>
    /// A trade must not give a trader more zen than the maximum inventory money. Like in classic MU,
    /// the trade fails instead, and nothing is moved.
    /// </summary>
    [Test]
    public async ValueTask TradeFailsWhenReceivedZenExceedsMaximumInventoryMoneyAsync()
    {
        var trader1 = this.CreateTrader(PlayerState.TradeOpened);
        var trader2 = this.CreateTrader(PlayerState.TradeOpened);
        SetTradePair(trader1, trader2);
        trader1.Money = 1_900_000_000;
        trader2.Money = 1000;
        trader1.TradingMoney = 0;
        trader2.TradingMoney = 200_000_000;

        var tradeContext = new Mock<IContext>();
        tradeContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(new ValueTask<bool>(true));
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewTradeContext()).Returns(tradeContext.Object);
        var gameContext = new Mock<IGameContext>();
        gameContext.Setup(c => c.PersistenceContextProvider).Returns(provider.Object);
        gameContext.Setup(c => c.PlugInManager).Returns(new PlugInManager(null, new NullLoggerFactory(), null, null));
        gameContext.Setup(c => c.Configuration).Returns(new HNMO.Persistence.BasicModel.GameConfiguration { MaximumInventoryMoney = 2_000_000_000 });
        Mock.Get(trader1).Setup(t => t.GameContext).Returns(gameContext.Object);
        Mock.Get(trader2).Setup(t => t.GameContext).Returns(gameContext.Object);

        var action = new TradeButtonAction();
        await action.TradeButtonChangedAsync(trader1, TradeButtonState.Checked).ConfigureAwait(false);
        await action.TradeButtonChangedAsync(trader2, TradeButtonState.Checked).ConfigureAwait(false);

        tradeContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        Mock.Get(trader1.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!)
            .Verify(v => v!.TradeFinishedAsync(TradeResult.Success), Times.Never);
        Assert.That(trader1.Money, Is.EqualTo(1_900_000_000));
        Assert.That(trader2.Money, Is.EqualTo(1000 + 200_000_000), "the offered money is back");
    }

    /// <summary>
    /// Both traders press the trade button at the same time, on their own connections: both see the
    /// other as pressed and both finish the trade. Each locked its own state machine and then waited for
    /// the other's, so the two waited for each other forever. Now the trade finishes exactly once.
    /// </summary>
    [Test]
    public async ValueTask SimultaneousTradeButtonPressesFinishTheTradeOnceAsync()
    {
        var trader1 = this.CreateTrader(PlayerState.TradeOpened);
        var trader2 = this.CreateTrader(PlayerState.TradeOpened);
        SetTradePair(trader1, trader2);
        trader1.Money = 1000;
        trader2.Money = 1000;
        trader1.TradingMoney = 100;
        trader2.TradingMoney = 0;

        var tradeContext = new Mock<IContext>();
        tradeContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(new ValueTask<bool>(true));
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewTradeContext()).Returns(tradeContext.Object);
        var gameContext = new Mock<IGameContext>();
        gameContext.Setup(c => c.PersistenceContextProvider).Returns(provider.Object);
        gameContext.Setup(c => c.PlugInManager).Returns(new PlugInManager(null, new NullLoggerFactory(), null, null));
        Mock.Get(trader1).Setup(t => t.GameContext).Returns(gameContext.Object);
        Mock.Get(trader2).Setup(t => t.GameContext).Returns(gameContext.Object);

        // Both presses happen before either looks at the other's button ...
        var pressed = 0;
        var bothPressed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async ValueTask WaitForBothPressesAsync(StateMachine.StateChangedEventArgs args)
        {
            if (args.CurrentStateState == PlayerState.TradeButtonPressed)
            {
                if (Interlocked.Increment(ref pressed) == 2)
                {
                    bothPressed.TrySetResult();
                }

                await Task.WhenAny(bothPressed.Task, Task.Delay(1000)).ConfigureAwait(false);
            }
        }

        // ... and both finishing presses hold their first lock at the same time, if they can.
        var locked = 0;
        var bothLocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async ValueTask WaitForBothLocksAsync(StateMachine.StateChangeEventArgs args)
        {
            if (args.NextState == PlayerState.EnteredWorld)
            {
                if (Interlocked.Increment(ref locked) == 2)
                {
                    bothLocked.TrySetResult();
                }

                await Task.WhenAny(bothLocked.Task, Task.Delay(1000)).ConfigureAwait(false);
            }
        }

        foreach (var trader in new[] { trader1, trader2 })
        {
            trader.PlayerState.StateChanged += WaitForBothPressesAsync;
            trader.PlayerState.StateChanges += WaitForBothLocksAsync;
        }

        var action = new TradeButtonAction();
        var presses = Task.WhenAll(
            Task.Run(async () => await action.TradeButtonChangedAsync(trader1, TradeButtonState.Checked).ConfigureAwait(false)),
            Task.Run(async () => await action.TradeButtonChangedAsync(trader2, TradeButtonState.Checked).ConfigureAwait(false)));
        var finished = await Task.WhenAny(presses, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(false);

        Assert.That(finished, Is.SameAs(presses), "the two presses waited for each other");
        tradeContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        Mock.Get(trader1.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!)
            .Verify(v => v!.TradeFinishedAsync(It.IsAny<TradeResult>()), Times.Once);
        Mock.Get(trader2.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!)
            .Verify(v => v!.TradeFinishedAsync(TradeResult.Success), Times.Once);
        Assert.That(trader1.Money, Is.EqualTo(1000));
        Assert.That(trader2.Money, Is.EqualTo(1100));
        Assert.That(trader1.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>
    /// A trader who takes back the confirmation is shown to the partner as unchecked (it was shown as checked).
    /// REBUILD of c0dac18c.
    /// </summary>
    [Test]
    public async ValueTask TakingBackTheConfirmationShowsTheButtonUncheckedToThePartnerAsync()
    {
        var trader1 = this.CreateTrader(PlayerState.TradeOpened);
        var trader2 = this.CreateTrader(PlayerState.TradeOpened);
        SetTradePair(trader1, trader2);
        var action = new TradeButtonAction();

        await action.TradeButtonChangedAsync(trader1, TradeButtonState.Checked).ConfigureAwait(false);
        await action.TradeButtonChangedAsync(trader1, TradeButtonState.Unchecked).ConfigureAwait(false);

        var partnerView = Mock.Get(trader2.ViewPlugIns.GetPlugIn<IChangeTradeButtonStatePlugIn>()!);
        partnerView.Verify(v => v!.ChangeTradeButtonStateAsync(TradeButtonState.Checked), Times.Once);
        partnerView.Verify(v => v!.ChangeTradeButtonStateAsync(TradeButtonState.Unchecked), Times.Once);
        Assert.That(trader1.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(trader2.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
    }

    /// <summary>
    /// The partner takes back the confirmation after the trader pressed, but before the trade took both locks:
    /// both confirmations are checked again under the locks, so nothing is moved or saved and the trade stays open.
    /// REBUILD of c0dac18c.
    /// </summary>
    [Test]
    public async ValueTask ConfirmationTakenBackBeforeTheLocksDoesNotFinishTheTradeAsync()
    {
        var trader1 = this.CreateTrader(PlayerState.TradeButtonPressed);
        var trader2 = this.CreateTrader(PlayerState.TradeOpened);
        SetTradePair(trader1, trader2);
        trader1.Money = 1000;
        trader2.Money = 1000;
        trader1.TradingMoney = 100;

        var tradeContext = new Mock<IContext>();
        tradeContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(new ValueTask<bool>(true));
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewTradeContext()).Returns(tradeContext.Object);
        var gameContext = new Mock<IGameContext>();
        gameContext.Setup(c => c.PersistenceContextProvider).Returns(provider.Object);
        gameContext.Setup(c => c.PlugInManager).Returns(new PlugInManager(null, new NullLoggerFactory(), null, null));
        Mock.Get(trader1).Setup(t => t.GameContext).Returns(gameContext.Object);
        Mock.Get(trader2).Setup(t => t.GameContext).Returns(gameContext.Object);

        // trader2 presses last, so its state machine is locked first. While it holds that lock and
        // before trader1's lock is taken, trader1 takes back the confirmation.
        var takenBack = false;
        async ValueTask TakeBackAsync(StateMachine.StateChangeEventArgs args)
        {
            if (args.NextState == PlayerState.EnteredWorld && !takenBack)
            {
                takenBack = true;
                Assert.That(await trader1.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false), Is.True);
            }
        }

        trader2.PlayerState.StateChanges += TakeBackAsync;
        await new TradeButtonAction().TradeButtonChangedAsync(trader2, TradeButtonState.Checked).ConfigureAwait(false);

        Assert.That(takenBack, Is.True, "the confirmation was taken back between the press and the locks");
        tradeContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        Mock.Get(trader1.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(v => v!.TradeFinishedAsync(It.IsAny<TradeResult>()), Times.Never);
        Mock.Get(trader2.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(v => v!.TradeFinishedAsync(It.IsAny<TradeResult>()), Times.Never);
        Assert.That(trader1.Money, Is.EqualTo(1000));
        Assert.That(trader2.Money, Is.EqualTo(1000));
        Assert.That(trader1.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(trader2.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeButtonPressed));
        Assert.That(trader1.TradingPartner, Is.SameAs(trader2));
        Mock.Get(trader1.ViewPlugIns.GetPlugIn<IChangeTradeButtonStatePlugIn>()!).Verify(v => v!.ChangeTradeButtonStateAsync(TradeButtonState.Checked), Times.Once);
    }

    /// <summary>
    /// Quick presses above the limit are dropped by the server, but the client already changed its own button. Then both
    /// buttons are reset, late presses don't confirm, and the trade can be confirmed and finished normally afterwards.
    /// </summary>
    [Test]
    public async ValueTask DroppedConfirmChangesResetBothButtonsAndTheTradeCanStillFinishAsync()
    {
        var now = 1_000L;
        var handler = new TradeButtonHandlerPlugIn(() => now);
        var (trader, partner) = await OpenTradeAsync().ConfigureAwait(false);
        await PressAsync(partner, true).ConfigureAwait(false);
        for (var i = 0; i < 11; i++)
        {
            // The first press would finish the trade with the confirmed partner, so this starts with taking back.
            await PressAsync(trader, i % 2 == 1).ConfigureAwait(false);
            if (i == 0)
            {
                await PressAsync(partner, false).ConfigureAwait(false);
            }
        }

        Assert.That(LastState(trader), Is.EqualTo(TradeButtonState.Red));
        Assert.That(LastState(partner), Is.EqualTo(TradeButtonState.Red));
        Assert.That(trader.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));

        now += 1_000; // the limiter has room again, but this press was sent before the reset arrived
        await PressAsync(trader, true).ConfigureAwait(false);
        Assert.That(trader.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(LastState(partner), Is.EqualTo(TradeButtonState.Red));

        now += 6_000;
        await PressAsync(trader, true).ConfigureAwait(false);
        Assert.That(LastState(partner), Is.EqualTo(TradeButtonState.Checked));
        await PressAsync(partner, true).ConfigureAwait(false);
        Mock.Get(trader.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(v => v!.TradeFinishedAsync(TradeResult.Success), Times.Once);
        Mock.Get(partner.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(v => v!.TradeFinishedAsync(TradeResult.Success), Times.Once);

        ValueTask PressAsync(Player player, bool confirmed) => handler.HandlePacketAsync(player, new byte[] { 0xC1, 4, 0x3C, confirmed ? (byte)1 : (byte)0 });
    }

    /// <summary>
    /// A dropped change takes back the confirmation of the partner, too: they confirmed while the other button showed something else.
    /// </summary>
    [Test]
    public async ValueTask DroppedConfirmChangeTakesBackTheConfirmationOfThePartnerAsync()
    {
        var handler = new TradeButtonHandlerPlugIn(() => 1_000L);
        var (trader, partner) = await OpenTradeAsync().ConfigureAwait(false);
        await handler.HandlePacketAsync(partner, new byte[] { 0xC1, 4, 0x3C, 1 }).ConfigureAwait(false);
        for (var i = 0; i < 8; i++)
        {
            await handler.HandlePacketAsync(trader, new byte[] { 0xC1, 4, 0x3C, 0 }).ConfigureAwait(false);
        }

        Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeButtonPressed));
        await handler.HandlePacketAsync(trader, new byte[] { 0xC1, 4, 0x3C, 1 }).ConfigureAwait(false);
        Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(LastState(partner), Is.EqualTo(TradeButtonState.Red));
        Mock.Get(partner.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(v => v!.TradeFinishedAsync(It.IsAny<TradeResult>()), Times.Never);
    }

    /// <summary>
    /// Button changes, dropped or not, do nothing while the trade request isn't accepted yet.
    /// </summary>
    [Test]
    public async ValueTask ConfirmChangesDoNotOpenARequestedTradeAsync()
    {
        var handler = new TradeButtonHandlerPlugIn(() => 1_000L);
        var context = GameContextTestHelper.CreateGameContext();
        var trader = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var partner = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        await new TradeRequestAction().RequestTradeAsync(trader, partner).ConfigureAwait(false);
        for (var i = 0; i < 12; i++)
        {
            await handler.HandlePacketAsync(trader, new byte[] { 0xC1, 4, 0x3C, (byte)(i % 2) }).ConfigureAwait(false);
        }

        Assert.That(trader.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeRequested));
        Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeRequested));
        Assert.That(Mock.Get(partner.ViewPlugIns.GetPlugIn<IChangeTradeButtonStatePlugIn>()!).Invocations, Is.Empty);
    }

    /// <summary>
    /// Both traders pressing OK at the exact same time through <see cref="Player.HandlePacketExclusiveAsync"/>
    /// must finish the trade without deadlocking on each other's persistence lock across 200 rounds.
    /// </summary>
    [Test]
    public async ValueTask BothTradersPressOkSimultaneouslyThroughHandlePacketExclusiveAsync()
    {
        var checkPacket = new byte[] { 0xC1, 4, 0x3C, 1 };
        for (var round = 0; round < 200; round++)
        {
            var handler = new TradeButtonHandlerPlugIn(() => 1_000L + round);
            var (trader, partner) = await OpenTradeAsync().ConfigureAwait(false);
            using var bothInsideHandle = new Barrier(2);

            var firstTask = Task.Run(() => trader.HandlePacketExclusiveAsync(() =>
            {
                bothInsideHandle.SignalAndWait(TimeSpan.FromSeconds(5));
                return handler.HandlePacketAsync(trader, checkPacket);
            }).AsTask());

            var secondTask = Task.Run(() => partner.HandlePacketExclusiveAsync(() =>
            {
                bothInsideHandle.SignalAndWait(TimeSpan.FromSeconds(5));
                return handler.HandlePacketAsync(partner, checkPacket);
            }).AsTask());

            await Task.WhenAll(firstTask, secondTask).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            Assert.That(await firstTask.ConfigureAwait(false), Is.True);
            Assert.That(await secondTask.ConfigureAwait(false), Is.True);
            Assert.That(trader.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            Mock.Get(trader.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(v => v!.TradeFinishedAsync(TradeResult.Success), Times.Once);
            Mock.Get(partner.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(v => v!.TradeFinishedAsync(TradeResult.Success), Times.Once);
        }
    }

    /// <summary>
    /// When finishing a trade fails (e.g. an offered item is not tradable), cancellation runs while both
    /// persistence locks are held and both players keep their own items and Zen.
    /// </summary>
    [Test]
    public async ValueTask FailedTradeFinishKeepsEachPlayersItemsAndMoneyAsync()
    {
        var handler = new TradeButtonHandlerPlugIn(() => 1_000L);
        var (trader, partner) = await OpenTradeAsync().ConfigureAwait(false);

        var traderItem = new TemporaryItem { Definition = new ItemDefinition { Width = 1, Height = 1, IsTradable = true } };
        var partnerItem = new TemporaryItem { Definition = new ItemDefinition { Width = 1, Height = 1, IsTradable = false } };
        await trader.TemporaryStorage!.AddItemAsync(0, traderItem).ConfigureAwait(false);
        await partner.TemporaryStorage!.AddItemAsync(0, partnerItem).ConfigureAwait(false);
        trader.Money = 4_000;
        trader.TradingMoney = 1_000;
        partner.Money = 6_000;
        partner.TradingMoney = 2_000;

        var checkPacket = new byte[] { 0xC1, 4, 0x3C, 1 };
        Assert.That(await trader.HandlePacketExclusiveAsync(() => handler.HandlePacketAsync(trader, checkPacket)).ConfigureAwait(false), Is.True);
        Assert.That(await partner.HandlePacketExclusiveAsync(() => handler.HandlePacketAsync(partner, checkPacket)).ConfigureAwait(false), Is.True);

        Assert.That(trader.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(trader.Money, Is.EqualTo(5_000));
        Assert.That(trader.TradingMoney, Is.EqualTo(0));
        Assert.That(partner.Money, Is.EqualTo(8_000));
        Assert.That(partner.TradingMoney, Is.EqualTo(0));
        Assert.That(trader.Inventory!.Items, Is.EquivalentTo(new[] { traderItem }));
        Assert.That(partner.Inventory!.Items, Is.EquivalentTo(new[] { partnerItem }));
        Assert.That(trader.TemporaryStorage.Items, Is.Empty);
        Assert.That(partner.TemporaryStorage.Items, Is.Empty);
        Mock.Get(trader.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(v => v!.TradeFinishedAsync(TradeResult.Cancelled), Times.Once);
        Mock.Get(partner.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!).Verify(v => v!.TradeFinishedAsync(TradeResult.Cancelled), Times.Once);
    }

    private static async ValueTask<(Player Trader, Player Partner)> OpenTradeAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var trader = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var partner = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        await new TradeRequestAction().RequestTradeAsync(trader, partner).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        Assert.That(trader.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        return (trader, partner);
    }

    private static TradeButtonState? LastState(Player player)
        => (TradeButtonState?)Mock.Get(player.ViewPlugIns.GetPlugIn<IChangeTradeButtonStatePlugIn>()!).Invocations.LastOrDefault()?.Arguments[0];

    private static void SetTradePair(ITrader requester, ITrader target)
    {
        var session = new TradeSession(requester, target);
        requester.TradeSession = session;
        target.TradeSession = session;
        requester.TradingPartner = target;
        target.TradingPartner = requester;
    }

    private Item GetItem()
    {
        var item = new Mock<Item>();
        item.SetupAllProperties();
        item.Object.Definition = new ItemDefinition { Width = 1, Height = 1 };
        item.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        return item.Object;
    }

    private ITrader CreateTrader(State playerState)
    {
        var trader = new Mock<ITrader>();
        trader.SetupAllProperties();
        trader.Setup(t => t.PlayerState).Returns(new StateMachine(playerState));
        var inventory = new Mock<IInventoryStorage>();
        var itemStorage = new Mock<ItemStorage>();
        itemStorage.Setup(i => i.Items).Returns(new List<Item>());
        inventory.Setup(i => i.ItemStorage).Returns(itemStorage.Object);
        trader.Setup(t => t.Inventory).Returns(inventory.Object);
        trader.Object.BackupInventory = new BackupItemStorage(itemStorage.Object);
        var temporaryStorage = new Mock<IStorage>();
        temporaryStorage.Setup(t => t.Items).Returns(new List<Item>());
        trader.Setup(t => t.TemporaryStorage).Returns(temporaryStorage.Object);
        trader.Setup(t => t.ViewPlugIns).Returns(new MockViewPlugInContainer());
        trader.Setup(t => t.Logger).Returns(NullLogger.Instance);

        var contextMock = new Mock<IPlayerContext>();
        trader.Setup(t => t.PersistenceContext).Returns(contextMock.Object);
        return trader.Object;
    }

    //// TODO: Test fail scenarios
}
