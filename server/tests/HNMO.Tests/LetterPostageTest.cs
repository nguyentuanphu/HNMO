// <copyright file="LetterPostageTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.Views.Messenger;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// The postage of a letter is paid exactly when the letter is saved.
/// </summary>
[TestFixture]
public class LetterPostageTest
{
    private const int Postage = 1_000;

    /// <summary>A saved letter costs the postage; a letter which isn't saved costs nothing and isn't reported as sent.</summary>
    /// <param name="isSaved">Whether the letter is saved.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ThePostageIsOnlyPaidForASavedLetterAsync(bool isSaved)
    {
        var playerContext = CreateLetterContext();
        var player = await CreatePlayerAsync(playerContext).ConfigureAwait(false);
        player.Money = 5_000;
        var moneyWhileSaving = -1;
        playerContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => moneyWhileSaving = player.Money)
            .ReturnsAsync(isSaved);

        await new LetterSendAction().SendLetterAsync(player, "Receiver", "Hello", "Hi", 0, 0, 7).ConfigureAwait(false);

        Assert.That(moneyWhileSaving, Is.EqualTo(5_000 - Postage), "the postage is taken before the letter is saved");
        Assert.That(player.Money, Is.EqualTo(isSaved ? 5_000 - Postage : 5_000));
        VerifyResult(player, isSaved ? LetterSendSuccess.Success : LetterSendSuccess.TryAgain);
    }

    /// <summary>The postage comes back when saving the letter ends with an error.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnErrorWhileSavingGivesThePostageBackAsync()
    {
        var playerContext = CreateLetterContext();
        var player = await CreatePlayerAsync(playerContext).ConfigureAwait(false);
        player.Money = 5_000;
        playerContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("test"));

        await new LetterSendAction().SendLetterAsync(player, "Receiver", "Hello", "Hi", 0, 0, 7).ConfigureAwait(false);

        Assert.That(player.Money, Is.EqualTo(5_000));
        VerifyResult(player, LetterSendSuccess.TryAgain);
    }

    /// <summary>A letter isn't saved when the zen was spent while the receiver was checked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ALetterWithoutPostageIsNotSavedAsync()
    {
        var playerContext = CreateLetterContext();
        var player = await CreatePlayerAsync(playerContext).ConfigureAwait(false);
        player.Money = 5_000;
        playerContext.Setup(c => c.CanSaveLetterAsync(It.IsAny<HNMO.Interfaces.LetterHeader>(), It.IsAny<CancellationToken>()))
            .Callback(() => player.Money = Postage - 1)
            .ReturnsAsync(true);

        await new LetterSendAction().SendLetterAsync(player, "Receiver", "Hello", "Hi", 0, 0, 7).ConfigureAwait(false);

        playerContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(player.Money, Is.EqualTo(Postage - 1));
        VerifyResult(player, LetterSendSuccess.NotEnoughMoney);
    }

    /// <summary>No letter is sent while the money has a backup (an open trade or crafting dialog); it works when it's closed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoLetterIsSentWhileTheMoneyHasABackupAsync()
    {
        var playerContext = CreateLetterContext();
        var player = await CreatePlayerAsync(playerContext).ConfigureAwait(false);
        player.Money = 5_000;
        playerContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
        await new LetterSendAction().SendLetterAsync(player, "Receiver", "Hello", "Hi", 0, 0, 7).ConfigureAwait(false);
        playerContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(player.Money, Is.EqualTo(5_000));
        VerifyResult(player, LetterSendSuccess.TryAgain);

        player.BackupInventory = null;
        await new LetterSendAction().SendLetterAsync(player, "Receiver", "Hello", "Hi", 0, 0, 8).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(5_000 - Postage));
    }

    /// <summary>No letter is sent if a trade or crafting window opens before the persistence lock is taken.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoLetterIsSentIfBackupOpensBeforeLockAsync()
    {
        var playerContext = CreateLetterContext();
        var player = await CreatePlayerAsync(playerContext).ConfigureAwait(false);
        player.Money = 5_000;
        playerContext.Setup(c => c.CanSaveLetterAsync(It.IsAny<HNMO.Interfaces.LetterHeader>(), It.IsAny<CancellationToken>()))
            .Callback(() => player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage))
            .ReturnsAsync(true);

        await new LetterSendAction().SendLetterAsync(player, "Receiver", "Hello", "Hi", 0, 0, 7).ConfigureAwait(false);

        playerContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(player.Money, Is.EqualTo(5_000));
        VerifyResult(player, LetterSendSuccess.TryAgain);
    }

    private static void VerifyResult(Player player, LetterSendSuccess expected)
    {
        var view = Mock.Get(player.ViewPlugIns.GetPlugIn<ILetterSendResultPlugIn>()!);
        view.Verify(v => v.LetterSendResultAsync(expected, 7), Times.Once);
        view.Verify(v => v.LetterSendResultAsync(It.IsAny<LetterSendSuccess>(), It.IsAny<uint>()), Times.Once);
    }

    private static Mock<IPlayerContext> CreateLetterContext()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        playerContext.Setup(c => c.CanSaveLetterAsync(It.IsAny<HNMO.Interfaces.LetterHeader>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        return playerContext;
    }

    private static async ValueTask<Player> CreatePlayerAsync(Mock<IPlayerContext> playerContext)
    {
        var provider = new Mock<IPersistenceContextProvider> { DefaultValue = DefaultValue.Mock };
        provider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerContext.Object);
        var gameConfiguration = PlayerTestHelper.CreateGameConfiguration();
        gameConfiguration.LetterSendPrice = Postage;
        gameConfiguration.MaximumInventoryMoney = int.MaxValue;
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfiguration, provider.Object, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
    }
}
