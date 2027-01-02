// <copyright file="TradeShutdownSafetyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.Interfaces;

/// <summary>
/// Tests that graceful shutdown/cancellation during a trade commit never duplicates or loses items/Zen (N33).
/// </summary>
[TestFixture]
public class TradeShutdownSafetyTests
{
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
        Assert.That(session.IsCommitting, Is.True);

        // Concurrent close must be refused while committing.
        Assert.That(session.TryClose(), Is.False);
        Assert.That(session.IsClosed, Is.False);

        // Concurrent cancel must wait for the commit phase instead of returning offered money.
        var cancelTask = new TradeCancelAction().CancelTradeAsync(traderA).AsTask();
        Assert.That(cancelTask.IsCompleted, Is.False);
        Assert.That(traderA.TradingMoney, Is.EqualTo(500));
        Assert.That(traderA.Money, Is.EqualTo(1000));

        // Completing the commit closes the session and releases the waiting cancel without touching money.
        session.CompleteCommit();
        await cancelTask.ConfigureAwait(false);
        Assert.That(session.IsClosed, Is.True);
        Assert.That(session.IsCommitting, Is.False);
        Assert.That(traderA.TradingMoney, Is.EqualTo(500));
        Assert.That(traderA.Money, Is.EqualTo(1000));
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
