// <copyright file="Batch55TwoPlayerTurnsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Concurrent both-sides tests verifying two-player persistence turns never deadlock (review 8259583021).</summary>
[TestFixture]
internal sealed class Batch55TwoPlayerTurnsTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    /// <summary>Concurrent mutual <see cref="TradeRequestAction.RequestTradeAsync"/> calls finish without deadlocking.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MutualTradeRequestsCompleteWithoutDeadlockAsync()
    {
        var world = new PlayerWorld();
        var (a, _) = await world.EnterAsync(CreateCharacter(world, "MutualA")).ConfigureAwait(false);
        var (b, _) = await world.EnterAsync(CreateCharacter(world, "MutualB")).ConfigureAwait(false);
        await using var da = a.ConfigureAwait(false);
        await using var db = b.ConfigureAwait(false);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var action = new TradeRequestAction();
        var t1 = Task.Run(async () =>
        {
            await gate.Task.ConfigureAwait(false);
            return await action.RequestTradeAsync(a, b).ConfigureAwait(false);
        });
        var t2 = Task.Run(async () =>
        {
            await gate.Task.ConfigureAwait(false);
            return await action.RequestTradeAsync(b, a).ConfigureAwait(false);
        });
        gate.SetResult();

        await Task.WhenAll(t1, t2).WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(t1.Result || t2.Result, Is.True);
    }

    /// <summary>Concurrent <see cref="TradeButtonAction.TradeButtonChangedAsync"/> calls from both sides while each holds its own turn finish without deadlocking.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentTradeConfirmationsCompleteWithoutDeadlockAsync()
    {
        var world = new PlayerWorld();
        var (a, _) = await world.EnterAsync(CreateCharacter(world, "ConfA")).ConfigureAwait(false);
        var (b, _) = await world.EnterAsync(CreateCharacter(world, "ConfB")).ConfigureAwait(false);
        await using var da = a.ConfigureAwait(false);
        await using var db = b.ConfigureAwait(false);

        var def = CreateItemDef(14, 13, "Jewel of Bless");
        var item = new Model.Item { Id = Guid.NewGuid(), ItemSlot = 12, Durability = 1, Definition = def };
        Assert.That(await a.Inventory!.AddItemAsync(12, item).ConfigureAwait(false), Is.True);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(a, b).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(b, true).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(a, 12, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);

        var button = new TradeButtonAction();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var t1 = Task.Run(async () =>
        {
            await gate.Task.ConfigureAwait(false);
            await a.RunPersistenceExclusiveAsync(() => button.TradeButtonChangedAsync(a, TradeButtonState.Checked)).ConfigureAwait(false);
        });
        var t2 = Task.Run(async () =>
        {
            await gate.Task.ConfigureAwait(false);
            await b.RunPersistenceExclusiveAsync(() => button.TradeButtonChangedAsync(b, TradeButtonState.Checked)).ConfigureAwait(false);
        });
        gate.SetResult();

        await Task.WhenAll(t1, t2).WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(() => a.TradeSession, Is.Null.After(5000, 10));
    }

    /// <summary>Concurrent mutual <see cref="BuyRequestAction.BuyItemAsync"/> calls while each buyer holds its own turn finish without deadlocking.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MutualPersonalShopPurchasesCompleteWithoutDeadlockAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var (a, _) = await world.EnterAsync(CreateCharacter(world, "ShopA")).ConfigureAwait(false);
        var (b, _) = await world.EnterAsync(CreateCharacter(world, "ShopB")).ConfigureAwait(false);
        await using var da = a.ConfigureAwait(false);
        await using var db = b.ConfigureAwait(false);

        a.Inventory!.ItemStorage.Money = 10_000;
        b.Inventory!.ItemStorage.Money = 10_000;
        var def = CreateItemDef(14, 13, "Jewel of Bless");
        var itemA = new Model.Item { Id = Guid.NewGuid(), Durability = 1, Definition = def };
        var itemB = new Model.Item { Id = Guid.NewGuid(), Durability = 1, Definition = def };
        ShopPrice.Set(itemA, new(1_000));
        ShopPrice.Set(itemB, new(1_000));
        Assert.That(await a.ShopStorage!.AddItemAsync(204, itemA).ConfigureAwait(false), Is.True);
        Assert.That(await b.ShopStorage!.AddItemAsync(204, itemB).ConfigureAwait(false), Is.True);
        a.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(10, HNMO.AttributeSystem.AggregateType.AddRaw), HNMO.GameLogic.Attributes.Stats.Level);
        b.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(10, HNMO.AttributeSystem.AggregateType.AddRaw), HNMO.GameLogic.Attributes.Stats.Level);
        await new OpenStoreAction().OpenStoreAsync(a, "ShopA").ConfigureAwait(false);
        await new OpenStoreAction().OpenStoreAsync(b, "ShopB").ConfigureAwait(false);
        await new StoreItemListRequestAction().RequestStoreItemListAsync(a, b).ConfigureAwait(false);
        await new StoreItemListRequestAction().RequestStoreItemListAsync(b, a).ConfigureAwait(false);

        var buy = new BuyRequestAction();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var t1 = Task.Run(async () =>
        {
            await gate.Task.ConfigureAwait(false);
            await a.RunPersistenceExclusiveAsync(() => buy.BuyItemAsync(a, b, 204)).ConfigureAwait(false);
        });
        var t2 = Task.Run(async () =>
        {
            await gate.Task.ConfigureAwait(false);
            await b.RunPersistenceExclusiveAsync(() => buy.BuyItemAsync(b, a, 204)).ConfigureAwait(false);
        });
        gate.SetResult();

        await Task.WhenAll(t1, t2).WaitAsync(Patience).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(() => a.Inventory.Items.Contains(itemB), Is.True.After(5000, 10));
            Assert.That(() => b.Inventory.Items.Contains(itemA), Is.True.After(5000, 10));
        });
    }

    private static Model.Character CreateCharacter(PlayerWorld world, string name)
    {
        var c = world.Character();
        c.Name = name;
        return c;
    }

    private static Model.ItemDefinition CreateItemDef(byte group, short number, string name)
        => new() { Id = Guid.NewGuid(), Group = group, Number = number, Name = name, Width = 1, Height = 1, Durability = 1 };
}
