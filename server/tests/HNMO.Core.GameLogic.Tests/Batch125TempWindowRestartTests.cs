// <copyright file="Batch125TempWindowRestartTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Actions.Crafting;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Verifies Batch 125 temporary-window restart guarantees: items lying in an open
/// Chaos Machine window (ingredients, result, and leftover items) are conserved across
/// hard stops via <see cref="StorageLayout.NoSlot"/> and restored on login, while
/// deferred saves (e.g., vault Zen) refuse to commit a partial save while a window is open.
/// </summary>
[TestFixture]
internal sealed class Batch125TempWindowRestartTests : ActionTestBase
{
    private const byte MixRecipeNumber = 3;
    private const int InitialBagZen = 1_000;
    private const int MixPrice = 100;
    private const int HighMaxMoney = 2_000_000_000;

    /// <summary>
    /// When the server stops while the Chaos Machine window is open before a mix,
    /// <see cref="Player.SaveProgressAfterMixAsync"/> persists all window items at
    /// <see cref="StorageLayout.NoSlot"/> alongside the inventory, and reloading the character
    /// and running <see cref="TemporaryStorageReturner.PlacePendingItemsOnLoginAsync"/> returns
    /// every ingredient and leftover item with zero loss, zero duplication, and zero stuck at
    /// <see cref="StorageLayout.NoSlot"/>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopWhileChaosWindowOpenBeforeMixPreservesAllIngredientsAndLeftoverAsync()
    {
        var (store, world, player, characterId, ingredientSerial, leftoverSerial, bagSerial) =
            await CreateChaosWindowScenarioAsync().ConfigureAwait(false);

        // Save while Chaos Machine window is open before the mix runs (attaches temp items at NoSlot).
        var saveAfterMix = typeof(Player).GetMethod("SaveProgressAfterMixAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.That(await ((ValueTask<bool>)saveAfterMix.Invoke(player, null)!).ConfigureAwait(false), Is.True);
        Assert.That(store.CompletedSaves, Is.EqualTo(1), "Pre-mix save with open window should commit.");

        // Simulate a hard stop: prevent any subsequent disconnect save from overwriting the snapshot.
        store.FailSavePredicate = _ => true;
        await player.DisposeAsync().ConfigureAwait(false);

        // Verify raw persisted snapshot kept all 3 serials, with window items at NoSlot.
        var reloadedCharacter = store.LoadCharacter(characterId, world.Configuration);
        var persistedBeforeLogin = reloadedCharacter.Inventory!.Items.ToList();
        var expectedSerials = new[] { bagSerial, ingredientSerial, leftoverSerial };

        Assert.Multiple(() =>
        {
            Assert.That(persistedBeforeLogin.Select(i => i.Serial), Is.EquivalentTo(expectedSerials), "Raw snapshot must conserve bag item, ingredient, and leftover item.");
            Assert.That(persistedBeforeLogin.Count(i => i.ItemSlot == StorageLayout.NoSlot), Is.EqualTo(2), "Both open-window items must be persisted with NoSlot.");
        });

        // Restart into a fresh world/player and run login recovery.
        store.FailSavePredicate = null;
        var restartWorld = CreateRestartWorld(store, world.Configuration);
        var (reloadedPlayer, _) = await restartWorld.EnterAsync(reloadedCharacter).ConfigureAwait(false);
        await using var reloadedScope = reloadedPlayer.ConfigureAwait(false);

        // Explicitly invoke login return as well to confirm idempotency.
        await TemporaryStorageReturner.PlacePendingItemsOnLoginAsync(reloadedPlayer).ConfigureAwait(false);

        var restoredItems = reloadedPlayer.Inventory!.ItemStorage.Items.ToList();
        Assert.Multiple(() =>
        {
            Assert.That(restoredItems, Has.Count.EqualTo(3), "All 3 items must be in inventory after restart.");
            Assert.That(restoredItems.Select(i => i.Serial).Distinct().Count(), Is.EqualTo(3), "No duplicate serials allowed.");
            Assert.That(restoredItems.Select(i => i.Serial), Is.EquivalentTo(expectedSerials), "Exact serials must be preserved across restart.");
            Assert.That(restoredItems.Any(i => i.ItemSlot == StorageLayout.NoSlot), Is.False, "No item may remain stuck at NoSlot after login return.");
        });
    }

    /// <summary>
    /// When the server stops right after <see cref="ItemCraftAction.MixItemsAsync"/> commits its
    /// post-mix save while the Chaos Machine window is still open, reloading the character and
    /// running login return restores the mix result and leftover item with zero loss, zero
    /// duplication, and zero items left at <see cref="StorageLayout.NoSlot"/>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopAfterChaosMixSaveWhileWindowStillOpenPreservesResultAndLeftoverAsync()
    {
        var (store, world, player, characterId, ingredientSerial, leftoverSerial, bagSerial) =
            await CreateChaosWindowScenarioAsync().ConfigureAwait(false);

        // Commit a real Chaos Goblin mix (SaveProgressAfterMixAsync runs while window is still open).
        await new ItemCraftAction().MixItemsAsync(player, MixRecipeNumber, 0).ConfigureAwait(false);
        Assert.That(store.CompletedSaves, Is.EqualTo(1), "MixItemsAsync must commit its save before returning.");

        // Capture the live result item from the still-open Chaos Machine window.
        // Note: SimpleItemCraftingHandler creates the result item with Serial == null until EnsureSerial() is called,
        // so we assert the exact result Definition + Id alongside the exact Serials of the bag and leftover items.
        var windowItems = player.TemporaryStorage!.Items.ToList();
        Assert.That(windowItems, Has.Count.EqualTo(2), "Result item and leftover item must both remain in the open window.");
        var resultItem = windowItems.Single(i => i.Serial != leftoverSerial);
        var resultDefNumber = resultItem.Definition!.Number;
        Assert.That(((Model.Item)resultItem).Id, Is.Not.EqualTo(Guid.Empty), "Result item must have a valid unique Id.");
        Assert.That(resultItem.Serial, Is.Null.Or.Not.EqualTo(ingredientSerial), "Result item must not reuse the consumed ingredient serial.");

        // Simulate a hard stop without closing the Chaos Machine window.
        store.FailSavePredicate = _ => true;
        await player.DisposeAsync().ConfigureAwait(false);

        // Verify raw persisted snapshot kept bag item, result, and leftover item (and consumed ingredient is gone).
        var reloadedCharacter = store.LoadCharacter(characterId, world.Configuration);
        var persistedBeforeLogin = reloadedCharacter.Inventory!.Items.ToList();

        Assert.Multiple(() =>
        {
            Assert.That(persistedBeforeLogin, Has.Count.EqualTo(3), "Raw post-mix snapshot must contain bag item, result, and leftover.");
            Assert.That(persistedBeforeLogin.Any(i => i.Serial == bagSerial), Is.True, "Bag item serial must survive.");
            Assert.That(persistedBeforeLogin.Any(i => i.Serial == leftoverSerial), Is.True, "Leftover window item serial must survive.");
            Assert.That(persistedBeforeLogin.Any(i => i.Definition?.Number == resultDefNumber && i.Serial != bagSerial && i.Serial != leftoverSerial), Is.True, "Mix result item must survive.");
            Assert.That(persistedBeforeLogin.Any(i => i.Serial == ingredientSerial), Is.False, "Consumed ingredient serial must not be resurrected.");
            Assert.That(persistedBeforeLogin.Count(i => i.ItemSlot == StorageLayout.NoSlot), Is.EqualTo(2), "Result and leftover must be persisted at NoSlot.");
        });

        // Restart into a fresh world/player and run login recovery.
        store.FailSavePredicate = null;
        var restartWorld = CreateRestartWorld(store, world.Configuration);
        var (reloadedPlayer, _) = await restartWorld.EnterAsync(reloadedCharacter).ConfigureAwait(false);
        await using var reloadedScope = reloadedPlayer.ConfigureAwait(false);

        await TemporaryStorageReturner.PlacePendingItemsOnLoginAsync(reloadedPlayer).ConfigureAwait(false);

        var restoredItems = reloadedPlayer.Inventory!.ItemStorage.Items.ToList();
        Assert.Multiple(() =>
        {
            Assert.That(restoredItems, Has.Count.EqualTo(3), "Bag item, mix result, and leftover item must all be in inventory.");
            Assert.That(restoredItems.Any(i => i.Serial == bagSerial), Is.True, "Bag item serial must survive login return.");
            Assert.That(restoredItems.Any(i => i.Serial == leftoverSerial), Is.True, "Leftover window item serial must survive login return.");
            Assert.That(restoredItems.Any(i => i.Definition?.Number == resultDefNumber && i.Serial != bagSerial && i.Serial != leftoverSerial), Is.True, "Mix result item must survive login return.");
            Assert.That(restoredItems.Any(i => i.ItemSlot == StorageLayout.NoSlot), Is.False, "No item may remain stuck at NoSlot after login return.");
            Assert.That(restoredItems.Any(i => i.Serial == ingredientSerial), Is.False, "Consumed ingredient must not reappear after login return.");
        });
    }

    /// <summary>
    /// While a live item is in <see cref="Player.TemporaryStorage"/> (e.g., an open Chaos Machine
    /// or trade window), calling <see cref="Player.TrySaveProgressAsync"/> with default
    /// <c>ignoreDefer: false</c> defers the save and returns <c>false</c> without committing
    /// a partial save (matching vault Zen handler rollback semantics).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VaultZenSaveWhileTempWindowOpenDefersAndLeavesStateUntouchedAsync()
    {
        var (store, world, player, characterId, ingredientSerial, leftoverSerial, bagSerial) =
            await CreateChaosWindowScenarioAsync().ConfigureAwait(false);

        var baselineZen = player.Money;
        var savesBefore = store.CompletedSaves;

        // Default TrySaveProgressAsync() (ignoreDefer: false) must defer while TemporaryStorage has items.
        var saveResult = await player.TrySaveProgressAsync().ConfigureAwait(false);

        var persisted = store.LoadCharacter(characterId, world.Configuration);
        Assert.Multiple(() =>
        {
            Assert.That(saveResult, Is.False, "TrySaveProgressAsync must return false (deferred) while TemporaryStorage is non-empty.");
            Assert.That(store.CompletedSaves, Is.EqualTo(savesBefore), "No partial save may commit while a temporary window is open.");
            Assert.That(persisted.Inventory!.Money, Is.EqualTo(baselineZen), "Persisted Zen must remain untouched.");
            Assert.That(persisted.Inventory.Items.Select(i => i.Serial), Is.EquivalentTo(new[] { bagSerial, ingredientSerial, leftoverSerial }), "Persisted items must remain untouched.");
        });

        // Prevent disconnect from modifying store during teardown.
        store.FailSavePredicate = _ => true;
        await player.DisposeAsync().ConfigureAwait(false);
    }

    private static PlayerWorld CreateRestartWorld(SharedCopyOnSaveStore store, Model.GameConfiguration configuration)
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

        return restartWorld;
    }

    private static async Task<(
        SharedCopyOnSaveStore Store,
        PlayerWorld World,
        Player Player,
        Guid CharacterId,
        Guid IngredientSerial,
        Guid LeftoverSerial,
        Guid BagSerial)> CreateChaosWindowScenarioAsync()
    {
        var store = new SharedCopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;

        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, Money = MixPrice };
        var recipe = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = MixRecipeNumber,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        };

        var inputKind = ModelBuilder.Definition();
        (inputKind.Group, inputKind.Number, inputKind.Width, inputKind.Height, inputKind.Name, inputKind.Value) = (12, 15, 1, 1, "Chaos", 0);
        inputKind.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(inputKind);

        var leftoverKind = ModelBuilder.Definition();
        (leftoverKind.Group, leftoverKind.Number, leftoverKind.Width, leftoverKind.Height, leftoverKind.Name, leftoverKind.Value) = (14, 14, 1, 1, "Soul", 0);
        leftoverKind.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(leftoverKind);

        var bagKind = ModelBuilder.Definition();
        (bagKind.Group, bagKind.Number, bagKind.Width, bagKind.Height, bagKind.Name, bagKind.Value) = (14, 16, 1, 1, "Life", 0);
        bagKind.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(bagKind);

        var resultKind = ModelBuilder.Definition();
        (resultKind.Group, resultKind.Number, resultKind.Width, resultKind.Height, resultKind.Name, resultKind.Value) = (14, 13, 1, 1, "Bless", 0);
        resultKind.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(resultKind);

        var requiredInput = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.Disappear,
        };
        requiredInput.PossibleItems.Add(inputKind);
        settings.RequiredItems.Add(requiredInput);

        var optionalLeftover = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 0,
            MaximumAmount = 1,
            SuccessResult = MixResult.StaysAsIs,
        };
        optionalLeftover.PossibleItems.Add(leftoverKind);
        settings.RequiredItems.Add(optionalLeftover);

        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = resultKind });

        var character = world.Character();
        character.Id = Guid.NewGuid();
        character.Name = "Batch125Crafter";
        character.Inventory!.Money = InitialBagZen;

        var ingredientItem = ModelBuilder.Item(inputKind);
        ingredientItem.Id = Guid.NewGuid();
        ingredientItem.Durability = 1;
        ingredientItem.Serial = Guid.NewGuid();
        ingredientItem.ItemSlot = Bag;
        var ingredientSerial = ingredientItem.Serial.Value;
        character.Inventory.Items.Add(ingredientItem);

        var leftoverItem = ModelBuilder.Item(leftoverKind);
        leftoverItem.Id = Guid.NewGuid();
        leftoverItem.Durability = 1;
        leftoverItem.Serial = Guid.NewGuid();
        leftoverItem.ItemSlot = (byte)(Bag + 1);
        var leftoverSerial = leftoverItem.Serial.Value;
        character.Inventory.Items.Add(leftoverItem);

        var bagItem = ModelBuilder.Item(bagKind);
        bagItem.Id = Guid.NewGuid();
        bagItem.Durability = 1;
        bagItem.Serial = Guid.NewGuid();
        bagItem.ItemSlot = (byte)(Bag + 2);
        var bagSerial = bagItem.Serial.Value;
        character.Inventory.Items.Add(bagItem);

        store.SeedCharacter(character);

        var liveCharacter = store.LoadCharacter(character.Id, world.Configuration);
        var (player, _) = await world.EnterAsync(liveCharacter).ConfigureAwait(false);
        store.WatchPlayer(player);

        var machine = new NonPlayerCharacter(
            new Model.MonsterSpawnArea(),
            new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.ChaosMachine, Number = 238, Designation = "ChaosGoblin" },
            world.FirstMap)
        {
            Position = new Point(101, 100),
        };
        machine.Definition.ItemCraftings.Add(recipe);

        await new TalkNpcAction().TalkToNpcAsync(player, machine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, (byte)(Bag + 1), Storages.Inventory, 1, Storages.ChaosMachine).ConfigureAwait(false);

        return (store, world, player, character.Id, ingredientSerial, leftoverSerial, bagSerial);
    }
}
