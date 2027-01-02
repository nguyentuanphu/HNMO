// <copyright file="Batch128FullBagAndTradeMoveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Properties;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 128 lifecycle tests covering full-bag Chaos Machine recovery on warp, death,
/// and disconnect (with immediate EN/VI player notification and restart verification),
/// plus a real <see cref="Player.WarpToAsync(ExitGate)"/> call during an open trade.
/// </summary>
[TestFixture]
internal sealed class Batch128FullBagAndTradeMoveTests
{
    private const byte BagStart = 12;
    private const int BagSlotCount = 64;
    private const int InitialZen = 5_000;
    private const uint OfferedZen = 1_250;
    private const int HighMaxMoney = 2_000_000_000;

    /// <summary>
    /// Warping out of an open Chaos Machine window with a full bag notifies the player in
    /// English immediately, persists the unplaced item at <see cref="StorageLayout.NoSlot"/>
    /// with zero loss or duplication, and returns the exact serial on login once a slot is freed.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MixWindowFullBagOnWarpNotifiesPlayerAndReturnsOnRestartAsync()
    {
        var scenario = await CreateFullBagChaosScenarioAsync("FullBagWarp").ConfigureAwait(false);
        var (store, world, player, views, characterId, targetSerial, allSerials) = scenario;
        views.TakeLog();

        var warped = await player.WarpToAsync(PlayerWorld.Gate(world.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await Task.Delay(25).ConfigureAwait(false);

        var messages = views.TakeLog();
        var afterWarp = store.LoadCharacter(characterId, world.Configuration);
        var itemsAfterWarp = afterWarp.Inventory!.Items.ToList();

        Assert.Multiple(() =>
        {
            Assert.That(warped, Is.True, "Warp from open Chaos Machine window should succeed.");
            Assert.That(player.OpenedNpc, Is.Null, "OpenedNpc must be cleared on warp.");
            Assert.That(player.TemporaryStorage!.Items, Is.Empty, "TemporaryStorage must be empty after warp.");
            Assert.That(messages.Any(m => m.Contains(TemporaryStorageReturner.FullBagSafeKeepMessageEn, StringComparison.Ordinal)), Is.True, "Player must be notified immediately in English when an item is queued at NoSlot.");
            Assert.That(itemsAfterWarp, Has.Count.EqualTo(allSerials.Count), "No item may be lost or duplicated after full-bag warp.");
            Assert.That(itemsAfterWarp.Select(i => i.Serial), Is.EquivalentTo(allSerials), "Exact serials must be persisted after full-bag warp.");
            Assert.That(itemsAfterWarp.Single(i => i.Serial == targetSerial).ItemSlot, Is.EqualTo(StorageLayout.NoSlot), "Unplaced mix item must be persisted at NoSlot.");
        });

        await player.DisconnectAsync().ConfigureAwait(false);
        await AssertReturnsOnRestartAsync(store, world.Configuration, characterId, targetSerial, allSerials).ConfigureAwait(false);
    }

    /// <summary>
    /// Dying with an open Chaos Machine window and a full bag notifies the player in Vietnamese
    /// immediately, persists the unplaced item at <see cref="StorageLayout.NoSlot"/> with zero
    /// loss or duplication, and returns the exact serial on login once a slot is freed.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MixWindowFullBagOnDeathNotifiesPlayerAndReturnsOnRestartAsync()
    {
        var scenario = await CreateFullBagChaosScenarioAsync("FullBagDeath").ConfigureAwait(false);
        var (store, world, player, views, characterId, targetSerial, allSerials) = scenario;
        var previousCulture = PlayerMessage.Culture;
        PlayerMessage.Culture = CultureInfo.GetCultureInfo("vi");
        try
        {
            views.TakeLog();

            await player.KillInstantlyAsync().ConfigureAwait(false);
            Assert.That(player.IsAlive, Is.False);

            Assert.That(
                () => player.OpenedNpc is null
                    && player.BackupInventory is null
                    && player.TemporaryStorage!.Items.Count == 0,
                Is.True.After(5000, 10),
                "Death must close the Chaos Machine window and drain TemporaryStorage.");

            List<string> messages = [];
            Assert.That(
                () =>
                {
                    messages.AddRange(views.TakeLog());
                    return messages.Any(m => m.Contains(TemporaryStorageReturner.FullBagSafeKeepMessageVi, StringComparison.Ordinal));
                },
                Is.True.After(5000, 10),
                () => $"Player must be notified immediately in Vietnamese when an item is queued at NoSlot on death. Got: [{string.Join(" | ", messages)}]");
            var livePending = player.Inventory!.ItemStorage.Items.SingleOrDefault(i => i.Serial == targetSerial);

            Assert.Multiple(() =>
            {
                Assert.That(livePending, Is.Not.Null, "Queued mix item must remain attached to inventory.");
                Assert.That(livePending!.ItemSlot, Is.EqualTo(StorageLayout.NoSlot), "Unplaced mix item must be at NoSlot after full-bag death.");
            });
        }
        finally
        {
            PlayerMessage.Culture = previousCulture;
        }

        await player.DisconnectAsync().ConfigureAwait(false);

        var persisted = store.LoadCharacter(characterId, world.Configuration).Inventory!.Items.ToList();
        Assert.Multiple(() =>
        {
            Assert.That(persisted, Has.Count.EqualTo(allSerials.Count), "No item may be lost or duplicated after death save.");
            Assert.That(persisted.Select(i => i.Serial), Is.EquivalentTo(allSerials));
            Assert.That(persisted.Single(i => i.Serial == targetSerial).ItemSlot, Is.EqualTo(StorageLayout.NoSlot));
        });

        await AssertReturnsOnRestartAsync(store, world.Configuration, characterId, targetSerial, allSerials).ConfigureAwait(false);
    }

    /// <summary>
    /// Disconnecting with an open Chaos Machine window and a full bag persists the unplaced item
    /// at <see cref="StorageLayout.NoSlot"/> with zero loss or duplication, and returns the exact
    /// serial to the bag on login once a slot is freed.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MixWindowFullBagOnDisconnectPersistsNoSlotAndReturnsOnRestartAsync()
    {
        var scenario = await CreateFullBagChaosScenarioAsync("FullBagLeave").ConfigureAwait(false);
        var (store, world, player, _, characterId, targetSerial, allSerials) = scenario;

        await player.DisconnectAsync().ConfigureAwait(false);

        var persisted = store.LoadCharacter(characterId, world.Configuration).Inventory!.Items.ToList();
        Assert.Multiple(() =>
        {
            Assert.That(persisted, Has.Count.EqualTo(allSerials.Count), "No item may be lost or duplicated on full-bag disconnect.");
            Assert.That(persisted.Select(i => i.Serial), Is.EquivalentTo(allSerials), "Exact serials must persist across disconnect.");
            Assert.That(persisted.Single(i => i.Serial == targetSerial).ItemSlot, Is.EqualTo(StorageLayout.NoSlot), "Unplaced mix item must persist at NoSlot.");
        });

        await AssertReturnsOnRestartAsync(store, world.Configuration, characterId, targetSerial, allSerials).ConfigureAwait(false);
    }

    /// <summary>
    /// A real <see cref="Player.WarpToAsync(ExitGate)"/> call during an open trade (as used by events
    /// and GM teleports) cancels the trade first, returns offered items and Zen to both sides, saves
    /// the cancelled state before moving, and completes the warp cleanly.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenTradeRealWarpByEventOrGmCancelsSavesAndWarpsAsync()
    {
        var store = new SharedCopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;

        var itemDef = ModelBuilder.Definition();
        (itemDef.Width, itemDef.Height, itemDef.Name) = (1, 1, "TradeGem");
        itemDef.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(itemDef);

        var traderChar = world.Character();
        traderChar.Id = Guid.NewGuid();
        traderChar.Name = "Trader";
        traderChar.Inventory!.Money = InitialZen;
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
        partnerChar.Name = "Partner";
        partnerChar.Inventory!.Money = 50_000;
        var partnerOffered = ModelBuilder.Item(itemDef);
        partnerOffered.Id = Guid.NewGuid();
        partnerOffered.Durability = 1;
        partnerOffered.Serial = Guid.NewGuid();
        partnerOffered.ItemSlot = BagStart;
        var partnerSerial = partnerOffered.Serial.Value;
        partnerChar.Inventory.Items.Add(partnerOffered);
        store.SeedCharacter(partnerChar);

        var (trader, _) = await world.EnterAsync(store.LoadCharacter(traderChar.Id, world.Configuration)).ConfigureAwait(false);
        await using var traderScope = trader.ConfigureAwait(false);
        var (partner, _) = await world.EnterAsync(store.LoadCharacter(partnerChar.Id, world.Configuration)).ConfigureAwait(false);
        await using var partnerScope = partner.ConfigureAwait(false);
        store.WatchPlayer(trader);
        store.WatchPlayer(partner);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(trader, partner).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        Assert.That(trader.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));

        await new MoveItemAction().MoveItemAsync(trader, BagStart, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(partner, BagStart, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(trader, OfferedZen).ConfigureAwait(false);

        var savesBeforeWarp = store.CompletedSaves;

        // Execute a real WarpToAsync move directly (as GameMasterActions and events do, bypassing WarpRules).
        var warped = await trader.WarpToAsync(PlayerWorld.Gate(world.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);
        Assert.That(warped, Is.True, "WarpToAsync must cancel the open trade, save, and then warp.");
        await trader.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(trader.CurrentMap, Is.SameAs(world.SecondMap), "Player must arrive on the destination map.");
            Assert.That(trader.TradeSession, Is.Null, "Trader TradeSession must be cleared before warping.");
            Assert.That(partner.TradeSession, Is.Null, "Partner TradeSession must be cleared before warping.");
            Assert.That(trader.TemporaryStorage!.Items, Is.Empty, "Trader TemporaryStorage must be empty after cancel.");
            Assert.That(partner.TemporaryStorage!.Items, Is.Empty, "Partner TemporaryStorage must be empty after cancel.");
            Assert.That(trader.Inventory!.ItemStorage.Items.Select(i => i.Serial), Is.EqualTo(new[] { offeredSerial }), "Trader item serial must return with zero loss or duplication.");
            Assert.That(partner.Inventory!.ItemStorage.Items.Select(i => i.Serial), Is.EqualTo(new[] { partnerSerial }), "Partner item serial must return with zero loss or duplication.");
            Assert.That(trader.Inventory.ItemStorage.Money, Is.EqualTo(InitialZen), "Trader full Zen must be restored.");
            Assert.That(trader.TradingMoney, Is.EqualTo(0), "Trader TradingMoney must reset to zero.");
            Assert.That(store.CompletedSaves, Is.GreaterThanOrEqualTo(savesBeforeWarp + 2), "Both sides must be saved when the trade is cancelled before warping.");
            Assert.That(store.GetCommittedSnapshot(traderChar.Id)!.Money, Is.EqualTo(InitialZen), "Committed snapshot for trader must reflect restored full Zen.");
        });
    }

    private static async Task<(
        SharedCopyOnSaveStore Store,
        PlayerWorld World,
        Player Player,
        PlayerViews Views,
        Guid CharacterId,
        Guid TargetSerial,
        List<Guid> AllSerials)> CreateFullBagChaosScenarioAsync(string name)
    {
        var store = new SharedCopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;

        var gemDef = ModelBuilder.Definition();
        (gemDef.Width, gemDef.Height, gemDef.Name) = (1, 1, "UnitGem");
        gemDef.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(gemDef);

        var character = world.Character();
        character.Id = Guid.NewGuid();
        character.Name = name;
        character.Inventory!.Money = InitialZen;

        var targetItem = ModelBuilder.Item(gemDef);
        targetItem.Id = Guid.NewGuid();
        targetItem.Durability = 1;
        targetItem.Serial = Guid.NewGuid();
        targetItem.ItemSlot = BagStart;
        var targetSerial = targetItem.Serial.Value;
        character.Inventory.Items.Add(targetItem);

        var allSerials = new List<Guid>(BagSlotCount + 1) { targetSerial };
        store.SeedCharacter(character);

        var liveCharacter = store.LoadCharacter(character.Id, world.Configuration);
        var (player, views) = await world.EnterAsync(liveCharacter).ConfigureAwait(false);
        store.WatchPlayer(player);

        var machine = new NonPlayerCharacter(
            new Model.MonsterSpawnArea(),
            new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.ChaosMachine, Number = 238, Designation = "ChaosGoblin" },
            world.FirstMap)
        {
            Position = new Point(101, 100),
        };

        await new TalkNpcAction().TalkToNpcAsync(player, machine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, BagStart, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(player.TemporaryStorage!.Items.Select(i => i.Serial), Is.EqualTo(new[] { targetSerial }));

        // Fill every single slot of the main bag (slots 12..75), including the slot the mix item came from.
        for (var slot = BagStart; slot < BagStart + BagSlotCount; slot++)
        {
            var filler = ModelBuilder.Item(gemDef);
            filler.Id = Guid.NewGuid();
            filler.Durability = 1;
            filler.Serial = Guid.NewGuid();
            filler.ItemSlot = (byte)slot;
            allSerials.Add(filler.Serial.Value);
            Assert.That(await player.Inventory!.AddItemAsync((byte)slot, filler).ConfigureAwait(false), Is.True, $"Bag slot {slot} must fill cleanly.");
        }

        return (store, world, player, views, character.Id, targetSerial, allSerials);
    }

    private static async Task AssertReturnsOnRestartAsync(
        SharedCopyOnSaveStore store,
        Model.GameConfiguration configuration,
        Guid characterId,
        Guid targetSerial,
        List<Guid> allSerials)
    {
        var restartWorld = new PlayerWorld { PersistenceContextProvider = store.Provider };
        restartWorld.Configuration.MaximumInventoryMoney = HighMaxMoney;
        foreach (var itemDef in configuration.Items)
        {
            if (!restartWorld.Configuration.Items.Contains(itemDef))
            {
                restartWorld.Configuration.Items.Add(itemDef);
            }
        }

        var reloadedCharacter = store.LoadCharacter(characterId, restartWorld.Configuration);
        var (reloadedPlayer, _) = await restartWorld.EnterAsync(reloadedCharacter).ConfigureAwait(false);
        await using var reloadedScope = reloadedPlayer.ConfigureAwait(false);

        // Bag is still full on login, so the pending item stays safely at NoSlot.
        Assert.That(
            reloadedPlayer.Inventory!.ItemStorage.Items.Single(i => i.Serial == targetSerial).ItemSlot,
            Is.EqualTo(StorageLayout.NoSlot),
            "Pending item must stay at NoSlot while the bag is still full on login.");

        // Free 1 bag slot and rerun login recovery.
        var freedItem = reloadedPlayer.Inventory.GetItem(BagStart)!;
        var freedSerial = freedItem.Serial!.Value;
        await reloadedPlayer.Inventory.RemoveItemAsync(freedItem).ConfigureAwait(false);

        var placed = await TemporaryStorageReturner.PlacePendingItemsOnLoginAsync(reloadedPlayer).ConfigureAwait(false);
        var finalItems = reloadedPlayer.Inventory.ItemStorage.Items.ToList();
        var returnedItem = finalItems.Single(i => i.Serial == targetSerial);
        var expectedRemaining = allSerials.Where(s => s != freedSerial).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(placed, Is.EqualTo(1), "Exactly one pending item must be placed once space is freed.");
            Assert.That(returnedItem.ItemSlot, Is.InRange(BagStart, BagStart + BagSlotCount - 1), "Returned item must occupy a real bag slot.");
            Assert.That(finalItems.Any(i => i.ItemSlot == StorageLayout.NoSlot), Is.False, "No item may remain stuck at NoSlot after login return.");
            Assert.That(finalItems.Select(i => i.Serial), Is.EquivalentTo(expectedRemaining), "Zero items may be lost or duplicated across restart.");
        });
    }
}
