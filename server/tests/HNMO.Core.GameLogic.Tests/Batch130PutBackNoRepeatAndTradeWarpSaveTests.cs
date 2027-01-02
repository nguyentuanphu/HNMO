// <copyright file="Batch130PutBackNoRepeatAndTradeWarpSaveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;

/// <summary>
/// Batch 130 tests for Main's 05:59 additions to Batch 128:
/// 1) <c>PutBackItemsAsync</c> does not re-send the full-bag safe-keep message for already-queued <see cref="StorageLayout.NoSlot"/> items.
/// 2) Event/GM <see cref="Player.WarpToAsync(ExitGate)"/> during an open trade refuses to warp if saving the cancelled trade fails.
/// </summary>
[TestFixture]
internal sealed class Batch130PutBackNoRepeatAndTradeWarpSaveTests
{
    private const int HighMaxMoney = 2_000_000_000;
    private static readonly byte BagStart = InventoryConstants.EquippableSlotsCount;

    /// <summary>
    /// When an item is already sitting at <see cref="StorageLayout.NoSlot"/> from an earlier event
    /// and the player subsequently dies/returns from a dialog with no newly unplaced items, the
    /// full-bag safe-keep message must not be sent again.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PutBackItemsDoesNotRepeatFullBagMessageForAlreadyQueuedNoSlotItemAsync()
    {
        var world = new PlayerWorld();
        var itemDef = ModelBuilder.Definition();
        (itemDef.Width, itemDef.Height, itemDef.Name) = (1, 1, "QueuedGem");
        itemDef.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(itemDef);

        var character = world.Character();
        character.Id = Guid.NewGuid();
        character.Name = "NoRepeatPlayer";
        var (player, views) = await world.EnterAsync(character).ConfigureAwait(false);
        await using var scope = player.ConfigureAwait(false);

        var partnerChar = world.Character();
        partnerChar.Id = Guid.NewGuid();
        partnerChar.Name = "NoRepeatPartner";
        var (partner, _) = await world.EnterAsync(partnerChar).ConfigureAwait(false);
        await using var partnerScope = partner.ConfigureAwait(false);

        var queued = ModelBuilder.Item(itemDef);
        queued.Id = Guid.NewGuid();
        queued.Durability = 1;
        queued.Serial = Guid.NewGuid();
        queued.ItemSlot = StorageLayout.NoSlot;
        lock (player.Inventory!.ItemStorage)
        {
            player.Inventory.ItemStorage.Items.Add(queued);
        }

        views.TakeLog();

        // Trigger PutBackItemsAsync through a real trade cancel while the item is already sitting at NoSlot.
        Assert.That(await new TradeRequestAction().RequestTradeAsync(player, partner).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);

        var messages = views.TakeLog()
            .Where(line => line.Contains(TemporaryStorageReturner.FullBagSafeKeepMessageEn, StringComparison.Ordinal)
                || line.Contains(TemporaryStorageReturner.FullBagSafeKeepMessageVi, StringComparison.Ordinal))
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(player.TradeSession, Is.Null);
            Assert.That(messages, Is.Empty, "Already-queued NoSlot item must not re-trigger the full-bag message.");
            Assert.That(player.Inventory.ItemStorage.Items.Any(i => i.Serial == queued.Serial && i.ItemSlot == StorageLayout.NoSlot), Is.True, "Queued item must remain safe at NoSlot.");
        });
    }

    /// <summary>
    /// If saving the cancelled trade fails during <see cref="Player.WarpToAsync(ExitGate)"/>,
    /// the trade is still cancelled safely with items/Zen returned, and the player stays on the
    /// original map rather than warping with unsaved state.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenTradeWarpStopsWhenCancelSaveFailsAsync()
    {
        var store = new SharedCopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;

        var itemDef = ModelBuilder.Definition();
        (itemDef.Width, itemDef.Height, itemDef.Name) = (1, 1, "UnsavedTradeGem");
        itemDef.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(itemDef);

        var traderChar = world.Character();
        traderChar.Id = Guid.NewGuid();
        traderChar.Name = "TraderSaveFail";
        traderChar.Inventory!.Money = 100_000;
        var offered = ModelBuilder.Item(itemDef);
        offered.Id = Guid.NewGuid();
        offered.Durability = 1;
        offered.Serial = Guid.NewGuid();
        offered.ItemSlot = BagStart;
        var offeredSerial = offered.Serial.Value;
        traderChar.Inventory.Items.Add(offered);
        store.SeedCharacter(traderChar);

        var partnerChar = world.Character();
        partnerChar.Id = Guid.NewGuid();
        partnerChar.Name = "PartnerSaveFail";
        partnerChar.Inventory!.Money = 50_000;
        store.SeedCharacter(partnerChar);

        var (trader, _) = await world.EnterAsync(store.LoadCharacter(traderChar.Id, world.Configuration)).ConfigureAwait(false);
        await using var traderScope = trader.ConfigureAwait(false);
        var (partner, _) = await world.EnterAsync(store.LoadCharacter(partnerChar.Id, world.Configuration)).ConfigureAwait(false);
        await using var partnerScope = partner.ConfigureAwait(false);
        store.WatchPlayer(trader);
        store.WatchPlayer(partner);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(trader, partner).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(trader, BagStart, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(trader, 10_000).ConfigureAwait(false);

        store.FailSavePredicate = _ => true;
        var warped = await trader.WarpToAsync(PlayerWorld.Gate(world.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(warped, Is.False, "WarpToAsync must return false when saving the cancelled trade fails.");
            Assert.That(trader.CurrentMap, Is.SameAs(world.FirstMap), "Player must remain on the original map when cancel save fails.");
            Assert.That(trader.TradeSession, Is.Null, "Trade session must still be cancelled.");
            Assert.That(partner.TradeSession, Is.Null, "Partner trade session must still be cancelled.");
            Assert.That(trader.Inventory!.ItemStorage.Items.Select(i => i.Serial), Is.EqualTo(new[] { offeredSerial }), "Offered item serial must be returned safely.");
            Assert.That(trader.Inventory.ItemStorage.Money, Is.EqualTo(100_000), "Offered Zen must be returned safely.");
        });
    }
}
