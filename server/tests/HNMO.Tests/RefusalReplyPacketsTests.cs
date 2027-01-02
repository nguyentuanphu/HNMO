// <copyright file="RefusalReplyPacketsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameLogic.Views.Trade;
using Moq;

/// <summary>
/// Verifies that the 5 previously silent refusal paths send their standard client answer packet
/// so web/desktop double-send guards clear immediately.
/// </summary>
[TestFixture]
public class RefusalReplyPacketsTests
{
    /// <summary>ItemRepair refusal (empty slot) sends unchanged money via IUpdateMoneyPlugIn.</summary>
    [Test]
    public async ValueTask ItemRepair_Refusal_SendsUnchangedMoneyAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await new ItemRepairAction().RepairItemAsync(player, 20).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateMoneyPlugIn>()!)
            .Verify(p => p.UpdateMoneyAsync(), Times.Once);
    }

    /// <summary>TradeRequest refusal (self-trade) sends declined answer via IShowTradeRequestAnswerPlugIn.</summary>
    [Test]
    public async ValueTask TradeRequest_Refusal_SendsDeclinedAnswerAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var ok = await new TradeRequestAction().RequestTradeAsync(player, player).ConfigureAwait(false);

        Assert.That(ok, Is.False);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(p => p.ShowTradeRequestAnswerAsync(false), Times.Once);
    }

    /// <summary>SetTradeMoney refusal (trade not open / insufficient money) sends C1 04 3A 00 via RequestedTradeMoneyRefusedAsync.</summary>
    [Test]
    public async ValueTask SetTradeMoney_Refusal_SendsMoneySetResponseAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(player, 1000).ConfigureAwait(false);

        var mock = Mock.Get(player.ViewPlugIns.GetPlugIn<IRequestedTradeMoneyHasBeenSetPlugIn>()!);
        mock.Verify(p => p.RequestedTradeMoneyRefusedAsync(), Times.Once);
        mock.Verify(p => p.RequestedTradeMoneyHasBeenSetAsync(), Times.Never);
    }

    /// <summary>Verifies the exact wire bytes written by RequestedTradeMoneyHasBeenSetPlugIn.WriteRefusedPacket are C1 04 3A 00.</summary>
    [Test]
    public void SetTradeMoney_RefusedPacketBytes_AreC1043A00()
    {
        var buffer = new byte[4];
        buffer[3] = 0x01; // seed with success byte to prove it is overwritten with 0x00
        HNMO.GameServer.RemoteView.Trade.RequestedTradeMoneyHasBeenSetPlugIn.WriteRefusedPacket(buffer);

        Assert.That(buffer, Is.EqualTo(new byte[] { 0xC1, 0x04, 0x3A, 0x00 }));
    }

    /// <summary>TradeCancel when no trade session exists sends TradeFinished(Cancelled).</summary>
    [Test]
    public async ValueTask TradeCancel_WithoutSession_SendsTradeCancelledAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<ITradeFinishedPlugIn>()!)
            .Verify(p => p.TradeFinishedAsync(TradeResult.Cancelled), Times.Once);
    }

    /// <summary>PlayerShopItemListRequest refusal (store closed) calls ShowShopItemListFailedAsync.</summary>
    [Test]
    public async ValueTask PlayerShopItemListRequest_StoreClosed_SendsFailedResponseAsync()
    {
        var viewer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var owner = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await new StoreItemListRequestAction().RequestStoreItemListAsync(viewer, owner).ConfigureAwait(false);

        Mock.Get(viewer.ViewPlugIns.GetPlugIn<IShowShopItemListPlugIn>()!)
            .Verify(p => p.ShowShopItemListFailedAsync(owner), Times.Once);
    }
}
