// <copyright file="SaveDuringTradeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies saves do not drop offered trade or crafting items before restart or during Gens/Castle Siege rewards.</summary>
[TestFixture]
internal sealed class SaveDuringTradeTests
{
    private const byte FirstSlot = 12;

    /// <summary>Verifies <see cref="Player.SaveProgressBeforeRestartAsync"/> cancels an open trade, restores offered items to both bags, and persists them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveBeforeRestartCancelsTradeRestoresAndPersistsOfferedItemsAsync()
    {
        var world = new PlayerWorld();
        var recorder = new RecordingPersistenceProvider();
        world.PersistenceContextProvider = recorder.Provider;

        var def = CreateItemDef();
        var (a, _) = await EnterWithItemAsync(world, "Alice", def).ConfigureAwait(false);
        var (b, _) = await EnterWithItemAsync(world, "Bob", def).ConfigureAwait(false);
        await using var da = a.ConfigureAwait(false);
        await using var db = b.ConfigureAwait(false);

        var itemA = a.Inventory!.GetItem(FirstSlot)!;
        var itemB = b.Inventory!.GetItem(FirstSlot)!;
        await OpenTradeAndOfferAsync(a, b, itemA, itemB).ConfigureAwait(false);

        recorder.Reset();
        recorder.Watch(a, b);
        var saved = await a.SaveProgressBeforeRestartAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.True);
            Assert.That(a.TradeSession, Is.Null);
            Assert.That(b.TradeSession, Is.Null);
            Assert.That(a.BackupInventory, Is.Null);
            Assert.That(b.BackupInventory, Is.Null);
            Assert.That(a.Inventory!.GetItem(FirstSlot), Is.SameAs(itemA));
            Assert.That(b.Inventory!.GetItem(FirstSlot), Is.SameAs(itemB));
            Assert.That(recorder.SaveCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(recorder.Snapshots.All(s => s.Count == 1), Is.True, "Every save must see the offered item restored in its bag.");
        });
    }

    /// <summary>Verifies <see cref="Player.SaveProgressBeforeRestartAsync"/> closes an open crafting dialog, restores its detached item, and persists it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveBeforeRestartClosesCraftingRestoresAndPersistsItemAsync()
    {
        var world = new PlayerWorld();
        var recorder = new RecordingPersistenceProvider();
        world.PersistenceContextProvider = recorder.Provider;

        var def = CreateItemDef();
        var (player, _) = await EnterWithItemAsync(world, "Crafter", def).ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        var item = player.Inventory!.GetItem(FirstSlot)!;
        await OpenCraftingAndMoveItemAsync(world, player, item).ConfigureAwait(false);

        recorder.Reset();
        var saved = await player.SaveProgressBeforeRestartAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.True);
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.BackupInventory, Is.Null);
            Assert.That(player.TemporaryStorage!.Items, Is.Empty);
            Assert.That(player.Inventory!.GetItem(FirstSlot), Is.SameAs(item));
            Assert.That(recorder.SaveCount, Is.EqualTo(1));
        });
    }

    /// <summary>Verifies Gens kill-point save defers while an item is offered in trade and flushes automatically when the trade closes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GensSaveDefersDuringTradeAndFlushesOnCloseAsync()
    {
        var world = new PlayerWorld();
        var recorder = new RecordingPersistenceProvider();
        world.PersistenceContextProvider = recorder.Provider;
        world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GensFeaturePlugIn>();

        var def = CreateItemDef();
        var (a, _) = await EnterWithItemAsync(world, "Killer", def).ConfigureAwait(false);
        var (b, _) = await EnterWithItemAsync(world, "Partner", def).ConfigureAwait(false);
        await using var da = a.ConfigureAwait(false);
        await using var db = b.ConfigureAwait(false);

        var member = a.PersistenceContext.CreateNew<Model.GensMember>();
        member.CharacterId = a.SelectedCharacter!.Id;
        member.Gens = GensType.Duprian;
        member.Contribution = 100;
        a.GensMember = member;

        var itemA = a.Inventory!.GetItem(FirstSlot)!;
        var itemB = b.Inventory!.GetItem(FirstSlot)!;
        await OpenTradeAndOfferAsync(a, b, itemA, itemB).ConfigureAwait(false);

        recorder.Reset();
        await GensRegister.AddContributionAsync(a, 10).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(a.GensMember.Contribution, Is.EqualTo(110));
            Assert.That(a.HasDeferredSave, Is.True);
            Assert.That(recorder.SaveCount, Is.Zero, "Gens contribution save must defer while trade item is offered.");
        });

        await new TradeCancelAction().CancelTradeAsync(a).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(a.HasDeferredSave, Is.False);
            Assert.That(recorder.SaveCount, Is.GreaterThanOrEqualTo(1), "Deferred save must flush automatically when trade ends.");
            Assert.That(a.Inventory!.GetItem(FirstSlot), Is.SameAs(itemA));
            Assert.That(a.GensMember.Contribution, Is.EqualTo(110));
        });
    }

    /// <summary>Verifies Castle Siege pending reward delivery defers saving while crafting is open and flushes when the dialog closes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CastleSiegeRewardDefersDuringCraftingAndFlushesOnCloseAsync()
    {
        var world = new PlayerWorld();
        var recorder = new RecordingPersistenceProvider();
        world.PersistenceContextProvider = recorder.Provider;

        var def = CreateItemDef();
        def.IsActive = true;
        world.Configuration.Items.Add(def);

        var (player, _) = await EnterWithItemAsync(world, "Defender", def).ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        // Seed a pending Castle Siege reward for this character.
        using (var rewardStore = recorder.Provider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, world.Configuration))
        {
            var pending = rewardStore.CreateNew<Model.CastleSiegePendingReward>();
            pending.CharacterId = player.SelectedCharacter!.Id;
            pending.ItemDefinitionId = def.Id;
            await rewardStore.SaveChangesAsync().ConfigureAwait(false);
        }

        var item = player.Inventory!.GetItem(FirstSlot)!;
        await OpenCraftingAndMoveItemAsync(world, player, item).ConfigureAwait(false);

        recorder.Reset();
        await new CastleSiegePendingRewardPlugIn().PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.HasDeferredSave, Is.True);
            Assert.That(recorder.SaveCount, Is.Zero, "Castle Siege reward must not save while crafting item is detached.");
            Assert.That(player.Inventory!.GetItem(FirstSlot), Is.Null);
        });

        var closeTask = new CloseNpcDialogAction().CloseNpcDialogAsync(player).AsTask();
        for (var i = 0; i < 20 && !closeTask.IsCompleted; i++)
        {
            await Task.Delay(10).ConfigureAwait(false);
            world.Clock.Advance(1000);
        }

        await closeTask.ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.HasDeferredSave, Is.False);
            Assert.That(recorder.SaveCount, Is.GreaterThanOrEqualTo(1), "Deferred save must flush when crafting dialog closes.");
            Assert.That(player.Inventory!.GetItem(FirstSlot), Is.SameAs(item));
        });
    }

    /// <summary>Verifies plain SaveProgressAsync and ChangeCoinsAsync defer inside the save lock when items are offered or a trade opens right before lock entry.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlainSaveAndCoinChangeDeferInsideSaveLockWhileItemOfferedAsync()
    {
        var world = new PlayerWorld();
        var recorder = new RecordingPersistenceProvider();
        world.PersistenceContextProvider = recorder.Provider;

        var def = CreateItemDef();
        var (a, _) = await EnterWithItemAsync(world, "Seller", def).ConfigureAwait(false);
        var (b, _) = await EnterWithItemAsync(world, "Buyer", def).ConfigureAwait(false);
        await using var da = a.ConfigureAwait(false);
        await using var db = b.ConfigureAwait(false);

        a.Account!.WCoinC = 100;
        var itemA = a.Inventory!.GetItem(FirstSlot)!;
        var itemB = b.Inventory!.GetItem(FirstSlot)!;

        // Race: detach an item while holding a's persistence lock and after SaveProgressAsync is queued waiting for the lock.
        var enteredLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holderTask = a.RunPersistenceExclusiveAsync(async () =>
        {
            enteredLock.SetResult();
            await releaseLock.Task.ConfigureAwait(false);
            a.BackupInventory = new BackupItemStorage(a.Inventory!);
            Assert.That(await a.Inventory!.RemoveItemAsync(itemA).ConfigureAwait(false), Is.True);
            Assert.That(await a.TemporaryStorage!.AddItemAsync(itemA).ConfigureAwait(false), Is.True);
        }).AsTask();

        await enteredLock.Task.ConfigureAwait(false);
        recorder.Reset();
        var queuedSaveTask = Task.Run(() => a.SaveProgressAsync().AsTask());
        await Task.Delay(30).ConfigureAwait(false);
        releaseLock.SetResult();

        await holderTask.ConfigureAwait(false);
        var queuedSaved = await queuedSaveTask.ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(queuedSaved, Is.False);
            Assert.That(a.HasDeferredSave, Is.True);
            Assert.That(recorder.SaveCount, Is.Zero, "Save queued before item was detached must still defer once it acquires the lock.");
        });

        // Restore detached item, then open a real trade and confirm plain SaveProgressAsync and ChangeCoinsAsync defer and roll back coins.
        Assert.That(await a.TemporaryStorage!.RemoveItemAsync(itemA).ConfigureAwait(false), Is.True);
        Assert.That(await a.Inventory!.AddItemAsync(itemA).ConfigureAwait(false), Is.True);
        a.BackupInventory = null;
        await OpenTradeAndOfferAsync(a, b, itemA, itemB).ConfigureAwait(false);
        recorder.Reset();

        Assert.That(await a.SaveProgressAsync().ConfigureAwait(false), Is.False);
        var changeCoins = typeof(CashShopCoinExtensions).GetMethod("ChangeCoinsAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        var coinChanged = await ((ValueTask<bool>)changeCoins.Invoke(null, [a, CashShopCoinType.WCoinC, -25, CashShopBalanceReason.MarketPurchase, null])!).ConfigureAwait(false);
        Assert.That(coinChanged, Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(a.Account.WCoinC, Is.EqualTo(100), "Coin balance must roll back when ChangeCoinsAsync defers.");
            Assert.That(recorder.SaveCount, Is.Zero);
            Assert.That(a.TemporaryStorage!.Items, Has.Count.EqualTo(1));
        });

        // Closing the trade restores the offered item and flushes the deferred save.
        await new TradeCancelAction().CancelTradeAsync(a).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(a.HasDeferredSave, Is.False);
            Assert.That(recorder.SaveCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(a.Inventory!.GetItem(FirstSlot), Is.SameAs(itemA));
        });
    }

    private static Model.ItemDefinition CreateItemDef()
        => new() { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1, Name = "Jewel of Bless" };

    private static async Task<(Player Player, PlayerViews Views)> EnterWithItemAsync(PlayerWorld world, string name, Model.ItemDefinition def)
    {
        var character = world.Character();
        character.Name = name;
        character.Inventory!.Money = 500;
        var item = new Model.Item { Id = Guid.NewGuid(), Definition = def, ItemSlot = FirstSlot, Durability = 1 };
        character.Inventory.Items.Add(item);
        return await world.EnterAsync(character).ConfigureAwait(false);
    }

    private static async Task OpenTradeAndOfferAsync(Player a, Player b, Item itemA, Item itemB)
    {
        Assert.That(await new TradeRequestAction().RequestTradeAsync(a, b).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(b, true).ConfigureAwait(false);
        Assert.That((a.PlayerState.CurrentState, b.PlayerState.CurrentState), Is.EqualTo((PlayerState.TradeOpened, PlayerState.TradeOpened)));

        Assert.That(await a.Inventory!.RemoveItemAsync(itemA).ConfigureAwait(false), Is.True);
        Assert.That(await a.TemporaryStorage!.AddItemAsync(itemA).ConfigureAwait(false), Is.True);
        Assert.That(await b.Inventory!.RemoveItemAsync(itemB).ConfigureAwait(false), Is.True);
        Assert.That(await b.TemporaryStorage!.AddItemAsync(itemB).ConfigureAwait(false), Is.True);
    }

    private static async Task OpenCraftingAndMoveItemAsync(PlayerWorld world, Player player, Item item)
    {
        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 238, NpcWindow = NpcWindow.ChaosMachine };
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npcDef }, npcDef, world.FirstMap)
        {
            Position = player.Position,
        };
        await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
        Assert.That(player.BackupInventory, Is.Not.Null);
        Assert.That(await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false), Is.True);
        Assert.That(await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True);
    }

    private sealed class RecordingPersistenceProvider
    {
        private readonly InMemoryPersistenceContextProvider _inner = new();
        private readonly List<Player> _watched = [];

        public RecordingPersistenceProvider()
        {
            this.Provider = ProxyFactory.Create<IPersistenceContextProvider>((method, args) =>
            {
                if (method.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
                {
                    var innerCtx = (IPlayerContext)method.Invoke(this._inner, args)!;
                    return ProxyFactory.Create<IPlayerContext>((m, a) =>
                    {
                        var result = m.Invoke(innerCtx, a);
                        if (m.Name == nameof(IContext.SaveChangesAsync) && result is ValueTask<bool> vt)
                        {
                            return this.InterceptSaveAsync(vt);
                        }

                        return result;
                    });
                }

                return method.Invoke(this._inner, args);
            });
        }

        public IPersistenceContextProvider Provider { get; }

        public int SaveCount { get; private set; }

        public List<List<Guid>> Snapshots { get; } = [];

        public void Watch(params Player[] players) => this._watched.AddRange(players);

        public void Reset()
        {
            this.SaveCount = 0;
            this.Snapshots.Clear();
            this._watched.Clear();
        }

        private async ValueTask<bool> InterceptSaveAsync(ValueTask<bool> innerSave)
        {
            var saved = await innerSave.ConfigureAwait(false);
            if (saved)
            {
                this.SaveCount++;
                foreach (var player in this._watched)
                {
                    if (player.Inventory is { } inv)
                    {
                        this.Snapshots.Add(inv.Items.Select(i => i.GetId()).ToList());
                    }
                }
            }

            return saved;
        }
    }

    public class ProxyFactory : DispatchProxy
    {
        private Func<MethodInfo, object?[]?, object?> _handler = null!;

        public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler)
            where T : class
        {
            var proxy = DispatchProxy.Create<T, ProxyFactory>();
            ((ProxyFactory)(object)proxy)._handler = handler;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod is null ? null : this._handler(targetMethod, args);
    }
}
