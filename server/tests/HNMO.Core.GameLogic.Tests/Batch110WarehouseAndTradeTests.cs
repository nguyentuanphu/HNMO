// <copyright file="Batch110WarehouseAndTradeTests.cs" company="HNMO">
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

/// <summary>Concurrency and guard tests for opening the warehouse (vault) and trading at the same time (Batch 110).</summary>
[TestFixture]
internal sealed class Batch110WarehouseAndTradeTests
{
    private const byte FirstInventorySlot = 12;
    private const byte FirstVaultSlot = 0;
    private const int Iterations = 20;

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
    /// Two connections on the same account racing to open the shared warehouse while connection 1 trades with a partner
    /// never duplicate or lose any uniquely serialized item across repeated runs.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentWarehouseAndTradeNeverDuplicateOrLoseItemsAsync()
    {
        var sharedVault = new Model.ItemStorage { Id = Guid.NewGuid() };
        var sharedAccount = new Model.Account { Id = Guid.NewGuid(), LoginName = "shared_b110", Vault = sharedVault };

        var connection1 = await this.EnterPlayerAsync("Conn1", sharedAccount).ConfigureAwait(false);
        var connection2 = await this.EnterPlayerAsync("Conn2", sharedAccount).ConfigureAwait(false);
        var partner = await this.EnterPlayerAsync("Partner", account: null).ConfigureAwait(false);

        var vaultNpc = this.CreateVaultNpc();
        var itemDef = CreateStorableTradableDefinition();

        // Seed unique-Serial items in the shared vault and in connection 1's inventory.
        var vaultItem1 = CreateUniqueItem(itemDef);
        var vaultItem2 = CreateUniqueItem(itemDef);
        var invItem1 = CreateUniqueItem(itemDef);
        var invItem2 = CreateUniqueItem(itemDef);

        Assert.That(sharedVault.Items.Count, Is.Zero);
        AddDirectToStorage(sharedVault, vaultItem1, FirstVaultSlot);
        AddDirectToStorage(sharedVault, vaultItem2, (byte)(FirstVaultSlot + 1));
        Assert.That(await connection1.Inventory!.AddItemAsync(FirstInventorySlot, invItem1).ConfigureAwait(false), Is.True);
        Assert.That(await connection1.Inventory.AddItemAsync((byte)(FirstInventorySlot + 1), invItem2).ConfigureAwait(false), Is.True);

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

        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            using var startBarrier = new Barrier(3);

            var conn1VaultTask = Task.Run(async () =>
            {
                startBarrier.SignalAndWait();
                await talkAction.TalkToNpcAsync(connection1, vaultNpc).ConfigureAwait(false);
                if (connection1.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
                {
                    await moveAction.MoveItemAsync(connection1, FirstVaultSlot, Storages.Vault, (byte)(FirstInventorySlot + 4), Storages.Inventory).ConfigureAwait(false);
                    await moveAction.MoveItemAsync(connection1, FirstInventorySlot, Storages.Inventory, (byte)(FirstVaultSlot + 4), Storages.Vault).ConfigureAwait(false);
                    await closeAction.CloseNpcDialogAsync(connection1).ConfigureAwait(false);
                }
            });

            var conn2VaultTask = Task.Run(async () =>
            {
                startBarrier.SignalAndWait();
                await talkAction.TalkToNpcAsync(connection2, vaultNpc).ConfigureAwait(false);
                if (connection2.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
                {
                    await moveAction.MoveItemAsync(connection2, (byte)(FirstVaultSlot + 1), Storages.Vault, (byte)(FirstInventorySlot + 4), Storages.Inventory).ConfigureAwait(false);
                    await moveAction.MoveItemAsync(connection2, (byte)(FirstInventorySlot + 4), Storages.Inventory, (byte)(FirstVaultSlot + 5), Storages.Vault).ConfigureAwait(false);
                    await closeAction.CloseNpcDialogAsync(connection2).ConfigureAwait(false);
                }
            });

            var conn1TradeTask = Task.Run(async () =>
            {
                startBarrier.SignalAndWait();
                if (await requestAction.RequestTradeAsync(connection1, partner).ConfigureAwait(false))
                {
                    await acceptAction.HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
                    if (connection1.PlayerState.CurrentState == PlayerState.TradeOpened)
                    {
                        var offerItem = connection1.Inventory!.Items.FirstOrDefault();
                        if (offerItem is not null)
                        {
                            await moveAction.MoveItemAsync(connection1, offerItem.ItemSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
                        }

                        await buttonAction.TradeButtonChangedAsync(connection1, TradeButtonState.Checked).ConfigureAwait(false);
                        await buttonAction.TradeButtonChangedAsync(partner, TradeButtonState.Checked).ConfigureAwait(false);
                    }

                    if (connection1.TradeSession is not null || partner.TradeSession is not null)
                    {
                        await cancelAction.CancelTradeAsync(connection1).ConfigureAwait(false);
                    }
                }
            });

            await Task.WhenAll(conn1VaultTask, conn2VaultTask, conn1TradeTask).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

            // Settle any lingering dialogs or trades before checking item conservation.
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

            Assert.Multiple(() =>
            {
                Assert.That(connection1.TemporaryStorage!.Items, Is.Empty, $"Iteration {iteration}: connection 1 temporary storage not empty.");
                Assert.That(connection2.TemporaryStorage!.Items, Is.Empty, $"Iteration {iteration}: connection 2 temporary storage not empty.");
                Assert.That(partner.TemporaryStorage!.Items, Is.Empty, $"Iteration {iteration}: partner temporary storage not empty.");
            });

            var observedSerials = CollectAllSerials(connection1, connection2, partner, sharedVault);
            var countsBySerial = observedSerials.GroupBy(s => s).ToDictionary(g => g.Key, g => g.Count());

            Assert.Multiple(() =>
            {
                foreach (var serial in expectedSet)
                {
                    var count = countsBySerial.GetValueOrDefault(serial);
                    Assert.That(count, Is.LessThanOrEqualTo(1), $"Iteration {iteration}: item serial {serial} was duplicated (count={count}).");
                }

                Assert.That(observedSerials, Has.Count.EqualTo(seededSerials.Length), $"Iteration {iteration}: total item serial count changed.");
                Assert.That(observedSerials.ToHashSet(), Is.EquivalentTo(expectedSet), $"Iteration {iteration}: observed serial set drifted from seeded set.");
            });
        }
    }

    /// <summary>
    /// Verifies that vault lock and player state guards prevent trading mid-vault, prevent vault moves while locked on either connection,
    /// and prevent opening or mutating the vault mid-trade.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondConnectionCannotOpenLockedWarehouseOrTradeMidVaultAsync()
    {
        const string vaultPin = "1234";
        var sharedVault = new Model.ItemStorage { Id = Guid.NewGuid() };
        var sharedAccount = new Model.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "locked_b110",
            Vault = sharedVault,
            VaultPassword = VaultPinSecurity.HashPin(vaultPin),
        };

        var connection1 = await this.EnterPlayerAsync("LockedConn1", sharedAccount).ConfigureAwait(false);
        var connection2 = await this.EnterPlayerAsync("LockedConn2", sharedAccount).ConfigureAwait(false);
        var partner = await this.EnterPlayerAsync("LockedPartner", account: null).ConfigureAwait(false);

        var vaultNpc = this.CreateVaultNpc();
        var itemDef = CreateStorableTradableDefinition();

        var vaultItem = CreateUniqueItem(itemDef);
        var invItem = CreateUniqueItem(itemDef);
        AddDirectToStorage(sharedVault, vaultItem, FirstVaultSlot);
        Assert.That(await connection1.Inventory!.AddItemAsync(FirstInventorySlot, invItem).ConfigureAwait(false), Is.True);

        var expectedSet = new HashSet<Guid> { vaultItem.Serial!.Value, invItem.Serial!.Value };

        var talkAction = new TalkNpcAction();
        var closeAction = new CloseNpcDialogAction();
        var moveAction = new MoveItemAction();
        var requestAction = new TradeRequestAction();
        var cancelAction = new TradeCancelAction();
        var unlockAction = new UnlockVaultAction();

        // Connection 1 opens the locked warehouse.
        await talkAction.TalkToNpcAsync(connection1, vaultNpc).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(connection1.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
            Assert.That(connection1.IsVaultLocked, Is.True);
            Assert.That(connection2.IsVaultLocked, Is.True);
        });

        // Connection 1 cannot initiate a trade while its vault dialog is open.
        Assert.That(await requestAction.RequestTradeAsync(connection1, partner).ConfigureAwait(false), Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(connection1.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
            Assert.That(connection1.TradeSession, Is.Null);
            Assert.That(partner.TradeSession, Is.Null);
        });

        // Locked vault refuses item moves on connection 1 (both withdraw and deposit).
        await moveAction.MoveItemAsync(connection1, FirstVaultSlot, Storages.Vault, (byte)(FirstInventorySlot + 1), Storages.Inventory).ConfigureAwait(false);
        await moveAction.MoveItemAsync(connection1, FirstInventorySlot, Storages.Inventory, (byte)(FirstVaultSlot + 1), Storages.Vault).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(sharedVault.Items.Select(i => i.Serial), Is.EqualTo(new Guid?[] { vaultItem.Serial }));
            Assert.That(connection1.Inventory.Items.Select(i => i.Serial), Is.EqualTo(new Guid?[] { invItem.Serial }));
        });

        // Unlocking connection 1 does not unlock connection 2; connection 2 remains locked and cannot withdraw from the vault.
        await unlockAction.UnlockVaultAsync(connection1, vaultPin).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(connection1.IsVaultLocked, Is.False);
            Assert.That(connection2.IsVaultLocked, Is.True);
        });

        await talkAction.TalkToNpcAsync(connection2, vaultNpc).ConfigureAwait(false);
        await moveAction.MoveItemAsync(connection2, FirstVaultSlot, Storages.Vault, FirstInventorySlot, Storages.Inventory).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(sharedVault.Items.Select(i => i.Serial), Is.EqualTo(new Guid?[] { vaultItem.Serial }));
            Assert.That(connection2.Inventory!.Items, Is.Empty);
        });

        await closeAction.CloseNpcDialogAsync(connection2).ConfigureAwait(false);
        await closeAction.CloseNpcDialogAsync(connection1).ConfigureAwait(false);

        // Once connection 1 enters a trade session, it cannot open the warehouse or move items into the vault.
        Assert.That(await requestAction.RequestTradeAsync(connection1, partner).ConfigureAwait(false), Is.True);
        await talkAction.TalkToNpcAsync(connection1, vaultNpc).ConfigureAwait(false);
        await moveAction.MoveItemAsync(connection1, FirstInventorySlot, Storages.Inventory, (byte)(FirstVaultSlot + 1), Storages.Vault).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(connection1.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeRequested));
            Assert.That(connection1.OpenedNpc, Is.Null);
            Assert.That(connection1.Inventory.Items.Select(i => i.Serial), Is.EqualTo(new Guid?[] { invItem.Serial }));
            Assert.That(sharedVault.Items.Select(i => i.Serial), Is.EqualTo(new Guid?[] { vaultItem.Serial }));
        });

        await cancelAction.CancelTradeAsync(connection1).ConfigureAwait(false);

        var observedSerials = CollectAllSerials(connection1, connection2, partner, sharedVault);
        Assert.Multiple(() =>
        {
            Assert.That(observedSerials, Has.Count.EqualTo(expectedSet.Count));
            Assert.That(observedSerials.ToHashSet(), Is.EquivalentTo(expectedSet));
        });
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
        foreach (var item in connection1.Inventory!.Items)
        {
            if (item.Serial is { } serial)
            {
                serials.Add(serial);
            }
        }

        foreach (var item in connection2.Inventory!.Items)
        {
            if (item.Serial is { } serial)
            {
                serials.Add(serial);
            }
        }

        foreach (var item in partner.Inventory!.Items)
        {
            if (item.Serial is { } serial)
            {
                serials.Add(serial);
            }
        }

        lock (sharedVault)
        {
            foreach (var item in sharedVault.Items)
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
