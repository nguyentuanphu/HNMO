// <copyright file="MoneyPathsBrokenConnectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameLogic.Views.Vault;
using HNMO.GameServer.MessageHandler.Vault;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Exercises server money paths (trade, vault zen, mail, lucky draw)
/// when a database or client/friend connection breaks in the middle.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class MoneyPathsBrokenConnectionTests
{
    private static readonly byte BagSlot = InventoryConstants.EquippableSlotsCount;

    /// <summary>
    /// Trade: when <c>SaveChangesAsync</c> throws mid-commit, the trade is cancelled cleanly
    /// and both traders keep their offered items and Zen without loss or duplication.
    /// </summary>
    [Test]
    public async Task Trade_BrokenDatabaseConnectionMidCommit_PreservesItemsAndZenAsync()
    {
        var innerProvider = new InMemoryPersistenceContextProvider();
        var (failingProvider, flags) = CreateFailingProvider(innerProvider);
        flags.FailTradeSaves = true;
        var context = CreateGameContextWithProvider(innerProvider, failingProvider);

        var trader1 = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var trader2 = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        trader1.Money = 1_000;
        trader2.Money = 2_000;

        var jewel1 = CreateItem(trader1, 14, 13, "Jewel of Bless");
        var jewel2 = CreateItem(trader2, 14, 14, "Jewel of Soul");
        await trader1.Inventory!.AddItemAsync(BagSlot, jewel1).ConfigureAwait(false);
        await trader2.Inventory!.AddItemAsync(BagSlot, jewel2).ConfigureAwait(false);

        await new TradeRequestAction().RequestTradeAsync(trader1, trader2).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(trader2, true).ConfigureAwait(false);

        await trader1.Inventory.RemoveItemAsync(jewel1).ConfigureAwait(false);
        await trader1.TemporaryStorage!.AddItemAsync(0, jewel1).ConfigureAwait(false);
        await trader2.Inventory.RemoveItemAsync(jewel2).ConfigureAwait(false);
        await trader2.TemporaryStorage!.AddItemAsync(0, jewel2).ConfigureAwait(false);

        await new TradeMoneyAction().TradeMoneyAsync(trader1, 400).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(trader2, 700).ConfigureAwait(false);

        var buttonAction = new TradeButtonAction();
        await buttonAction.TradeButtonChangedAsync(trader1, HNMO.GameLogic.Views.Trade.TradeButtonState.Checked).ConfigureAwait(false);
        await buttonAction.TradeButtonChangedAsync(trader2, HNMO.GameLogic.Views.Trade.TradeButtonState.Checked).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(trader1.Money, Is.EqualTo(1_000));
            Assert.That(trader2.Money, Is.EqualTo(2_000));
            Assert.That(trader1.TradingMoney, Is.EqualTo(0));
            Assert.That(trader2.TradingMoney, Is.EqualTo(0));
            Assert.That(trader1.Inventory.Items.Any(i => ReferenceEquals(i, jewel1)), Is.True);
            Assert.That(trader2.Inventory.Items.Any(i => ReferenceEquals(i, jewel2)), Is.True);
            Assert.That(trader1.Inventory.Items.Any(i => ReferenceEquals(i, jewel2)), Is.False);
            Assert.That(trader2.Inventory.Items.Any(i => ReferenceEquals(i, jewel1)), Is.False);
        });
    }

    /// <summary>
    /// Vault Zen: when the client notification connection throws mid-handler after a deposit or withdrawal,
    /// total Zen across inventory and vault is strictly conserved.
    /// </summary>
    [Test]
    public async Task VaultZen_BrokenClientNotificationAfterMove_ConservesTotalZenAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        player.GameContext.Configuration.MaximumVaultMoney = int.MaxValue;
        player.Money = 500;

        var itemStorage = new Mock<ItemStorage>();
        itemStorage.SetupAllProperties();
        itemStorage.Setup(i => i.Items).Returns(new List<Item>());
        itemStorage.Object.Money = 1_000;
        player.Vault = new Storage(InventoryConstants.WarehouseSize, itemStorage.Object);
        player.IsVaultLocked = false;

        Mock.Get(player.ViewPlugIns.GetPlugIn<IUpdateVaultMoneyPlugIn>()!)
            .Setup(p => p.UpdateVaultMoneyAsync(It.IsAny<bool>()))
            .ThrowsAsync(new IOException("Simulated broken client socket"));

        var depositPacket = new byte[VaultMoveMoneyRequest.Length];
        _ = new VaultMoveMoneyRequest(depositPacket)
        {
            Direction = VaultMoveMoneyRequest.VaultMoneyMoveDirection.InventoryToVault,
            Amount = 200,
        };
        await new VaultMoneyHandlerPlugIn().HandlePacketAsync(player, depositPacket).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(300));
            Assert.That(player.Vault.ItemStorage.Money, Is.EqualTo(1_200));
            Assert.That(player.Money + player.Vault.ItemStorage.Money, Is.EqualTo(1_500));
        });

        var withdrawPacket = new byte[VaultMoveMoneyRequest.Length];
        _ = new VaultMoveMoneyRequest(withdrawPacket)
        {
            Direction = VaultMoveMoneyRequest.VaultMoneyMoveDirection.VaultToInventory,
            Amount = 150,
        };
        await new VaultMoneyHandlerPlugIn().HandlePacketAsync(player, withdrawPacket).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(450));
            Assert.That(player.Vault.ItemStorage.Money, Is.EqualTo(1_050));
            Assert.That(player.Money + player.Vault.ItemStorage.Money, Is.EqualTo(1_500));
        });
    }

    /// <summary>
    /// Mail: when <c>SaveChangesAsync</c> fails mid-send, postage is refunded and no letter is saved;
    /// when <c>ForwardLetterAsync</c> fails after <c>SaveChangesAsync</c> succeeded, postage stays deducted.
    /// </summary>
    [Test]
    public async Task Mail_BrokenDatabaseAndFriendServerConnections_RefundsOnlyWhenUnsavedAsync()
    {
        var innerProvider = new InMemoryPersistenceContextProvider();
        var (failingProvider, flags) = CreateFailingProvider(innerProvider);
        flags.FailPlayerSaves = true;
        var friendServer = new Mock<IFriendServer>();
        var context = CreateGameContextWithProvider(innerProvider, failingProvider, friendServer.Object);
        context.Configuration.LetterSendPrice = 1_000;

        var sender = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var receiver = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        receiver.SelectedCharacter!.Name = "MailReceiver";
        sender.Money = 5_000;

        var action = new LetterSendAction();
        await action.SendLetterAsync(sender, "MailReceiver", "Hello", "Subj", 0, 0, 1).ConfigureAwait(false);

        Assert.That(sender.Money, Is.EqualTo(5_000));
        Mock.Get(sender.ViewPlugIns.GetPlugIn<ILetterSendResultPlugIn>()!)
            .Verify(v => v.LetterSendResultAsync(LetterSendSuccess.TryAgain, 1), Times.Once);

        // Now DB save succeeds, but FriendServer connection breaks during forwarding: postage must NOT be refunded.
        flags.FailPlayerSaves = false;
        friendServer.Setup(f => f.ForwardLetterAsync(It.IsAny<LetterHeader>()))
            .ThrowsAsync(new IOException("Simulated broken FriendServer connection"));

        Assert.ThrowsAsync<IOException>(async () =>
            await action.SendLetterAsync(sender, "MailReceiver", "Hello", "Subj", 0, 0, 2).ConfigureAwait(false));
        Assert.That(sender.Money, Is.EqualTo(4_000));
    }

    /// <summary>
    /// Lucky draw: when the database save throws mid-payout, the winner stays unpaid and is paid
    /// exactly once on retry after the connection recovers.
    /// </summary>
    [Test]
    public async Task LuckyDraw_BrokenDatabaseConnectionMidPayout_RetriesAndPaysOnceAsync()
    {
        var previousSharedStore = SharedAccountStore.Current;
        SharedAccountStore.Current = null;
        var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-lucky-broken-{Guid.NewGuid():N}.json");
        try
        {
            var innerProvider = new InMemoryPersistenceContextProvider();
            var config = new GameConfiguration();
            Guid winnerAccountId;
            using (var setupCtx = innerProvider.CreateNewPlayerContext(config))
            {
                var acc = setupCtx.CreateNew<Account>();
                acc.LoginName = "lucky_winner";
                await setupCtx.SaveChangesAsync().ConfigureAwait(false);
                winnerAccountId = acc.GetId();
            }

            var (failingProvider, flags) = CreateFailingProvider(innerProvider);
            flags.FailGenericSaves = true;
            var cfg = new LuckyNumberConfiguration
            {
                FileName = stateFile,
                TimeZoneId = "Australia/Sydney",
                DrawTime = "20:00",
                ExactMatchCoins = 250,
            };
            var engine = new LuckyNumberEngine(cfg, LuckyNumberStore.Open(stateFile), enabled: true)
            {
                GivesCoins = true,
            };

            var drawDate = new DateTime(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc);
            Assert.That(engine.Pick("lucky_winner", "LuckyChar", 42, drawDate, "game"), Is.EqualTo(LuckyNumberPickResult.Success));
            var outcome = engine.DrawNow(drawDate.AddHours(12), overrideWinningNumber: 42).Single();
            Assert.That(outcome.Winners, Has.Count.EqualTo(1));

            var beforeUnpaid = engine.GetUnpaidWinners().Count;
            var lookupId = await failingProvider.CreateNewPlayerContext(config).GetAccountIdByLoginNameAsync("lucky_winner").ConfigureAwait(false);
            Assert.That(lookupId, Is.EqualTo(winnerAccountId), "lucky_winner should be visible through failingProvider");
            await LuckyNumberPlugIn.PayAndAnnounceAsync(failingProvider, config, [], engine, outcome).ConfigureAwait(false);
            var afterFirst = engine.GetUnpaidWinners();
            var storedWinner = engine.Store.Read(d => d.Rounds.First().Winners.First());
            Assert.That(
                afterFirst.Count,
                Is.EqualTo(1),
                $"Before={beforeUnpaid}, StoredCoinsGranted={storedWinner.CoinsGranted}, StoredAccountIsGone={storedWinner.AccountIsGone}");

            flags.FailGenericSaves = false;
            await LuckyNumberPlugIn.PayAndAnnounceAsync(failingProvider, config, [], engine, outcome).ConfigureAwait(false);
            Assert.That(engine.GetUnpaidWinners().Count(), Is.EqualTo(0));

            using var verifyCtx = innerProvider.CreateNewContext();
            var grants = (await verifyCtx.GetAsync<CashShopCoinGrant>().ConfigureAwait(false)).ToList();
            Assert.That(grants, Has.Count.EqualTo(1));
            Assert.That(grants[0].Amount, Is.EqualTo(250));
            Assert.That(grants[0].AccountId, Is.EqualTo(winnerAccountId));
        }
        finally
        {
            SharedAccountStore.Current = previousSharedStore;
            if (File.Exists(stateFile))
            {
                File.Delete(stateFile);
            }

            if (File.Exists(stateFile + ".bak"))
            {
                File.Delete(stateFile + ".bak");
            }
        }
    }

    private static IGameContext CreateGameContextWithProvider(
        InMemoryPersistenceContextProvider innerProvider,
        IPersistenceContextProvider wrappedProvider,
        IFriendServer? friendServer = null)
    {
        var setup = innerProvider.CreateNewContext();
        var gameConfig = setup.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        var mapDef = setup.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.TerrainData = new byte[ushort.MaxValue + 3];
        gameConfig.Maps.Add(mapDef);
        gameConfig.MaximumPartySize = 5;
        gameConfig.RecoveryInterval = int.MaxValue;
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        gameConfig.ItemDropDuration = TimeSpan.FromMinutes(1);

        var mapInit = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new HNMO.PlugIns.PlugInManager([], NullLoggerFactory.Instance, null, null);
        var serverDef = new HNMO.Persistence.BasicModel.GameServerDefinition
        {
            ServerID = 0,
            GameConfiguration = gameConfig,
            ServerConfiguration = new HNMO.Persistence.BasicModel.GameServerConfiguration { MaximumPlayers = 20 },
        };
        var gameContext = new HNMO.GameServer.GameServerContext(
            serverDef,
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            friendServer ?? new Mock<IFriendServer>().Object,
            wrappedProvider,
            mapInit,
            NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInit.PlugInManager = plugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private static Item CreateItem(Player owner, byte group, short number, string name)
    {
        var def = owner.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == group && i.Number == number);
        if (def is null)
        {
            def = owner.PersistenceContext.CreateNew<ItemDefinition>();
            def.Group = group;
            def.Number = number;
            def.Name = name;
            def.Width = 1;
            def.Height = 1;
            def.IsPersonalStoreSellable = true;
            owner.GameContext.Configuration.Items.Add(def);
        }

        var item = owner.PersistenceContext.CreateNew<Item>();
        item.Definition = def;
        return item;
    }

    private static (IPersistenceContextProvider Provider, FailureFlags Flags) CreateFailingProvider(InMemoryPersistenceContextProvider inner)
    {
        var flags = new FailureFlags();
        var proxy = DispatchProxy.Create<IPersistenceContextProvider, ProviderProxy>();
        var typed = (ProviderProxy)(object)proxy;
        typed.Inner = inner;
        typed.Flags = flags;
        return (proxy, flags);
    }

    /// <summary>Flags controlling which persistence saves throw.</summary>
    public sealed class FailureFlags
    {
        /// <summary>Gets or sets a value indicating whether trade saves fail.</summary>
        public bool FailTradeSaves { get; set; }

        /// <summary>Gets or sets a value indicating whether player saves fail.</summary>
        public bool FailPlayerSaves { get; set; }

        /// <summary>Gets or sets a value indicating whether generic saves fail.</summary>
        public bool FailGenericSaves { get; set; }
    }

    /// <summary>Proxy for <see cref="IPersistenceContextProvider"/> that wraps save-failing contexts.</summary>
    public class ProviderProxy : DispatchProxy
    {
        /// <summary>Gets or sets the inner provider.</summary>
        public InMemoryPersistenceContextProvider Inner { get; set; } = null!;

        /// <summary>Gets or sets the failure flags.</summary>
        public FailureFlags Flags { get; set; } = null!;

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            object? result;
            try
            {
                result = targetMethod!.Invoke(this.Inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }

            return targetMethod.Name switch
            {
                nameof(IPersistenceContextProvider.CreateNewContext) when this.Flags.FailGenericSaves && result is IContext ctx
                    => WrapSaveFailure(ctx),
                nameof(IPersistenceContextProvider.CreateNewPlayerContext) when (this.Flags.FailPlayerSaves || this.Flags.FailGenericSaves) && result is IPlayerContext pctx
                    => WrapSaveFailure(pctx),
                nameof(IPersistenceContextProvider.CreateNewTradeContext) when this.Flags.FailTradeSaves && result is IContext tctx
                    => WrapSaveFailure(tctx),
                _ => result,
            };
        }
    }

    private static TInterface WrapSaveFailure<TInterface>(TInterface inner)
        where TInterface : class
    {
        var proxy = DispatchProxy.Create<TInterface, SaveFailureProxy<TInterface>>();
        ((SaveFailureProxy<TInterface>)(object)proxy).Inner = inner;
        return proxy;
    }

    /// <summary>Proxy that forwards all calls to <see cref="Inner"/> except <see cref="IContext.SaveChangesAsync"/>.</summary>
    /// <typeparam name="TInterface">The context interface.</typeparam>
    public class SaveFailureProxy<TInterface> : DispatchProxy
    {
        private readonly List<object> _createdEntities = [];

        /// <summary>Gets or sets the inner context.</summary>
        public TInterface Inner { get; set; } = default!;

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SaveChangesAsync))
            {
                return ThrowAndRollbackInMemoryAsync(this.Inner, this._createdEntities);
            }

            try
            {
                var result = targetMethod!.Invoke(this.Inner, args);
                if (targetMethod.Name == nameof(IContext.CreateNew) && result is not null)
                {
                    this._createdEntities.Add(result);
                }

                return result;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        private static async ValueTask<bool> ThrowAndRollbackInMemoryAsync(TInterface inner, List<object> createdEntities)
        {
            if (inner is IContext ctx)
            {
                var deleteMethod = typeof(IContext).GetMethod(nameof(IContext.DeleteAsync));
                foreach (var entity in createdEntities)
                {
                    if (deleteMethod is not null)
                    {
                        var task = (ValueTask<bool>)deleteMethod.MakeGenericMethod(entity.GetType()).Invoke(ctx, [entity])!;
                        await task.ConfigureAwait(false);
                    }
                }

                createdEntities.Clear();
            }

            throw new IOException("Simulated broken DB connection");
        }
    }
}
