// <copyright file="Batch114HonestWarehouseAndTradeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Honest concurrency, guard, and detector tests for shared warehouse (vault) and trade interactions (Batch 114).
/// </summary>
[TestFixture]
internal sealed class Batch114HonestWarehouseAndTradeTests
{
    private const byte FirstInventorySlot = 12;
    private const byte TradeOfferSlot = 13;
    private const byte ContendedInventorySlot = 16;
    private const byte FirstVaultSlot = 0;
    private const byte ContendedVaultSlot = 4;
    private const int Rounds = 20;

    private readonly List<Player> _players = [];
    private PlayerWorld _world = null!;

    /// <summary>Creates a fresh test world.</summary>
    [SetUp]
    public void SetUp()
    {
        this._players.Clear();
        this._world = new();
    }

    /// <summary>Disposes all created players and verifies no errors were logged.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var player in this._players)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>
    /// Two connections on the same account contend for the exact same vault and inventory slots across 20 refilled rounds
    /// while connection 1 races to trade with a partner. Verifies real contention outcomes and exact serial conservation.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentSharedSlotWarehouseAndTradeConservesAllItemsAsync()
    {
        var sharedVault = new Model.ItemStorage { Id = Guid.NewGuid() };
        var sharedAccount = new Model.Account { Id = Guid.NewGuid(), LoginName = "shared_b114", Vault = sharedVault };

        var connection1 = await this.EnterPlayerAsync("Conn1", sharedAccount).ConfigureAwait(false);
        var connection2 = await this.EnterPlayerAsync("Conn2", sharedAccount).ConfigureAwait(false);
        var partner = await this.EnterPlayerAsync("Partner", account: null).ConfigureAwait(false);

        var vaultNpc = this.CreateVaultNpc();
        var itemDef = CreateStorableTradableDefinition();

        var vaultItem1 = CreateUniqueItem(itemDef);
        var vaultItem2 = CreateUniqueItem(itemDef);
        var invItem1 = CreateUniqueItem(itemDef);
        var invItem2 = CreateUniqueItem(itemDef);

        var seededSerials = new[]
        {
            vaultItem1.Serial!.Value,
            vaultItem2.Serial!.Value,
            invItem1.Serial!.Value,
            invItem2.Serial!.Value,
        };
        var expectedSet = seededSerials.ToHashSet();
        Assert.That(expectedSet, Has.Count.EqualTo(seededSerials.Length));

        var talkAction = new TalkNpcAction();
        var closeAction = new CloseNpcDialogAction();
        var moveAction = new MoveItemAction();
        var requestAction = new TradeRequestAction();
        var acceptAction = new TradeAcceptAction();
        var buttonAction = new TradeButtonAction();
        var cancelAction = new TradeCancelAction();

        var completedTrades = 0;
        var refusedTrades = 0;
        var successfulVaultMoves = 0;

        for (var round = 0; round < Rounds; round++)
        {
            // Refill vault and inventory slots to their canonical starting positions before every round.
            await ResetItemsToCanonicalSlotsAsync(
                connection1,
                connection2,
                partner,
                sharedVault,
                vaultItem1,
                vaultItem2,
                invItem1,
                invItem2).ConfigureAwait(false);

            using var startBarrier = new Barrier(3);

            var conn1VaultTask = Task.Run(async () =>
            {
                startBarrier.SignalAndWait();
                await talkAction.TalkToNpcAsync(connection1, vaultNpc).ConfigureAwait(false);
                if (connection1.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
                {
                    await moveAction.MoveItemAsync(connection1, FirstVaultSlot, Storages.Vault, ContendedInventorySlot, Storages.Inventory).ConfigureAwait(false);
                    await moveAction.MoveItemAsync(connection1, FirstInventorySlot, Storages.Inventory, ContendedVaultSlot, Storages.Vault).ConfigureAwait(false);
                    await closeAction.CloseNpcDialogAsync(connection1).ConfigureAwait(false);
                }
            });

            var conn2VaultTask = Task.Run(async () =>
            {
                startBarrier.SignalAndWait();
                await talkAction.TalkToNpcAsync(connection2, vaultNpc).ConfigureAwait(false);
                if (connection2.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
                {
                    await moveAction.MoveItemAsync(connection2, FirstVaultSlot, Storages.Vault, ContendedInventorySlot, Storages.Inventory).ConfigureAwait(false);
                    await moveAction.MoveItemAsync(connection2, ContendedInventorySlot, Storages.Inventory, ContendedVaultSlot, Storages.Vault).ConfigureAwait(false);
                    await closeAction.CloseNpcDialogAsync(connection2).ConfigureAwait(false);
                }
            });

            var conn1TradeTask = Task.Run(async () =>
            {
                startBarrier.SignalAndWait();
                var requested = await requestAction.RequestTradeAsync(connection1, partner).ConfigureAwait(false);
                if (!requested)
                {
                    Interlocked.Increment(ref refusedTrades);
                    return;
                }

                await acceptAction.HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
                if (connection1.PlayerState.CurrentState == PlayerState.TradeOpened)
                {
                    // Move by fixed slot instead of enumerating connection1.Inventory.Items concurrently.
                    await moveAction.MoveItemAsync(connection1, TradeOfferSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
                    await buttonAction.TradeButtonChangedAsync(connection1, TradeButtonState.Checked).ConfigureAwait(false);
                    await buttonAction.TradeButtonChangedAsync(partner, TradeButtonState.Checked).ConfigureAwait(false);
                }
                else
                {
                    Interlocked.Increment(ref refusedTrades);
                }

                if (connection1.TradeSession is not null || partner.TradeSession is not null)
                {
                    await cancelAction.CancelTradeAsync(connection1).ConfigureAwait(false);
                }
            });

            await Task.WhenAll(conn1VaultTask, conn2VaultTask, conn1TradeTask).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

            // Settle any lingering dialogs or trades before inspecting inventories or storage.
            if (connection1.TradeSession is not null || partner.TradeSession is not null)
            {
                await cancelAction.CancelTradeAsync(connection1).ConfigureAwait(false);
            }

            if (connection1.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
            {
                await closeAction.CloseNpcDialogAsync(connection1).ConfigureAwait(false);
            }

            if (connection2.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
            {
                await closeAction.CloseNpcDialogAsync(connection2).ConfigureAwait(false);
            }

            // Count confirmed trade completions and vault moves single-threaded after the round settles.
            if (partner.Inventory!.Items.Any(i => i.Serial == invItem2.Serial))
            {
                completedTrades++;
            }

            lock (sharedVault)
            {
                var vaultItem1InStartSlot = sharedVault.Items.Any(i => i.Serial == vaultItem1.Serial && i.ItemSlot == FirstVaultSlot);
                if (!vaultItem1InStartSlot)
                {
                    successfulVaultMoves++;
                }

                var invItem1MovedToVault = sharedVault.Items.Any(i => i.Serial == invItem1.Serial);
                if (invItem1MovedToVault)
                {
                    successfulVaultMoves++;
                }
            }

            Assert.Multiple(() =>
            {
                Assert.That(connection1.TemporaryStorage!.Items, Is.Empty, $"Round {round}: connection 1 temporary storage not empty.");
                Assert.That(connection2.TemporaryStorage!.Items, Is.Empty, $"Round {round}: connection 2 temporary storage not empty.");
                Assert.That(partner.TemporaryStorage!.Items, Is.Empty, $"Round {round}: partner temporary storage not empty.");
            });

            var observedSerials = CollectAllSerials(connection1, connection2, partner, sharedVault);
            AssertItemConservation(expectedSet, observedSerials, $"Round {round}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(completedTrades, Is.GreaterThanOrEqualTo(1), "Expected at least one trade to complete across 20 contested rounds.");
            Assert.That(refusedTrades, Is.GreaterThanOrEqualTo(1), "Expected at least one trade to be refused due to concurrent vault state across 20 rounds.");
            Assert.That(successfulVaultMoves, Is.GreaterThanOrEqualTo(Rounds), $"Expected at least {Rounds} successful vault moves across {Rounds} rounds (actual={successfulVaultMoves}).");
        });
    }

    /// <summary>
    /// Verifies that an already OPEN trade (<see cref="PlayerState.TradeOpened"/>) blocks opening or mutating the warehouse,
    /// and explicitly documents that Core allows opening a PIN-locked warehouse to view it while refusing item moves until unlocked.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenTradeBlocksWarehouseAndDocumentsLockedVaultViewBehaviorAsync()
    {
        const string vaultPin = "1234";
        var sharedVault = new Model.ItemStorage { Id = Guid.NewGuid() };
        var sharedAccount = new Model.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "locked_b114",
            Vault = sharedVault,
            VaultPassword = VaultPinSecurity.HashPin(vaultPin),
        };

        var connection1 = await this.EnterPlayerAsync("LockedConn1", sharedAccount).ConfigureAwait(false);
        var connection2 = await this.EnterPlayerAsync("LockedConn2", sharedAccount).ConfigureAwait(false);
        var partner = await this.EnterPlayerAsync("LockedPartner", account: null).ConfigureAwait(false);

        var vaultNpc = this.CreateVaultNpc();
        var itemDef = CreateStorableTradableDefinition();

        var vaultItem = CreateUniqueItem(itemDef);
        var conn1InvItem = CreateUniqueItem(itemDef);
        var conn2InvItem = CreateUniqueItem(itemDef);
        AddDirectToStorage(sharedVault, vaultItem, FirstVaultSlot);
        Assert.That(await connection1.Inventory!.AddItemAsync(FirstInventorySlot, conn1InvItem).ConfigureAwait(false), Is.True);
        Assert.That(await connection2.Inventory!.AddItemAsync((byte)(FirstInventorySlot + 2), conn2InvItem).ConfigureAwait(false), Is.True);

        var expectedSet = new HashSet<Guid>
        {
            vaultItem.Serial!.Value,
            conn1InvItem.Serial!.Value,
            conn2InvItem.Serial!.Value,
        };

        var talkAction = new TalkNpcAction();
        var closeAction = new CloseNpcDialogAction();
        var moveAction = new MoveItemAction();
        var requestAction = new TradeRequestAction();
        var acceptAction = new TradeAcceptAction();
        var cancelAction = new TradeCancelAction();
        var unlockAction = new UnlockVaultAction();

        // Part 1: Put connection 1 and partner into an already OPEN trade (TradeOpened, not just TradeRequested).
        Assert.That(await requestAction.RequestTradeAsync(connection1, partner).ConfigureAwait(false), Is.True);
        await acceptAction.HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(connection1.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
            Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        });

        // While in TradeOpened, connection 1 cannot open the warehouse or move items into/out of the vault.
        await talkAction.TalkToNpcAsync(connection1, vaultNpc).ConfigureAwait(false);
        await moveAction.MoveItemAsync(connection1, FirstInventorySlot, Storages.Inventory, ContendedVaultSlot, Storages.Vault).ConfigureAwait(false);
        await moveAction.MoveItemAsync(connection1, FirstVaultSlot, Storages.Vault, ContendedInventorySlot, Storages.Inventory).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(connection1.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
            Assert.That(connection1.OpenedNpc, Is.Null);
            Assert.That(connection1.Inventory.Items.Select(i => i.Serial), Is.EqualTo(new Guid?[] { conn1InvItem.Serial }));
            Assert.That(sharedVault.Items.Select(i => i.Serial), Is.EqualTo(new Guid?[] { vaultItem.Serial }));
        });

        await cancelAction.CancelTradeAsync(connection1).ConfigureAwait(false);

        // Part 2: Unlock connection 1 on the PIN-locked shared vault, then check connection 2 behavior.
        await talkAction.TalkToNpcAsync(connection1, vaultNpc).ConfigureAwait(false);
        await unlockAction.UnlockVaultAsync(connection1, vaultPin).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(connection1.IsVaultLocked, Is.False);
            Assert.That(connection2.IsVaultLocked, Is.True);
        });

        // Explicitly document: Core allows opening a PIN-locked warehouse to view it,
        // while keeping connection 2 locked and refusing both withdrawal and deposit until unlocked.
        await talkAction.TalkToNpcAsync(connection2, vaultNpc).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(connection2.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened), "Core allows opening a PIN-locked warehouse to view it.");
            Assert.That(connection2.IsVaultLocked, Is.True, "Connection 2 must remain PIN-locked after connection 1 unlocks.");
        });

        await moveAction.MoveItemAsync(connection2, FirstVaultSlot, Storages.Vault, FirstInventorySlot, Storages.Inventory).ConfigureAwait(false);
        await moveAction.MoveItemAsync(connection2, (byte)(FirstInventorySlot + 2), Storages.Inventory, (byte)(FirstVaultSlot + 2), Storages.Vault).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(sharedVault.Items.Select(i => i.Serial), Is.EqualTo(new Guid?[] { vaultItem.Serial }));
            Assert.That(connection2.Inventory.Items.Select(i => i.Serial), Is.EqualTo(new Guid?[] { conn2InvItem.Serial }));
        });

        await closeAction.CloseNpcDialogAsync(connection2).ConfigureAwait(false);
        await closeAction.CloseNpcDialogAsync(connection1).ConfigureAwait(false);

        var observedSerials = CollectAllSerials(connection1, connection2, partner, sharedVault);
        AssertItemConservation(expectedSet, observedSerials, "OpenTradeAndLockedVault");
    }

    /// <summary>
    /// Red-check verifying that <see cref="AssertItemConservation"/> actually catches duplicated or missing item serials.
    /// </summary>
    [Test]
    public void DuplicateSerialDetectorCatchesUnguardedCopy()
    {
        var serial1 = Guid.NewGuid();
        var serial2 = Guid.NewGuid();
        var expectedSet = new HashSet<Guid> { serial1, serial2 };

        // Baseline: valid exact multiset passes.
        Assert.DoesNotThrow(() => AssertItemConservation(expectedSet, [serial1, serial2], "baseline"));

        // Duplicated serial (extra copy) must fail.
        Assert.Throws<AssertionException>(() => AssertItemConservation(expectedSet, [serial1, serial1, serial2], "duplicate"));

        // Missing serial must fail.
        Assert.Throws<AssertionException>(() => AssertItemConservation(expectedSet, [serial1], "missing"));

        // Duplicate replacing a missing serial (same total count) must fail.
        Assert.Throws<AssertionException>(() => AssertItemConservation(expectedSet, [serial1, serial1], "duplicate-replacing-missing"));
    }

    private static void AssertItemConservation(IReadOnlySet<Guid> expectedSet, IReadOnlyList<Guid> observedSerials, string context)
    {
        var countsBySerial = observedSerials.GroupBy(s => s).ToDictionary(g => g.Key, g => g.Count());

        foreach (var serial in expectedSet)
        {
            var count = countsBySerial.GetValueOrDefault(serial);
            Assert.That(count, Is.LessThanOrEqualTo(1), $"{context}: item serial {serial} was duplicated (count={count}).");
        }

        Assert.That(observedSerials, Has.Count.EqualTo(expectedSet.Count), $"{context}: total item serial count changed.");
        Assert.That(observedSerials.ToHashSet(), Is.EquivalentTo(expectedSet), $"{context}: observed serial set drifted from seeded set.");
    }

    private static async Task ResetItemsToCanonicalSlotsAsync(
        Player connection1,
        Player connection2,
        Player partner,
        Model.ItemStorage sharedVault,
        Model.Item vaultItem1,
        Model.Item vaultItem2,
        Model.Item invItem1,
        Model.Item invItem2)
    {
        foreach (var player in new[] { connection1, connection2, partner })
        {
            var existing = player.Inventory!.Items.ToList();
            foreach (var item in existing)
            {
                await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
            }
        }

        lock (sharedVault)
        {
            sharedVault.Items.Clear();
            AddDirectToStorage(sharedVault, vaultItem1, FirstVaultSlot);
            AddDirectToStorage(sharedVault, vaultItem2, (byte)(FirstVaultSlot + 1));
        }

        Assert.That(await connection1.Inventory!.AddItemAsync(FirstInventorySlot, invItem1).ConfigureAwait(false), Is.True);
        Assert.That(await connection1.Inventory.AddItemAsync(TradeOfferSlot, invItem2).ConfigureAwait(false), Is.True);
    }

    private static Model.ItemDefinition CreateStorableTradableDefinition()
    {
        var definition = ModelBuilder.Definition();
        definition.Width = 1;
        definition.Height = 1;
        definition.IsStorable = true;
        definition.IsTradable = true;
        return definition;
    }

    private static Model.Item CreateUniqueItem(Model.ItemDefinition definition)
    {
        var item = ModelBuilder.Item(definition);
        item.Durability = 1;
        item.Serial = Guid.NewGuid();
        return item;
    }

    private static void AddDirectToStorage(Model.ItemStorage storage, Model.Item item, byte slot)
    {
        item.ItemSlot = slot;
        storage.Items.Add(item);
    }

    private static List<Guid> CollectAllSerials(Player connection1, Player connection2, Player partner, Model.ItemStorage sharedVault)
    {
        var serials = new List<Guid>();
        foreach (var item in connection1.Inventory!.Items.ToList())
        {
            if (item.Serial is { } serial)
            {
                serials.Add(serial);
            }
        }

        foreach (var item in connection2.Inventory!.Items.ToList())
        {
            if (item.Serial is { } serial)
            {
                serials.Add(serial);
            }
        }

        foreach (var item in partner.Inventory!.Items.ToList())
        {
            if (item.Serial is { } serial)
            {
                serials.Add(serial);
            }
        }

        lock (sharedVault)
        {
            foreach (var item in sharedVault.Items.ToList())
            {
                if (item.Serial is { } serial)
                {
                    serials.Add(serial);
                }
            }
        }

        return serials;
    }

    private NonPlayerCharacter CreateVaultNpc()
        => new(
            new Model.MonsterSpawnArea(),
            new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.VaultStorage, Number = 7, Designation = "Warehouse" },
            this._world.FirstMap)
        {
            Position = new Point(101, 100),
        };

    private async Task<Player> EnterPlayerAsync(string name, Model.Account? account)
    {
        var character = this._world.Character();
        character.Name = name;
        character.Inventory!.Money = 500;
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        if (account is not null)
        {
            player.Account = account;
        }

        this._players.Add(player);
        return player;
    }
}
