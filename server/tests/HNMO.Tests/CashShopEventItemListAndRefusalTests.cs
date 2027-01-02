// <copyright file="CashShopEventItemListAndRefusalTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.IO.Pipelines;
using System.Net;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameServer;
using HNMO.GameServer.RemoteView;
using HNMO.Network;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Nito.AsyncEx;
using NUnit.Framework;

/// <summary>
/// Unit tests for N133: CashShopEventItemListRequest (0xD2 0x13) reply and non-silent buy/gift refusals.
/// </summary>
[TestFixture]
public sealed class CashShopEventItemListAndRefusalTests
{
    [Test]
    public async ValueTask EventItemListRequest_RepliesWithZeroCountPacketAsync()
    {
        var output = new MemoryStream();
        var writer = PipeWriter.Create(output, new StreamPipeWriterOptions(leaveOpen: true));
        var connection = new Mock<IConnection>();
        connection.SetupGet(c => c.Connected).Returns(true);
        connection.SetupGet(c => c.Output).Returns(writer);
        connection.SetupGet(c => c.OutputLock).Returns(new AsyncLock());
        connection.SetupGet(c => c.LocalEndPoint).Returns(new IPEndPoint(IPAddress.Loopback, 45901));
        connection.SetupGet(c => c.EndPoint).Returns(new IPEndPoint(IPAddress.Loopback, 50000));

        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var gameContext = new Mock<IGameServerContext>();
        gameContext.Setup(c => c.PersistenceContextProvider).Returns(new Mock<IPersistenceContextProvider>().Object);
        gameContext.Setup(c => c.Configuration).Returns(new GameConfiguration());
        gameContext.Setup(c => c.PlugInManager).Returns(manager);
        gameContext.Setup(c => c.FeaturePlugIns).Returns(new FeaturePlugInContainer(manager));
        gameContext.Setup(c => c.LoggerFactory).Returns(NullLoggerFactory.Instance);

        var player = new RemotePlayer(gameContext.Object, connection.Object, new ClientVersion(6, 3, ClientLanguage.English));

        var handlerType = typeof(HNMO.GameServer.MessageHandler.CashShop.CashShopGroupHandlerPlugIn).Assembly
            .GetType("HNMO.GameServer.MessageHandler.CashShop.CashShopEventItemListRequestHandlerPlugIn", throwOnError: true)!;
        var handler = (HNMO.GameServer.MessageHandler.ISubPacketHandlerPlugIn)Activator.CreateInstance(handlerType)!;

        Assert.That(handler.Key, Is.EqualTo(CashShopEventItemListRequest.SubCode));

        var request = new byte[CashShopEventItemListRequest.Length];
        request[0] = 0xC1;
        request[1] = (byte)request.Length;
        request[2] = 0xD2;
        request[3] = CashShopEventItemListRequest.SubCode;

        await handler.HandlePacketAsync(player, request).ConfigureAwait(false);
        await writer.FlushAsync().ConfigureAwait(false);

        var bytes = output.ToArray();
        Assert.That(bytes, Is.EqualTo(new byte[] { 0xC1, 0x06, 0xD2, 0x13, 0x00, 0x00 }));
    }

    [Test]
    public async ValueTask BuyUnknownPackage_ReturnsPackageNotFoundNeverSilenceAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.CashShopConfiguration = new HNMO.Persistence.BasicModel.CashShopConfiguration();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        player.IsCashShopOpen = true;

        var viewMock = Mock.Get(player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>()!);
        var actions = new CashShopActions();
        await actions.BuyAsync(player, packageSequence: 999999, priceSequence: 0, CashShopCoinType.WCoinC).ConfigureAwait(false);

        viewMock.Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.PackageNotFound), Times.Once);
    }

    [Test]
    public async ValueTask BuyWhenShopClosed_ReturnsNotForSaleNeverSilenceAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.CashShopConfiguration = new CashShopConfiguration();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.IsCashShopOpen = false;

        var viewMock = Mock.Get(player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>()!);
        var actions = new CashShopActions();
        await actions.BuyAsync(player, packageSequence: 1, priceSequence: 0, CashShopCoinType.WCoinC).ConfigureAwait(false);

        viewMock.Verify(v => v.ShowBuyResultAsync(CashShopBuyResult.NotForSale), Times.Once);
    }

    [Test]
    public async ValueTask GiftWhenShopClosed_ReturnsNotForSaleNeverSilenceAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.CashShopConfiguration = new CashShopConfiguration();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.IsCashShopOpen = false;

        var viewMock = Mock.Get(player.ViewPlugIns.GetPlugIn<ICashShopViewPlugIn>()!);
        var actions = new CashShopActions();
        await actions.GiftAsync(player, packageSequence: 1, priceSequence: 0, CashShopCoinType.WCoinC, "TargetName", "hi").ConfigureAwait(false);

        viewMock.Verify(v => v.ShowGiftResultAsync(CashShopGiftResult.NotForSale), Times.Once);
    }
}
