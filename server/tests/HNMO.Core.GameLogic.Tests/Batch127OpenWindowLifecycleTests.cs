// <copyright file="Batch127OpenWindowLifecycleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Closes the 6 open-window × warp/death/disconnect lifecycle gap tests from the Batch 127
/// 3×3 audit covering Trade, Chaos Machine, and Personal Store windows.
/// </summary>
[TestFixture]
internal sealed class Batch127OpenWindowLifecycleTests : ActionTestBase
{
    private const byte StoreSlot = 204;
    private const int StorePrice = 250;
    private const string StoreName = "AuditShop";
    private const int HighMaxMoney = 2_000_000_000;

    /// <summary>
    /// While a trade session is open, <see cref="WarpRules.GetRefusal"/> refuses warping
    /// to another map and leaves the trade session and offered item intact.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenTradeRefusesLiveWarpAndPreservesItemsAsync()
    {
        var (partner, _) = await this.EnterAsync("Partner").ConfigureAwait(false);
        await using var partnerScope = partner.ConfigureAwait(false);

        var offered = await this.AddAsync(Bag).ConfigureAwait(false);
        offered.Serial = Guid.NewGuid();
        var offeredSerial = offered.Serial.Value;

        await new TradeRequestAction().RequestTradeAsync(this.Player, partner).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));

        await new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        Assert.That(this.Player.TemporaryStorage!.Items.Select(i => i.Serial), Is.EqualTo(new[] { offeredSerial }));

        var refusal = WarpRules.Instance.GetRefusal(this.Player, this.World.SecondMap.Definition);

        Assert.Multiple(() =>
        {
            Assert.That(refusal, Is.Not.Null.And.Not.Empty, "WarpRules must refuse warping while in a trade.");
            Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened), "Trade state must remain open.");
            Assert.That(this.Player.TradeSession, Is.Not.Null, "Trade session must remain intact.");
            Assert.That(this.Player.TemporaryStorage.Items.Select(i => i.Serial), Is.EqualTo(new[] { offeredSerial }), "Offered item must remain in trade storage.");
            Assert.That(this.Player.CurrentMap, Is.SameAs(this.World.FirstMap), "Player must remain on the original map.");
        });

        await new TradeCancelAction().CancelTradeAsync(this.Player).ConfigureAwait(false);
    }

    /// <summary>
    /// Warping to another map while the Chaos Machine window holds unmixed items closes the
    /// NPC dialog, clears <see cref="Player.BackupInventory"/>, empties
    /// <see cref="Player.TemporaryStorage"/>, returns every item to inventory, and fires
    /// <see cref="Views.NPC.INpcDialogClosedPlugIn"/>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MixWindowWarpClosesWindowAndReturnsItemsToInventoryAsync()
    {
        var (machine, serials) = await this.OpenMixWindowWithItemsAsync().ConfigureAwait(false);
        this.Views.TakeLog();

        var warped = await this.Player.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await Task.Delay(20).ConfigureAwait(false);

        var views = this.Views.TakeLog();
        var inventoryItems = this.Player.Inventory!.ItemStorage.Items.ToList();

        Assert.Multiple(() =>
        {
            Assert.That(warped, Is.True, "Warp from open Chaos Machine window should succeed.");
            Assert.That(this.Player.OpenedNpc, Is.Null, "OpenedNpc must be cleared on warp.");
            Assert.That(this.Player.BackupInventory, Is.Null, "BackupInventory must be cleared on warp.");
            Assert.That(this.Player.TemporaryStorage!.Items, Is.Empty, "TemporaryStorage must be empty after warp.");
            Assert.That(inventoryItems.Select(i => i.Serial), Is.EquivalentTo(serials), "All unmixed items must return to inventory.");
            Assert.That(inventoryItems.Any(i => i.ItemSlot == StorageLayout.NoSlot), Is.False, "No returned item may be stuck at NoSlot.");
            Assert.That(views, Has.One.EqualTo($"closed {machine.Definition.Number}"), "INpcDialogClosedPlugIn must fire for the closed Chaos Machine.");
        });
    }

    /// <summary>
    /// Dying while the Chaos Machine window holds unmixed items closes the NPC dialog,
    /// clears <see cref="Player.BackupInventory"/>, empties <see cref="Player.TemporaryStorage"/>,
    /// and returns every item to inventory with zero lost and zero doubled.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MixWindowDeathReturnsUnmixedItemsToInventoryAsync()
    {
        var (_, serials) = await this.OpenMixWindowWithItemsAsync().ConfigureAwait(false);

        await this.Player.KillInstantlyAsync().ConfigureAwait(false);
        Assert.That(this.Player.IsAlive, Is.False);

        // DieAsync runs on the thread pool; wait for NPC close and item return to complete.
        Assert.That(
            () => this.Player.OpenedNpc is null
                && this.Player.BackupInventory is null
                && this.Player.TemporaryStorage!.Items.Count == 0,
            Is.True.After(5000, 10),
            "Death must close the Chaos Machine window, clear BackupInventory, and empty TemporaryStorage.");

        var inventoryItems = this.Player.Inventory!.ItemStorage.Items.ToList();
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.OpenedNpc, Is.Null);
            Assert.That(this.Player.BackupInventory, Is.Null);
            Assert.That(this.Player.TemporaryStorage!.Items, Is.Empty);
            Assert.That(inventoryItems, Has.Count.EqualTo(serials.Count), "No item may be lost or duplicated on death.");
            Assert.That(inventoryItems.Select(i => i.Serial), Is.EquivalentTo(serials), "Exact unmixed item serials must return to inventory.");
            Assert.That(inventoryItems.Any(i => i.ItemSlot == StorageLayout.NoSlot), Is.False, "No returned item may be stuck at NoSlot.");
        });
    }

    /// <summary>
    /// Warping a seller with an open personal store to another map keeps the store open
    /// and preserves priced items intact in <see cref="Storages.PersonalStore"/> slots.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PersonalStoreWarpKeepsStoreOpenAndItemsIntactAsync()
    {
        var pricedSerial = await this.OpenPersonalStoreWithPricedItemAsync(this.Player).ConfigureAwait(false);

        var warped = await this.Player.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        var shopItem = this.Player.ShopStorage!.GetItem(StoreSlot);
        Assert.Multiple(() =>
        {
            Assert.That(warped, Is.True);
            Assert.That(this.Player.CurrentMap, Is.SameAs(this.World.SecondMap));
            Assert.That(this.Player.ShopStorage.StoreOpen, Is.True, "ShopStorage.StoreOpen must remain true after warp.");
            Assert.That(this.Player.SelectedCharacter!.IsStoreOpened, Is.True, "SelectedCharacter.IsStoreOpened must remain true after warp.");
            Assert.That(shopItem, Is.Not.Null, "Priced item must remain in its PersonalShop slot after warp.");
            Assert.That(shopItem!.Serial, Is.EqualTo(pricedSerial));
            Assert.That(shopItem.StorePrice, Is.EqualTo(StorePrice));
        });
    }

    /// <summary>
    /// Killing a seller with an open personal store keeps the store open and preserves
    /// priced items intact in <see cref="Storages.PersonalStore"/> slots.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PersonalStoreDeathKeepsStoreOpenAndItemsIntactAsync()
    {
        var pricedSerial = await this.OpenPersonalStoreWithPricedItemAsync(this.Player).ConfigureAwait(false);

        await this.Player.KillInstantlyAsync().ConfigureAwait(false);
        Assert.That(this.Player.IsAlive, Is.False);
        await Task.Delay(50).ConfigureAwait(false);

        var shopItem = this.Player.ShopStorage!.GetItem(StoreSlot);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.ShopStorage.StoreOpen, Is.True, "ShopStorage.StoreOpen must remain true after death.");
            Assert.That(this.Player.SelectedCharacter!.IsStoreOpened, Is.True, "SelectedCharacter.IsStoreOpened must remain true after death.");
            Assert.That(shopItem, Is.Not.Null, "Priced item must remain in its PersonalShop slot after death.");
            Assert.That(shopItem!.Serial, Is.EqualTo(pricedSerial));
            Assert.That(shopItem.StorePrice, Is.EqualTo(StorePrice));
        });
    }

    /// <summary>
    /// Disconnecting with an open personal store using <see cref="SharedCopyOnSaveStore"/>
    /// persists the priced item and <c>IsStoreOpened == true</c>, and entering a fresh world
    /// and calling <see cref="OpenStoreAction.RestoreAfterEnterWorldAsync"/> restores the store
    /// when supported and named.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PersonalStoreDisconnectPreservesItemsAndRestoresOnLoginAsync()
    {
        var store = new SharedCopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;
        world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(10, ModelBuilder.Stored(Stats.Level)) { Id = Guid.NewGuid() });

        var itemDef = ModelBuilder.Definition();
        (itemDef.Width, itemDef.Height, itemDef.Name) = (1, 1, "StoreGem");
        itemDef.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(itemDef);

        var character = world.Character();
        character.Id = Guid.NewGuid();
        character.Name = "StoreSeller";
        character.Inventory!.Money = 1_000;

        var item = ModelBuilder.Item(itemDef);
        item.Id = Guid.NewGuid();
        item.Durability = 1;
        item.Serial = Guid.NewGuid();
        item.ItemSlot = Bag;
        var pricedSerial = item.Serial.Value;
        character.Inventory.Items.Add(item);

        store.SeedCharacter(character);

        var liveCharacter = store.LoadCharacter(character.Id, world.Configuration);
        var (seller, _) = await world.EnterAsync(liveCharacter).ConfigureAwait(false);
        store.WatchPlayer(seller);

        // Move item to personal store, set price, and open store.
        await new MoveItemAction().MoveItemAsync(seller, Bag, Storages.Inventory, StoreSlot, Storages.PersonalStore).ConfigureAwait(false);
        Assert.That(await new SetItemPriceAction().TrySetPriceAsync(seller, StoreSlot, new ShopPrice(StorePrice)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Success));
        await new OpenStoreAction().OpenStoreAsync(seller, StoreName).ConfigureAwait(false);
        Assert.That((seller.ShopStorage!.StoreOpen, seller.SelectedCharacter!.IsStoreOpened, seller.SelectedCharacter.StoreName), Is.EqualTo((true, true, StoreName)));

        await seller.DisconnectAsync().ConfigureAwait(false);

        // Reload fresh character from committed store and assert priced item + IsStoreOpened survived.
        var reloadedCharacter = store.LoadCharacter(character.Id, world.Configuration);
        var persistedItem = reloadedCharacter.Inventory!.Items.SingleOrDefault(i => i.ItemSlot == StoreSlot);

        Assert.Multiple(() =>
        {
            Assert.That(reloadedCharacter.IsStoreOpened, Is.True, "IsStoreOpened must persist across disconnect.");
            Assert.That(reloadedCharacter.StoreName, Is.EqualTo(StoreName), "StoreName must persist across disconnect.");
            Assert.That(persistedItem, Is.Not.Null, "Priced item must remain in its PersonalShop slot after disconnect.");
            Assert.That(persistedItem!.Serial, Is.EqualTo(pricedSerial));
            Assert.That(persistedItem.StorePrice, Is.EqualTo(StorePrice));
        });

        // Enter a fresh world and restore the store via RestoreAfterEnterWorldAsync.
        var restartWorld = new PlayerWorld { PersistenceContextProvider = store.Provider };
        restartWorld.Configuration.MaximumInventoryMoney = HighMaxMoney;
        restartWorld.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(10, ModelBuilder.Stored(Stats.Level)) { Id = Guid.NewGuid() });
        restartWorld.Configuration.Items.Add(itemDef);

        var (reloadedPlayer, reloadedViews) = await restartWorld.EnterAsync(reloadedCharacter).ConfigureAwait(false);
        await using var reloadedScope = reloadedPlayer.ConfigureAwait(false);

        reloadedViews.TakeLog();
        await new OpenStoreAction().RestoreAfterEnterWorldAsync(reloadedPlayer, isStoreOpeningAfterEnterSupported: true).ConfigureAwait(false);
        await Task.Delay(20).ConfigureAwait(false);

        var restoredItem = reloadedPlayer.ShopStorage!.GetItem(StoreSlot);
        Assert.Multiple(() =>
        {
            Assert.That(reloadedPlayer.ShopStorage.StoreOpen, Is.True, "Store must reopen after EnterWorld when supported and named.");
            Assert.That(reloadedPlayer.SelectedCharacter!.IsStoreOpened, Is.True);
            Assert.That(reloadedPlayer.SelectedCharacter.StoreName, Is.EqualTo(StoreName));
            Assert.That(restoredItem, Is.Not.Null);
            Assert.That(restoredItem!.Serial, Is.EqualTo(pricedSerial));
            Assert.That(restoredItem.StorePrice, Is.EqualTo(StorePrice));
            Assert.That(reloadedViews.TakeLog(), Has.One.EqualTo($"store of me open: {StoreName}"));
        });
    }

    private async Task<(NonPlayerCharacter Machine, List<Guid> Serials)> OpenMixWindowWithItemsAsync()
    {
        var first = await this.AddAsync(Bag).ConfigureAwait(false);
        first.Serial = Guid.NewGuid();
        var second = await this.AddAsync((byte)(Bag + 1)).ConfigureAwait(false);
        second.Serial = Guid.NewGuid();

        var machine = this.Npc(NpcWindow.ChaosMachine, number: 238);
        await new TalkNpcAction().TalkToNpcAsync(this.Player, machine).ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc, Is.SameAs(machine));

        await new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, (byte)(Bag + 1), Storages.Inventory, 1, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(this.Player.TemporaryStorage!.Items, Has.Count.EqualTo(2));

        return (machine, [first.Serial.Value, second.Serial.Value]);
    }

    private async Task<Guid> OpenPersonalStoreWithPricedItemAsync(Player seller)
    {
        this.World.Configuration.MaximumInventoryMoney = HighMaxMoney;
        seller.Attributes!.AddElement(new SimpleElement(6, AggregateType.AddRaw), Stats.Level);

        var item = await this.AddAsync(StoreSlot, storage: seller.ShopStorage).ConfigureAwait(false);
        item.Serial = Guid.NewGuid();
        var serial = item.Serial.Value;

        Assert.That(await new SetItemPriceAction().TrySetPriceAsync(seller, StoreSlot, new ShopPrice(StorePrice)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Success));
        await new OpenStoreAction().OpenStoreAsync(seller, StoreName).ConfigureAwait(false);
        Assert.That((seller.ShopStorage!.StoreOpen, seller.SelectedCharacter!.IsStoreOpened), Is.EqualTo((true, true)));
        return serial;
    }
}
