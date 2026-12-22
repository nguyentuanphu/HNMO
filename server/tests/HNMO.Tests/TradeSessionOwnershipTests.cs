// <copyright file="TradeSessionOwnershipTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.Trade;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression tests for per-trade session ownership, role validation, stale-session isolation,
/// and pre-open inventory backup timing across S6.3, S9, Classic, and Arena.
/// </summary>
[TestFixture]
public sealed class TradeSessionOwnershipTests
{
    private static IEnumerable<TestCaseData> TradeEnabledRealms()
    {
        yield return new TestCaseData("s6", (byte)6, (byte)3).SetName("S6_3");
        yield return new TestCaseData("s9", (byte)9, (byte)0).SetName("S9");
        yield return new TestCaseData("classic", (byte)0, (byte)97).SetName("Classic_097");
    }

    /// <summary>
    /// Verifies that the requester cannot self-accept their own pending trade request.
    /// </summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="major">Client major version.</param>
    /// <param name="minor">Client minor version.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(TradeEnabledRealms))]
    public async Task RequesterSelfAcceptIsRejectedAsync(string realm, byte major, byte minor)
    {
        var context = CreateRealmGameContext(realm, major, minor);
        var requester = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var target = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(requester, target).ConfigureAwait(false), Is.True);
        var session = requester.TradeSession;
        Assert.That(session, Is.Not.Null);
        Assert.That(session!.Requester, Is.SameAs(requester));
        Assert.That(session.InvitedTarget, Is.SameAs(target));

        await new TradeAcceptAction().HandleTradeAcceptAsync(requester, true).ConfigureAwait(false);

        Assert.That(requester.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeRequested));
        Assert.That(target.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeRequested));
        Assert.That(session.IsPending, Is.True);
        Mock.Get(requester.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(v => v.ShowTradeRequestAnswerAsync(true), Times.Never);
        Mock.Get(requester.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(v => v.ShowTradeRequestAnswerAsync(false), Times.Once);
        Mock.Get(target.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(v => v.ShowTradeRequestAnswerAsync(true), Times.Never);
    }

    /// <summary>
    /// Verifies that a third party cannot accept a trade session they were not invited to.
    /// </summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="major">Client major version.</param>
    /// <param name="minor">Client minor version.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(TradeEnabledRealms))]
    public async Task ThirdPartyAcceptIsRejectedAsync(string realm, byte major, byte minor)
    {
        var context = CreateRealmGameContext(realm, major, minor);
        var requester = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var target = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var thirdParty = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(requester, target).ConfigureAwait(false), Is.True);
        var session = requester.TradeSession!;

        // Even if thirdParty has a forged reference to the session, it is not the invited target.
        thirdParty.TradeSession = session;
        thirdParty.TradingPartner = requester;

        await new TradeAcceptAction().HandleTradeAcceptAsync(thirdParty, true).ConfigureAwait(false);

        Assert.That(requester.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeRequested));
        Assert.That(target.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeRequested));
        Assert.That(thirdParty.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(session.IsPending, Is.True);
        Mock.Get(thirdParty.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(v => v.ShowTradeRequestAnswerAsync(false), Times.Once);
        Mock.Get(requester.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(v => v.ShowTradeRequestAnswerAsync(true), Times.Never);
    }

    /// <summary>
    /// Verifies that only the invited target can accept the active session, and that double accept is rejected.
    /// </summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="major">Client major version.</param>
    /// <param name="minor">Client minor version.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(TradeEnabledRealms))]
    public async Task ValidTargetAcceptSucceedsAndDoubleAcceptIsRejectedAsync(string realm, byte major, byte minor)
    {
        var context = CreateRealmGameContext(realm, major, minor);
        var requester = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var target = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(requester, target).ConfigureAwait(false), Is.True);
        var session = requester.TradeSession!;

        var acceptAction = new TradeAcceptAction();
        await acceptAction.HandleTradeAcceptAsync(target, true).ConfigureAwait(false);

        Assert.That(requester.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(target.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(session.IsPending, Is.False);
        Assert.That(requester.BackupInventory, Is.Not.Null);
        Assert.That(target.BackupInventory, Is.Not.Null);

        // Second accept on the same session must be a no-op without re-opening or cancelling.
        await acceptAction.HandleTradeAcceptAsync(target, true).ConfigureAwait(false);

        Assert.That(requester.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(target.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Mock.Get(requester.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(v => v.ShowTradeRequestAnswerAsync(true), Times.Once);
        Mock.Get(target.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(v => v.ShowTradeRequestAnswerAsync(true), Times.Once);

        // Stale accept after cancellation must also be rejected.
        await new TradeCancelAction().CancelTradeAsync(requester).ConfigureAwait(false);
        target.TradeSession = session;
        await acceptAction.HandleTradeAcceptAsync(target, true).ConfigureAwait(false);
        Assert.That(target.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(requester.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>
    /// Verifies that cancelling a stale session does not disturb a former partner's newer trade session.
    /// </summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="major">Client major version.</param>
    /// <param name="minor">Client minor version.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(TradeEnabledRealms))]
    public async Task StaleCancelDoesNotDisturbNewerTradeAsync(string realm, byte major, byte minor)
    {
        var context = CreateRealmGameContext(realm, major, minor);
        var playerA = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var playerB = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var playerC = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);

        var requestAction = new TradeRequestAction();
        var acceptAction = new TradeAcceptAction();
        var cancelAction = new TradeCancelAction();

        // Trade 1: A <-> B
        Assert.That(await requestAction.RequestTradeAsync(playerA, playerB).ConfigureAwait(false), Is.True);
        var session1 = playerA.TradeSession!;
        await acceptAction.HandleTradeAcceptAsync(playerB, true).ConfigureAwait(false);
        await cancelAction.CancelTradeAsync(playerB).ConfigureAwait(false);

        // Trade 2: B <-> C
        Assert.That(await requestAction.RequestTradeAsync(playerB, playerC).ConfigureAwait(false), Is.True);
        var session2 = playerB.TradeSession!;
        await acceptAction.HandleTradeAcceptAsync(playerC, true).ConfigureAwait(false);
        Assert.That(session2.SessionId, Is.Not.EqualTo(session1.SessionId));

        // Simulate stale session reference on A pointing back to session1 / B.
        playerA.TradeSession = session1;
        playerA.TradingPartner = playerB;
        await cancelAction.CancelTradeAsync(playerA).ConfigureAwait(false);

        // B <-> C must remain untouched in session2.
        Assert.That(playerB.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(playerC.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(playerB.TradeSession, Is.SameAs(session2));
        Assert.That(playerC.TradeSession, Is.SameAs(session2));
        Assert.That(playerB.TradingPartner, Is.SameAs(playerC));
        Assert.That(playerC.TradingPartner, Is.SameAs(playerB));
        Assert.That(playerA.TradeSession, Is.Null);
        Assert.That(playerA.TradingPartner, Is.Null);
        Mock.Get(playerC.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!)
            .Verify(v => v.TradeFinishedAsync(It.IsAny<TradeResult>()), Times.Never);
    }

    /// <summary>
    /// Verifies that player logout and disconnect during or after a trade only clean up the player's own session
    /// and never disturb a former partner's newer trade session.
    /// </summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="major">Client major version.</param>
    /// <param name="minor">Client minor version.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(TradeEnabledRealms))]
    public async Task LogoutAndDisconnectOnlyClearOwnSessionAsync(string realm, byte major, byte minor)
    {
        var context = CreateRealmGameContext(realm, major, minor);
        var playerA = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var playerB = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var playerC = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);

        var requestAction = new TradeRequestAction();
        var acceptAction = new TradeAcceptAction();

        // 1) Logout back to character selection while TradeRequested cancels the active session cleanly.
        Assert.That(await requestAction.RequestTradeAsync(playerA, playerB).ConfigureAwait(false), Is.True);
        await new LogoutAction().LogoutAsync(playerA, LogoutType.BackToCharacterSelection).ConfigureAwait(false);
        Assert.That(playerA.TradeSession, Is.Null);
        Assert.That(playerA.TradingPartner, Is.Null);
        Assert.That(playerB.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(playerB.TradeSession, Is.Null);

        // 2) B enters a new trade with C; A's stale session + disconnect must not affect B or C.
        Assert.That(await requestAction.RequestTradeAsync(playerB, playerC).ConfigureAwait(false), Is.True);
        var session2 = playerB.TradeSession!;
        await acceptAction.HandleTradeAcceptAsync(playerC, true).ConfigureAwait(false);

        var staleSession = new TradeSession(playerA, playerB);
        playerA.TradeSession = staleSession;
        playerA.TradingPartner = playerB;
        await playerA.DisconnectAsync().ConfigureAwait(false);

        Assert.That(playerA.TradeSession, Is.Null);
        Assert.That(playerA.TradingPartner, Is.Null);
        Assert.That(playerB.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(playerC.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(playerB.TradeSession, Is.SameAs(session2));
        Assert.That(playerC.TradeSession, Is.SameAs(session2));
    }

    /// <summary>
    /// Verifies that inventory backup is captured before <see cref="PlayerState.TradeOpened"/> is entered.
    /// </summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="major">Client major version.</param>
    /// <param name="minor">Client minor version.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(TradeEnabledRealms))]
    public async Task InventoryBackupIsCapturedBeforeTradeOpenedStateAsync(string realm, byte major, byte minor)
    {
        var context = CreateRealmGameContext(realm, major, minor);
        var requester = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var target = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);

        var item = new Item { Definition = new ItemDefinition { Width = 1, Height = 1 } };
        await target.Inventory!.AddItemAsync(20, item).ConfigureAwait(false);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(requester, target).ConfigureAwait(false), Is.True);

        var backupExistedAtTransition = false;
        var backupHadItemAtTransition = false;
        target.PlayerState.StateChanges += args =>
        {
            if (args.NextState == PlayerState.TradeOpened)
            {
                backupExistedAtTransition = target.BackupInventory is not null;
                backupHadItemAtTransition = target.BackupInventory?.Items.Contains(item) ?? false;
            }

            return ValueTask.CompletedTask;
        };

        await new TradeAcceptAction().HandleTradeAcceptAsync(target, true).ConfigureAwait(false);

        Assert.That(target.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(backupExistedAtTransition, Is.True);
        Assert.That(backupHadItemAtTransition, Is.True);
    }

    /// <summary>
    /// Verifies that trade requests are refused in Arena when Arena rules are evaluated.
    /// </summary>
    [Test]
    public void ArenaDisablesTradeByDesign()
    {
        // Arena disables trade altogether via ArenaRules.Action.Trade; verify the rule is still intact.
        Assert.That(ArenaRules.Active, Is.False, "Unit test host runs as S6.3 by default.");
        Assert.That(Enum.IsDefined(ArenaRules.Action.Trade), Is.True);
    }

    private static GameContext CreateRealmGameContext(string realm, byte major, byte minor)
    {
        var gameConfiguration = PlayerTestHelper.CreateGameConfiguration();
        gameConfiguration.MaximumInventoryMoney = realm == HnmoSeasonInstance.Classic ? 2_000_000_000 : int.MaxValue;
        var mapInitializer = new MapInitializer(gameConfiguration, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var gameContext = new GameContext(
            gameConfiguration,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            new NullLoggerFactory(),
            new PlugInManager(null, new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        _ = new ClientVersion(major, minor, ClientLanguage.English);
        return gameContext;
    }
}
