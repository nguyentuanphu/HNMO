// <copyright file="Batch54Group1ATests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Deterministic regression tests for Batch #54 Group 1A (Items 1, 2, and 3).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch54Group1ATests
{
    private ISharedAccountStore? _previousStore;

    /// <summary>Captures the previous shared account store before each test.</summary>
    [SetUp]
    public void SetUp() => this._previousStore = SharedAccountStore.Current;

    /// <summary>Restores the previous shared account store after each test.</summary>
    [TearDown]
    public void TearDown() => SharedAccountStore.Current = this._previousStore;

    /// <summary>
    /// Point 4 (Item 1): Two real <see cref="ItemCraftAction.MixItemsAsync"/> calls in a row without closing the window,
    /// followed by a second real forced save (<c>ignoreDefer: true</c>), keep every crafted result and leftover item
    /// inside the committed snapshot at <see cref="StorageLayout.NoSlot"/> without losing any item.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item1_TwoConsecutiveRealCraftsWithoutClosingAndSecondSavePreserveAllItemsAsync()
    {
        var snapshots = new List<(int Money, List<(Item Item, byte Slot)> Items)>();
        Player? activePlayer = null;
        var world = new PlayerWorld();
        world.PersistenceContextProvider = HookProvider.Create(
            onSave: () =>
            {
                if (activePlayer?.SelectedCharacter?.Inventory is { } inv)
                {
                    snapshots.Add((inv.Money, inv.Items.Select(i => (i, i.ItemSlot)).ToList()));
                }

                return true;
            });

        var inputDef = CreateDef(12, 15, "Jewel of Chaos");
        var outputDef = CreateDef(12, 1, "Wings of Heaven");

        var settings = new Model.SimpleCraftingSettings
        {
            Id = Guid.NewGuid(),
            Money = 100_000,
            SuccessPercent = 100,
            MaximumSuccessPercent = 100,
            ResultItemSelect = ResultItemSelection.All,
        };
        var reqInput = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.Disappear,
            FailResult = MixResult.Disappear,
        };
        reqInput.PossibleItems.Add(inputDef);
        settings.RequiredItems.Add(reqInput);
        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = outputDef });

        var crafting = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = 89,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        };

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 238, NpcWindow = NpcWindow.ChaosMachine };
        npcDef.ItemCraftings.Add(crafting);

        var (player, _) = await world.EnterAsync(CreateNamedCharacter(world, "MixTwice")).ConfigureAwait(false);
        activePlayer = player;
        await using var dp = player.ConfigureAwait(false);

        player.Inventory!.ItemStorage.Money = 1_000_000;
        var input1 = CreateItem(12, inputDef);
        var input2 = CreateItem(13, inputDef);
        Assert.That(await player.Inventory.AddItemAsync(12, input1).ConfigureAwait(false), Is.True);
        Assert.That(await player.Inventory.AddItemAsync(13, input2).ConfigureAwait(false), Is.True);

        var npc = CreateNpc(world.FirstMap, npcDef, player.Position);
        await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        snapshots.Clear();
        var craftAction = new ItemCraftAction();
        var saveMix = typeof(Player).GetMethod("SaveProgressAfterMixAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await craftAction.MixItemsAsync(player, 89, 0).ConfigureAwait(false);
        var result1 = player.TemporaryStorage!.Items.Single(x => x.Definition == outputDef);
        var result1Slot = result1.ItemSlot;

        // Force a real second save while result1 is still inside the open crafting window.
        Assert.That(await ((ValueTask<bool>)saveMix.Invoke(player, null)!).ConfigureAwait(false), Is.True);
        Assert.That(snapshots[^1].Items, Has.Some.Matches<(Item Item, byte Slot)>(x => ReferenceEquals(x.Item, result1) && x.Slot == StorageLayout.NoSlot));

        // Move result1 to bag slot 14 and run mix #2 without closing the Chaos Machine window.
        await new MoveItemAction().MoveItemAsync(player, result1Slot, Storages.ChaosMachine, 14, Storages.Inventory).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 13, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        await craftAction.MixItemsAsync(player, 89, 0).ConfigureAwait(false);
        var result2 = player.TemporaryStorage.Items.Single(x => x.Definition == outputDef);

        // Force another real save while result2 is still inside the open crafting window and result1 is in bag slot 14.
        Assert.That(await ((ValueTask<bool>)saveMix.Invoke(player, null)!).ConfigureAwait(false), Is.True);

        Assert.That(snapshots, Has.Count.GreaterThanOrEqualTo(4));
        var finalSnapshot = snapshots[^1];
        Assert.Multiple(() =>
        {
            Assert.That(finalSnapshot.Money, Is.EqualTo(800_000));
            Assert.That(finalSnapshot.Items, Has.Some.Matches<(Item Item, byte Slot)>(x => ReferenceEquals(x.Item, result1) && x.Slot == 14));
            Assert.That(finalSnapshot.Items, Has.Some.Matches<(Item Item, byte Slot)>(x => ReferenceEquals(x.Item, result2) && x.Slot == StorageLayout.NoSlot));
        });
    }

    /// <summary>
    /// Item 1: After a mix at any crafting NPC, <c>ItemCraftAction.MixItemsAsync</c> persists the bag (consumed items removed),
    /// deducted Zen fee, crafted result, and leftover items together in the same save using <see cref="StorageLayout.NoSlot"/>,
    /// while leaving the live temporary crafting window unchanged.
    /// </summary>
    /// <param name="window">The crafting NPC window kind.</param>
    /// <param name="npcNumber">The NPC definition number.</param>
    /// <returns>The task.</returns>
    [TestCase(NpcWindow.ChaosMachine, 238)]
    [TestCase(NpcWindow.PetTrainer, 226)]
    [TestCase(NpcWindow.ElphisRefinery, 368)]
    public async Task Item1_MixSavePersistsResultAndLeftoverItemsAtomicallyWithBagAndFeeAsync(NpcWindow window, short npcNumber)
    {
        var snapshots = new List<(int Money, List<(Item Item, byte Slot)> Items)>();
        Player? activePlayer = null;
        var world = new PlayerWorld();
        world.PersistenceContextProvider = HookProvider.Create(
            onSave: () =>
            {
                if (activePlayer?.SelectedCharacter?.Inventory is { } inv)
                {
                    snapshots.Add((inv.Money, inv.Items.Select(i => (i, i.ItemSlot)).ToList()));
                }

                return true;
            });

        var inputDef = CreateDef(12, 15, "Jewel of Chaos");
        var leftoverDef = CreateDef(14, 13, "Jewel of Bless");
        var outputDef = CreateDef(12, 1, "Wings of Heaven");

        var settings = new Model.SimpleCraftingSettings
        {
            Id = Guid.NewGuid(),
            Money = 250_000,
            SuccessPercent = 100,
            MaximumSuccessPercent = 100,
            ResultItemSelect = ResultItemSelection.All,
        };
        var reqInput = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.Disappear,
            FailResult = MixResult.Disappear,
        };
        reqInput.PossibleItems.Add(inputDef);
        var reqLeftover = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.StaysAsIs,
            FailResult = MixResult.StaysAsIs,
        };
        reqLeftover.PossibleItems.Add(leftoverDef);
        settings.RequiredItems.Add(reqInput);
        settings.RequiredItems.Add(reqLeftover);
        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = outputDef });

        var crafting = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = 88,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        };

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = npcNumber, NpcWindow = window };
        npcDef.ItemCraftings.Add(crafting);

        var (player, _) = await world.EnterAsync(CreateNamedCharacter(world, "MixTester")).ConfigureAwait(false);
        activePlayer = player;
        await using var dp = player.ConfigureAwait(false);

        player.Inventory!.ItemStorage.Money = 1_000_000;
        var inputItem = CreateItem(12, inputDef);
        var leftoverItem = CreateItem(13, leftoverDef);
        Assert.That(await player.Inventory.AddItemAsync(12, inputItem).ConfigureAwait(false), Is.True);
        Assert.That(await player.Inventory.AddItemAsync(13, leftoverItem).ConfigureAwait(false), Is.True);

        var npc = CreateNpc(world.FirstMap, npcDef, player.Position);
        await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 13, Storages.Inventory, 1, Storages.ChaosMachine).ConfigureAwait(false);

        snapshots.Clear();
        await new ItemCraftAction().MixItemsAsync(player, 88, 0).ConfigureAwait(false);

        Assert.That(snapshots, Has.Count.EqualTo(1));
        var (committedMoney, committedItems) = snapshots[0];
        var resultItem = player.TemporaryStorage!.Items.Single(x => x.Definition == outputDef);
        var resultSlot = resultItem.ItemSlot;
        var leftoverSlot = leftoverItem.ItemSlot;

        Assert.Multiple(() =>
        {
            Assert.That(committedMoney, Is.EqualTo(750_000));
            Assert.That(committedItems.Select(x => x.Item), Does.Not.Contain(inputItem));
            Assert.That(committedItems, Has.Some.Matches<(Item Item, byte Slot)>(x => ReferenceEquals(x.Item, resultItem) && x.Slot == StorageLayout.NoSlot));
            Assert.That(committedItems, Has.Some.Matches<(Item Item, byte Slot)>(x => ReferenceEquals(x.Item, leftoverItem) && x.Slot == StorageLayout.NoSlot));

            // Live crafting window keeps exact items at their window slots; Inventory does not hold NoSlot rows.
            Assert.That(player.TemporaryStorage.GetItem(resultSlot), Is.SameAs(resultItem));
            Assert.That(player.TemporaryStorage.GetItem(leftoverSlot), Is.SameAs(leftoverItem));
            Assert.That(player.SelectedCharacter!.Inventory!.Items, Does.Not.Contain(resultItem));
            Assert.That(player.SelectedCharacter.Inventory.Items, Does.Not.Contain(leftoverItem));
        });

        // Simulate hard stop and re-login from the committed snapshot.
        var recoveredChar = CreateNamedCharacter(world, "MixTester");
        foreach (var (item, slot) in committedItems)
        {
            item.ItemSlot = slot;
            recoveredChar.Inventory!.Items.Add(item);
        }

        var (relogged, _) = await world.EnterAsync(recoveredChar).ConfigureAwait(false);
        await using var dr = relogged.ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(relogged.Inventory!.Items, Does.Contain(resultItem));
            Assert.That(relogged.Inventory!.Items, Does.Contain(leftoverItem));
            Assert.That(relogged.Inventory!.Items, Does.Not.Contain(inputItem));
        });
    }

    /// <summary>
    /// Item 1: Even when <c>SaveChangesAsync</c> returns <c>false</c> or throws during a mix save,
    /// shadow-attached items are removed from <c>Inventory.ItemStorage.Items</c> and their window slots are restored.
    /// </summary>
    /// <param name="shouldThrow">When <c>true</c>, throws an exception; otherwise returns <c>false</c>.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task Item1_MixSaveRestoresWindowSlotsAndCleansInventoryWhenSaveFailsAsync(bool shouldThrow)
    {
        var sawBothNoSlot = false;
        Player? activePlayer = null;
        Item? inputItem = null;
        Item? leftoverItem = null;
        var world = new PlayerWorld();
        var outputDef = CreateDef(12, 1, "Wings of Heaven");
        world.PersistenceContextProvider = HookProvider.Create(
            onSave: () =>
            {
                if (activePlayer?.SelectedCharacter?.Inventory is { } inv && activePlayer.TemporaryStorage is { } temp)
                {
                    var result = temp.Items.FirstOrDefault(x => x.Definition == outputDef);
                    sawBothNoSlot = result is not null
                        && leftoverItem is not null
                        && inv.Items.Any(i => ReferenceEquals(i, result) && i.ItemSlot == StorageLayout.NoSlot)
                        && inv.Items.Any(i => ReferenceEquals(i, leftoverItem) && i.ItemSlot == StorageLayout.NoSlot);
                }

                if (shouldThrow)
                {
                    throw new InvalidOperationException("Simulated pre-commit failure.");
                }

                return false;
            });

        var inputDef = CreateDef(12, 15, "Jewel of Chaos");
        var leftoverDef = CreateDef(14, 13, "Jewel of Bless");
        var settings = new Model.SimpleCraftingSettings
        {
            Id = Guid.NewGuid(),
            Money = 100_000,
            SuccessPercent = 100,
            MaximumSuccessPercent = 100,
            ResultItemSelect = ResultItemSelection.All,
        };
        var reqInput = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.Disappear,
            FailResult = MixResult.Disappear,
        };
        reqInput.PossibleItems.Add(inputDef);
        var reqLeftover = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.StaysAsIs,
            FailResult = MixResult.StaysAsIs,
        };
        reqLeftover.PossibleItems.Add(leftoverDef);
        settings.RequiredItems.Add(reqInput);
        settings.RequiredItems.Add(reqLeftover);
        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = outputDef });

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 238, NpcWindow = NpcWindow.ChaosMachine };
        npcDef.ItemCraftings.Add(new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = 89,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        });

        var (player, _) = await world.EnterAsync(CreateNamedCharacter(world, "FailCrafter")).ConfigureAwait(false);
        activePlayer = player;
        await using var dp = player.ConfigureAwait(false);

        player.Inventory!.ItemStorage.Money = 500_000;
        inputItem = CreateItem(12, inputDef);
        leftoverItem = CreateItem(13, leftoverDef);
        Assert.That(await player.Inventory.AddItemAsync(12, inputItem).ConfigureAwait(false), Is.True);
        Assert.That(await player.Inventory.AddItemAsync(13, leftoverItem).ConfigureAwait(false), Is.True);

        var npc = CreateNpc(world.FirstMap, npcDef, player.Position);
        await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 13, Storages.Inventory, 1, Storages.ChaosMachine).ConfigureAwait(false);

        await new ItemCraftAction().MixItemsAsync(player, 89, 0).ConfigureAwait(false);

        var resultItem = player.TemporaryStorage!.Items.Single(x => x.Definition == outputDef);
        Assert.Multiple(() =>
        {
            Assert.That(sawBothNoSlot, Is.True);
            Assert.That(resultItem.ItemSlot, Is.Not.EqualTo(StorageLayout.NoSlot));
            Assert.That(leftoverItem.ItemSlot, Is.Not.EqualTo(StorageLayout.NoSlot));
            Assert.That(player.TemporaryStorage.GetItem(resultItem.ItemSlot), Is.SameAs(resultItem));
            Assert.That(player.TemporaryStorage.GetItem(leftoverItem.ItemSlot), Is.SameAs(leftoverItem));
            Assert.That(player.SelectedCharacter!.Inventory!.Items, Does.Not.Contain(resultItem));
            Assert.That(player.SelectedCharacter.Inventory.Items, Does.Not.Contain(leftoverItem));
        });
    }

    /// <summary>
    /// Item 1: Closing any crafting NPC dialog schedules the post-close save (not only Chaos Goblin #238).
    /// </summary>
    /// <param name="window">The NPC window kind.</param>
    /// <param name="npcNumber">The NPC definition number.</param>
    /// <param name="expectDelayedSave">Whether closing this NPC must schedule a save.</param>
    /// <returns>The task.</returns>
    [TestCase(NpcWindow.ChaosMachine, 238, true)]
    [TestCase(NpcWindow.PetTrainer, 226, true)]
    [TestCase(NpcWindow.ElphisRefinery, 368, true)]
    [TestCase(NpcWindow.SeedMaster, 452, true)]
    [TestCase(NpcWindow.NpcDialog, 250, false)]
    public async Task Item1_CloseNpcDialogSchedulesSaveForEveryCraftingNpcNotOnlyChaosGoblinAsync(NpcWindow window, short npcNumber, bool expectDelayedSave)
    {
        var saveCalls = 0;
        var world = new PlayerWorld();
        world.PersistenceContextProvider = HookProvider.Create(onSave: () =>
        {
            saveCalls++;
            return true;
        });

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = npcNumber, NpcWindow = window };
        var npc = CreateNpc(world.FirstMap, npcDef, player.Position);
        await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        saveCalls = 0;
        var closing = new CloseNpcDialogAction().CloseNpcDialogAsync(player).AsTask();
        Assert.That(closing.IsCompleted, Is.EqualTo(!expectDelayedSave));

        if (expectDelayedSave)
        {
            Assert.That(saveCalls, Is.Zero);
            world.Clock.Advance(1000);
        }

        await closing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(saveCalls, Is.EqualTo(expectDelayedSave ? 1 : 0));
    }

    /// <summary>
    /// Item 2: Warping away while a crafting NPC window holds items returns them to the bag and persists the returned state.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item2_WarpFromCraftingNpcReturnsTemporaryItemsAndPersistsThemAsync()
    {
        var savedItems = new List<Item>();
        var saveCount = 0;
        Player? activePlayer = null;
        var world = new PlayerWorld();
        world.PersistenceContextProvider = HookProvider.Create(onSave: () =>
        {
            saveCount++;
            savedItems.Clear();
            if (activePlayer?.SelectedCharacter?.Inventory is { } inv)
            {
                savedItems.AddRange(inv.Items);
            }

            return true;
        });

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        activePlayer = player;
        await using var dp = player.ConfigureAwait(false);

        var item = CreateItem(12, CreateDef(12, 15, "Jewel of Chaos"));
        Assert.That(await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false), Is.True);

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 238, NpcWindow = NpcWindow.ChaosMachine };
        var npc = CreateNpc(world.FirstMap, npcDef, player.Position);
        await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        saveCount = 0;
        savedItems.Clear();
        var gate = PlayerWorld.Gate(world.SecondMap, 100, 100, 102, 102);
        Assert.That(await player.WarpToAsync(gate).ConfigureAwait(false), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.BackupInventory, Is.Null);
            Assert.That(player.TemporaryStorage!.Items, Is.Empty);
            Assert.That(player.Inventory.GetItem(12), Is.SameAs(item));
            Assert.That(saveCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(savedItems, Does.Contain(item));
        });
    }

    /// <summary>
    /// Item 2: Warping via <see cref="TeleportNpcPlugIn"/> while crafting items sit in <c>TemporaryStorage</c>
    /// returns and saves the items identically whether <c>CloseAfterWarp</c> is enabled or disabled.
    /// </summary>
    /// <param name="closeAfterWarp">Whether <c>CloseAfterWarp</c> is enabled.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task Item2_TeleportNpcPlugInReturnsAndSavesItemsOnWarpAsync(bool closeAfterWarp)
    {
        var savedItems = new List<Item>();
        var saveCount = 0;
        Player? activePlayer = null;
        var world = new PlayerWorld();
        world.PersistenceContextProvider = HookProvider.Create(onSave: () =>
        {
            saveCount++;
            savedItems.Clear();
            if (activePlayer?.SelectedCharacter?.Inventory is { } inv)
            {
                savedItems.AddRange(inv.Items);
            }

            return true;
        });

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        activePlayer = player;
        await using var dp = player.ConfigureAwait(false);

        var item = CreateItem(13, CreateDef(14, 14, "Jewel of Soul"));
        Assert.That(await player.Inventory!.AddItemAsync(13, item).ConfigureAwait(false), Is.True);

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 368, NpcWindow = NpcWindow.ElphisRefinery };
        var npc = CreateNpc(world.FirstMap, npcDef, player.Position);
        await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 13, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        saveCount = 0;
        savedItems.Clear();
        world.Configuration.Maps.Add(world.SecondMap.Definition);
        var plugIn = new TeleportNpcPlugIn
        {
            Configuration = new TeleportNpcConfiguration
            {
                CloseAfterWarp = closeAfterWarp,
                Destinations =
                [
                    new TeleportDestinationConfiguration
                    {
                        Id = "dest1",
                        Enabled = true,
                        MapNumber = (ushort)world.SecondMap.Definition.Number,
                        TargetX = 100,
                        TargetY = 100,
                        MinLevel = 0,
                        NameEn = "Second Map",
                        NameVi = "Bản đồ 2",
                    },
                ],
            },
        };

        var (success, _) = await plugIn.WarpAsync(player, "dest1").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(success, Is.True);
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.TemporaryStorage!.Items, Is.Empty);
            Assert.That(player.Inventory.GetItem(13), Is.SameAs(item));
            Assert.That(saveCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(savedItems, Does.Contain(item));
        });
    }

    /// <summary>
    /// Item 3: <see cref="TradeSaver.SaveAsync"/> refuses the pair save without touching either player's database when
    /// either player has unsaved shared coin changes, keeping shared and local balances consistent.
    /// </summary>
    /// <param name="dirtySide">Which player has unsaved shared coins: <c>0</c> = none, <c>1</c> = first, <c>2</c> = second.</param>
    /// <returns>The task.</returns>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public async Task Item3_TrySavePairRefusesWhenEitherPlayerHasUnsavedSharedCoinsAsync(int dirtySide)
    {
        var pairCommits = 0;
        var world = new PlayerWorld();
        world.PersistenceContextProvider = HookProvider.Create(
            onPairSave: () =>
            {
                pairCommits++;
                return true;
            });

        var store = new InMemorySharedAccountStore();
        SharedAccountStore.Current = store;

        var (first, _) = await world.EnterAsync(CreateNamedCharacter(world, "PairOne")).ConfigureAwait(false);
        var (second, _) = await world.EnterAsync(CreateNamedCharacter(world, "PairTwo")).ConfigureAwait(false);
        await using var d1 = first.ConfigureAwait(false);
        await using var d2 = second.ConfigureAwait(false);

        ConfigureSharedAccount(first, store, "pair1", new CoinBalances(100, 50, 10));
        ConfigureSharedAccount(second, store, "pair2", new CoinBalances(200, 80, 20));

        if (dirtySide == 1)
        {
            first.Account!.WCoinC = 175;
        }
        else if (dirtySide == 2)
        {
            second.Account!.GoblinPoints = 99;
        }

        var result = await new TradeSaver().SaveAsync(first, second, [], []).ConfigureAwait(false);
        if (dirtySide == 0)
        {
            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo(TradeSaveResult.Saved));
                Assert.That(pairCommits, Is.EqualTo(1));
            });
        }
        else
        {
            var sharedFirst = await store.FindAsync("pair1").ConfigureAwait(false);
            var sharedSecond = await store.FindAsync("pair2").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo(TradeSaveResult.NotSaved));
                Assert.That(pairCommits, Is.Zero);
                Assert.That(sharedFirst!.Coins, Is.EqualTo(new CoinBalances(100, 50, 10)));
                Assert.That(sharedSecond!.Coins, Is.EqualTo(new CoinBalances(200, 80, 20)));
            });
        }
    }

    private static void ConfigureSharedAccount(Player player, InMemorySharedAccountStore store, string loginName, CoinBalances coins)
    {
        player.Account!.LoginName = loginName;
        player.Account.WCoinC = coins.WCoinC;
        player.Account.WCoinP = coins.WCoinP;
        player.Account.GoblinPoints = coins.GoblinPoints;
        store.UpsertAccount(new SharedAccount(loginName, "hash", "123456", $"{loginName}@example.test", AccountState.Normal, "en", null, coins));
        SharedCoinCoordinator.SetBaseline(player.Account, coins);
    }

    private static Character CreateNamedCharacter(PlayerWorld world, string name)
    {
        var character = world.Character();
        character.Name = name;
        return character;
    }

    private static NonPlayerCharacter CreateNpc(GameMap map, Model.MonsterDefinition npcDef, HNMO.Pathfinding.Point position)
        => new(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npcDef }, npcDef, map)
        {
            Position = position,
        };

    private static Model.ItemDefinition CreateDef(byte group, short number, string name) => new()
    {
        Id = Guid.NewGuid(),
        Group = group,
        Number = number,
        Name = name,
        Durability = 1,
        Width = 1,
        Height = 1,
    };

    private static Model.Item CreateItem(byte slot, Model.ItemDefinition definition) => new()
    {
        Id = Guid.NewGuid(),
        ItemSlot = slot,
        Durability = 1,
        Definition = definition,
    };

    private class HookProvider : DispatchProxy
    {
        private InMemoryPersistenceContextProvider _inner = null!;
        private Func<bool>? _onSave;
        private Func<bool>? _onPairSave;

        public static IPersistenceContextProvider Create(Func<bool>? onSave = null, Func<bool>? onPairSave = null)
        {
            var proxy = Create<IPersistenceContextProvider, HookProvider>();
            var instance = (HookProvider)(object)proxy;
            instance._inner = new InMemoryPersistenceContextProvider();
            instance._onSave = onSave;
            instance._onPairSave = onPairSave;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
            {
                var innerCtx = (IPlayerContext)targetMethod.Invoke(this._inner, args)!;
                return HookPlayerContext.Wrap(innerCtx, this._onSave, this._onPairSave);
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }

    private class HookPlayerContext : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private Func<bool>? _onSave;
        private Func<bool>? _onPairSave;

        public static IPlayerContext Wrap(IPlayerContext inner, Func<bool>? onSave, Func<bool>? onPairSave)
        {
            var proxy = Create<IPlayerContext, HookPlayerContext>();
            var instance = (HookPlayerContext)(object)proxy;
            instance._inner = inner;
            instance._onSave = onSave;
            instance._onPairSave = onPairSave;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SaveChangesAsync) && this._onSave is not null)
            {
                return new ValueTask<bool>(this._onSave());
            }

            if (targetMethod?.Name == nameof(IPlayerContext.SavePairAtomicallyAsync) && this._onPairSave is not null)
            {
                return new ValueTask<bool>(this._onPairSave());
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }
}
