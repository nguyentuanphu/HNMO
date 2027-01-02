// <copyright file="TradeShutdownSafetyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Views.Trade;
using HNMO.Interfaces;
using HNMO.Persistence;
using Moq;

/// <summary>
/// Tests that graceful shutdown/cancellation during a trade commit never duplicates or loses items/Zen (N33).
/// </summary>
[TestFixture]
public class TradeShutdownSafetyTests
{
    private TimeSpan _originalTimeout;

    /// <summary>Saves the default commit wait timeout.</summary>
    [SetUp]
    public void SetUp()
    {
        this._originalTimeout = TradeSession.DefaultCommitWaitTimeout;
    }

    /// <summary>Restores the default commit wait timeout.</summary>
    [TearDown]
    public void TearDown()
    {
        TradeSession.DefaultCommitWaitTimeout = this._originalTimeout;
    }

    /// <summary>
    /// While a trade commit is in flight, TryClose is refused, CancelTradeAsync waits for commit completion
    /// instead of returning offers, and CompleteCommit releases waiters permanently.
    /// </summary>
    [Test]
    public async Task CommitPhaseBlocksConcurrentCloseAndCancelUntilCompleteAsync()
    {
        var traderA = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var traderB = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var session = new TradeSession(traderA, traderB);
        traderA.TradeSession = session;
        traderB.TradeSession = session;
        traderA.TradingPartner = traderB;
        traderB.TradingPartner = traderA;
        traderA.TradingMoney = 500;
        traderA.Money = 1000;

        Assert.That(session.TryBeginAccept(traderB), Is.True);
        Assert.That(session.TryBeginCommit(), Is.True);
        Assert.That(session.TryBeginCommit(), Is.False);
        Assert.That(session.IsCommitting, Is.True);

        // Concurrent close must be refused while committing.
        Assert.That(session.TryClose(), Is.False);
        Assert.That(session.IsClosed, Is.False);

        // Concurrent cancel must wait for the commit phase instead of returning offered money.
        var cancelTask = new TradeCancelAction().CancelTradeAsync(traderA).AsTask();
        Assert.That(cancelTask.IsCompleted, Is.False);
        Assert.That(traderA.TradingMoney, Is.EqualTo(500));
        Assert.That(traderA.Money, Is.EqualTo(1000));

        // Reset both traders first, then complete commit so waiters only observe reset state.
        traderA.TradeSession = null;
        traderB.TradeSession = null;
        session.CompleteCommit();
        await cancelTask.ConfigureAwait(false);
        Assert.That(session.IsClosed, Is.True);
        Assert.That(session.IsCommitting, Is.False);
        Assert.That(traderA.TradeSession, Is.Null);
        Assert.That(traderB.TradeSession, Is.Null);
        Assert.That(traderA.TradingMoney, Is.EqualTo(500));
        Assert.That(traderA.Money, Is.EqualTo(1000));
    }

    /// <summary>
    /// When waiting for an in-flight commit times out during shutdown, SaveProgressBeforeRestartAsync disables saves
    /// and disconnects the player without returning offers or saving half-committed state.
    /// </summary>
    [Test]
    public async Task ShutdownTimeoutDisconnectsWithoutSavingOrReturningOffersAsync()
    {
        TradeSession.DefaultCommitWaitTimeout = TimeSpan.FromMilliseconds(40);
        var traderA = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var traderB = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var session = new TradeSession(traderA, traderB);
        traderA.TradeSession = session;
        traderB.TradeSession = session;
        traderA.TradingPartner = traderB;
        traderB.TradingPartner = traderA;
        traderA.TradingMoney = 500;
        traderA.Money = 1000;

        Assert.That(session.TryBeginAccept(traderB), Is.True);
        Assert.That(session.TryBeginCommit(), Is.True);

        var saved = await traderA.SaveProgressBeforeRestartAsync().ConfigureAwait(false);
        Assert.That(saved, Is.False);
        Assert.That(traderA.SavesDisabled, Is.True);

        // Unblock background disconnect task and wait for it to finish before asserting final state.
        session.CompleteCommit();
        if (traderA.DisconnectWithoutSaveTask is { } disconnectTask)
        {
            await disconnectTask.ConfigureAwait(false);
        }

        Assert.That(traderA.PlayerState.CurrentState, Is.EqualTo(PlayerState.Disconnected));
        Assert.That(traderA.Money, Is.EqualTo(1000));
        Assert.That(traderA.TradingMoney, Is.EqualTo(0).Or.EqualTo(500));
    }

    /// <summary>
    /// When saving fails halfway through TradeButtonAction, items and Zen are preserved with exact counts
    /// and the committing state is released.
    /// </summary>
    [Test]
    public async Task SaveFailureHalfwayKeepsExactItemAndZenCountsAndClearsCommitAsync()
    {
        var traderA = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var traderB = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var tradeContextMock = new Mock<IContext>();
        tradeContextMock.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var providerMock = new Mock<IPersistenceContextProvider>();
        providerMock.Setup(p => p.CreateNewTradeContext()).Returns(tradeContextMock.Object);
        var gameContextMock = new Mock<IGameContext>();
        gameContextMock.SetupGet(c => c.PersistenceContextProvider).Returns(providerMock.Object);
        gameContextMock.SetupGet(c => c.Configuration).Returns(traderA.GameContext.Configuration);
        gameContextMock.SetupGet(c => c.PlugInManager).Returns(traderA.GameContext.PlugInManager);

        var itemA = new Item { ItemSlot = 12, Definition = new HNMO.DataModel.Configuration.Items.ItemDefinition { Width = 1, Height = 1, IsTradable = true } };
        await traderA.Inventory!.AddItemAsync(itemA).ConfigureAwait(false);
        traderA.Money = 1000;
        traderB.Money = 2000;
        await traderA.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await traderB.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

        var session = new TradeSession(traderA, traderB);
        var traderMockA = new Mock<ITrader>();
        var traderMockB = new Mock<ITrader>();
        var stateA = new StateMachine(PlayerState.TradeOpened);
        var stateB = new StateMachine(PlayerState.TradeOpened);
        var invA = new Mock<IInventoryStorage>();
        var invB = new Mock<IInventoryStorage>();
        var tmpA = new Mock<IStorage>();
        var tmpB = new Mock<IStorage>();
        var ctxA = new Mock<IPlayerContext>();
        var ctxB = new Mock<IPlayerContext>();
        var itemsA = new List<Item> { itemA };
        var itemsB = new List<Item>();
        var moneyA = 700;
        var moneyB = 2000;
        var tradeMoneyA = 300;
        var tradeMoneyB = 0;

        tmpA.SetupGet(s => s.Items).Returns(itemsA);
        tmpB.SetupGet(s => s.Items).Returns(itemsB);
        invA.Setup(i => i.TryTakeAllAsync(It.IsAny<IStorage>())).ReturnsAsync(true);
        invB.Setup(i => i.TryTakeAllAsync(It.IsAny<IStorage>())).ReturnsAsync(true);
        invB.Setup(i => i.RemoveItemAsync(It.IsAny<Item>())).Returns(ValueTask.CompletedTask);
        invA.SetupGet(i => i.ItemStorage).Returns(new ItemStorage());
        invB.SetupGet(i => i.ItemStorage).Returns(new ItemStorage());

        traderMockA.SetupProperty(t => t.TradeSession, session);
        traderMockB.SetupProperty(t => t.TradeSession, session);
        traderMockA.SetupProperty(t => t.TradingPartner, traderMockB.Object);
        traderMockB.SetupProperty(t => t.TradingPartner, traderMockA.Object);
        traderMockA.SetupGet(t => t.PlayerState).Returns(stateA);
        traderMockB.SetupGet(t => t.PlayerState).Returns(stateB);
        traderMockA.SetupGet(t => t.Inventory).Returns(invA.Object);
        traderMockB.SetupGet(t => t.Inventory).Returns(invB.Object);
        traderMockA.SetupGet(t => t.TemporaryStorage).Returns(tmpA.Object);
        traderMockB.SetupGet(t => t.TemporaryStorage).Returns(tmpB.Object);
        traderMockA.SetupGet(t => t.PersistenceContext).Returns(ctxA.Object);
        traderMockB.SetupGet(t => t.PersistenceContext).Returns(ctxB.Object);
        traderMockA.SetupGet(t => t.GameContext).Returns(gameContextMock.Object);
        traderMockB.SetupGet(t => t.GameContext).Returns(gameContextMock.Object);
        traderMockA.SetupGet(t => t.Logger).Returns(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        traderMockB.SetupGet(t => t.Logger).Returns(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        traderMockA.SetupGet(t => t.ViewPlugIns).Returns(Mock.Of<HNMO.PlugIns.ICustomPlugInContainer<HNMO.GameLogic.Views.IViewPlugIn>>());
        traderMockB.SetupGet(t => t.ViewPlugIns).Returns(Mock.Of<HNMO.PlugIns.ICustomPlugInContainer<HNMO.GameLogic.Views.IViewPlugIn>>());
        traderMockA.SetupGet(t => t.Money).Returns(() => moneyA);
        traderMockA.SetupSet(t => t.Money = It.IsAny<int>()).Callback<int>(v => moneyA = v);
        traderMockB.SetupGet(t => t.Money).Returns(() => moneyB);
        traderMockB.SetupSet(t => t.Money = It.IsAny<int>()).Callback<int>(v => moneyB = v);
        traderMockA.SetupGet(t => t.TradingMoney).Returns(() => tradeMoneyA);
        traderMockA.SetupSet(t => t.TradingMoney = It.IsAny<int>()).Callback<int>(v => tradeMoneyA = v);
        traderMockB.SetupGet(t => t.TradingMoney).Returns(() => tradeMoneyB);
        traderMockB.SetupSet(t => t.TradingMoney = It.IsAny<int>()).Callback<int>(v => tradeMoneyB = v);

        var button = new TradeButtonAction();
        await button.TradeButtonChangedAsync(traderMockA.Object, TradeButtonState.Checked).ConfigureAwait(false);
        await button.TradeButtonChangedAsync(traderMockB.Object, TradeButtonState.Checked).ConfigureAwait(false);

        Assert.That(session.IsCommitting, Is.False);
        Assert.That(session.IsClosed, Is.True);
        Assert.That(moneyA, Is.EqualTo(1000));
        Assert.That(moneyB, Is.EqualTo(2000));
        Assert.That(itemsA, Has.Count.EqualTo(1));
        Assert.That(itemsB, Is.Empty);
    }

    /// <summary>
    /// Even when GiveBackItemsAsync throws during rollback, AbortCommit still runs and clears IsCommitting.
    /// </summary>
    [Test]
    public async Task GiveBackThrowsStillClearsCommitStateAsync()
    {
        var itemA = new Item { ItemSlot = 12, Definition = new HNMO.DataModel.Configuration.Items.ItemDefinition { Width = 1, Height = 1, IsTradable = true } };
        var tradeContextMock = new Mock<IContext>();
        tradeContextMock.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var providerMock = new Mock<IPersistenceContextProvider>();
        providerMock.Setup(p => p.CreateNewTradeContext()).Returns(tradeContextMock.Object);
        var gameContextMock = new Mock<IGameContext>();
        gameContextMock.SetupGet(c => c.PersistenceContextProvider).Returns(providerMock.Object);
        gameContextMock.SetupGet(c => c.PlugInManager).Returns(new HNMO.PlugIns.PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null));

        var session = new TradeSession(Mock.Of<ITrader>(), Mock.Of<ITrader>());
        var traderMockA = new Mock<ITrader>();
        var traderMockB = new Mock<ITrader>();
        var stateA = new StateMachine(PlayerState.TradeOpened);
        var stateB = new StateMachine(PlayerState.TradeOpened);
        var invA = new Mock<IInventoryStorage>();
        var invB = new Mock<IInventoryStorage>();
        var tmpA = new Mock<IStorage>();
        var tmpB = new Mock<IStorage>();
        tmpA.SetupGet(s => s.Items).Returns(new List<Item> { itemA });
        tmpB.SetupGet(s => s.Items).Returns(new List<Item>());
        invA.Setup(i => i.TryTakeAllAsync(It.IsAny<IStorage>())).ReturnsAsync(true);
        invB.Setup(i => i.TryTakeAllAsync(It.IsAny<IStorage>())).ReturnsAsync(true);
        invB.Setup(i => i.RemoveItemAsync(It.IsAny<Item>())).ThrowsAsync(new InvalidOperationException("simulated give-back failure"));

        traderMockA.SetupProperty(t => t.TradeSession, session);
        traderMockB.SetupProperty(t => t.TradeSession, session);
        traderMockA.SetupProperty(t => t.TradingPartner, traderMockB.Object);
        traderMockB.SetupProperty(t => t.TradingPartner, traderMockA.Object);
        traderMockA.SetupGet(t => t.PlayerState).Returns(stateA);
        traderMockB.SetupGet(t => t.PlayerState).Returns(stateB);
        traderMockA.SetupGet(t => t.Inventory).Returns(invA.Object);
        traderMockB.SetupGet(t => t.Inventory).Returns(invB.Object);
        traderMockA.SetupGet(t => t.TemporaryStorage).Returns(tmpA.Object);
        traderMockB.SetupGet(t => t.TemporaryStorage).Returns(tmpB.Object);
        traderMockA.SetupGet(t => t.PersistenceContext).Returns(Mock.Of<IPlayerContext>());
        traderMockB.SetupGet(t => t.PersistenceContext).Returns(Mock.Of<IPlayerContext>());
        traderMockA.SetupGet(t => t.GameContext).Returns(gameContextMock.Object);
        traderMockB.SetupGet(t => t.GameContext).Returns(gameContextMock.Object);
        traderMockA.SetupGet(t => t.Logger).Returns(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        traderMockB.SetupGet(t => t.Logger).Returns(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        traderMockA.SetupGet(t => t.ViewPlugIns).Returns(Mock.Of<HNMO.PlugIns.ICustomPlugInContainer<HNMO.GameLogic.Views.IViewPlugIn>>());
        traderMockB.SetupGet(t => t.ViewPlugIns).Returns(Mock.Of<HNMO.PlugIns.ICustomPlugInContainer<HNMO.GameLogic.Views.IViewPlugIn>>());

        var button = new TradeButtonAction();
        await button.TradeButtonChangedAsync(traderMockA.Object, TradeButtonState.Checked).ConfigureAwait(false);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await button.TradeButtonChangedAsync(traderMockB.Object, TradeButtonState.Checked).ConfigureAwait(false));
        Assert.That(session.IsCommitting, Is.False);
    }

    /// <summary>
    /// After a pre-commit failure releases the commit phase via AbortCommit, normal cancellation succeeds.
    /// </summary>
    [Test]
    public async Task AbortCommitAllowsNormalCancellationAsync()
    {
        var traderA = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var traderB = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var session = new TradeSession(traderA, traderB);
        traderA.TradeSession = session;
        traderB.TradeSession = session;
        traderA.TradingPartner = traderB;
        traderB.TradingPartner = traderA;

        Assert.That(session.TryBeginAccept(traderB), Is.True);
        Assert.That(session.TryBeginCommit(), Is.True);
        session.AbortCommit();

        Assert.That(session.IsCommitting, Is.False);
        Assert.That(session.TryClose(), Is.True);
        Assert.That(session.IsClosed, Is.True);
    }

    /// <summary>
    /// If shutdown closes the session before commit begins, TryBeginCommit returns false.
    /// </summary>
    [Test]
    public async Task ClosedSessionRefusesCommitAsync()
    {
        var traderA = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var traderB = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var session = new TradeSession(traderA, traderB);
        traderA.TradeSession = session;
        traderB.TradeSession = session;

        Assert.That(session.TryBeginAccept(traderB), Is.True);
        Assert.That(session.TryClose(), Is.True);
        Assert.That(session.TryBeginCommit(), Is.False);
        Assert.That(session.IsClosed, Is.True);
    }
}
