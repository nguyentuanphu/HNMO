// <copyright file="Batch47VaultChaosDisconnectTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Actions.Crafting;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Views.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Deterministic concurrent disconnect durability tests for Vault and Chaos Machine flows.</summary>
[TestFixture]
internal class Batch47VaultChaosDisconnectTests : CraftingTestBase
{
    private const int InitialBagZen = 1000;
    private const int InitialVaultZen = 500;
    private const int MixPrice = 100;

    /// <summary>Resets static synchronization hooks before each test.</summary>
    [SetUp]
    public void ResetHooks()
    {
        GatedItemMovingPlugIn.Reset();
    }

    /// <summary>Verifies normal Vault item move preserves exact item and Zen counts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VaultItemMove_NormalBaseline_ConservesItemsAndZen()
    {
        var storable = this.Kind();
        storable.IsStorable = true;
        var item = await this.AddAsync(Bag, storable).ConfigureAwait(false);
        this.Money = InitialBagZen;
        var vault = await this.OpenVaultWithMoneyAsync(InitialVaultZen).ConfigureAwait(false);

        await new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 5, Storages.Vault).ConfigureAwait(false);

        Assert.That(this.Player.Inventory!.Items, Is.Empty);
        Assert.That(vault.Items, Is.EqualTo(new Item[] { item }));
        Assert.That(this.TotalZen(), Is.EqualTo(InitialBagZen + InitialVaultZen));
        Assert.That(this.TotalItemLocations(item), Is.EqualTo(1));
    }

    /// <summary>Verifies disconnecting while a Vault item move is suspended aborts cleanly with zero item or Zen loss/duplication.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VaultItemMove_DisconnectWhileInFlight_ConservesItemsAndZen()
    {
        this.World.PlugInManager.RegisterPlugIn<IItemMovingPlugIn, GatedItemMovingPlugIn>();
        var storable = this.Kind();
        storable.IsStorable = true;
        var item = await this.AddAsync(Bag, storable).ConfigureAwait(false);
        this.Money = InitialBagZen;
        var vault = await this.OpenVaultWithMoneyAsync(InitialVaultZen).ConfigureAwait(false);
        var character = this.Player.SelectedCharacter!;
        var accountVault = this.Player.Account!.Vault!;

        GatedItemMovingPlugIn.Arm();
        var moveTask = Task.Run(() => new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 5, Storages.Vault).AsTask());
        await GatedItemMovingPlugIn.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var disconnectTask = Task.Run(() => this.Player.DisconnectAsync().AsTask());
        Assert.That(await WaitUntilAsync(() => this.Player.PlayerState.CurrentState == PlayerState.Disconnected, TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.True);
        GatedItemMovingPlugIn.Release.TrySetResult();

        await Task.WhenAll(moveTask, disconnectTask).ConfigureAwait(false);

        Assert.That(character.Inventory!.Items, Is.EqualTo(new Item[] { item }));
        Assert.That(accountVault.Items, Is.Empty);
        Assert.That(vault.Items, Is.Empty);
        Assert.That(character.Inventory.Money + accountVault.Money, Is.EqualTo(InitialBagZen + InitialVaultZen));
    }

    /// <summary>Verifies Vault Zen deposit and withdraw conserve total Zen normally and under concurrent disconnect.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VaultMoney_DepositWithdrawAndConcurrentDisconnect_ConservesZen()
    {
        this.Money = InitialBagZen;
        await this.OpenVaultWithMoneyAsync(InitialVaultZen).ConfigureAwait(false);
        var character = this.Player.SelectedCharacter!;
        var accountVault = this.Player.Account!.Vault!;

        Assert.That(this.Player.TryDepositVaultMoney(200), Is.True);
        Assert.That(this.Player.TryTakeVaultMoney(150), Is.True);
        Assert.That((character.Inventory!.Money, accountVault.Money), Is.EqualTo((InitialBagZen - 50, InitialVaultZen + 50)));

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = Task.Run(async () =>
        {
            await start.Task.ConfigureAwait(false);
            for (var i = 0; i < 50; i++)
            {
                await this.Player.RunPersistenceExclusiveAsync(() =>
                {
                    if ((i & 1) == 0)
                    {
                        this.Player.TryDepositVaultMoney(10);
                    }
                    else
                    {
                        this.Player.TryTakeVaultMoney(10);
                    }

                    return default;
                }).ConfigureAwait(false);
            }
        });

        var disconnect = Task.Run(async () =>
        {
            await start.Task.ConfigureAwait(false);
            await this.Player.DisconnectAsync().ConfigureAwait(false);
        });

        start.SetResult();
        await Task.WhenAll(worker, disconnect).ConfigureAwait(false);

        Assert.That(character.Inventory.Money + accountVault.Money, Is.EqualTo(InitialBagZen + InitialVaultZen));
        Assert.That(character.Inventory.Money, Is.GreaterThanOrEqualTo(0));
        Assert.That(accountVault.Money, Is.GreaterThanOrEqualTo(0));
    }

    /// <summary>Verifies Vault Zen mutations are rejected once RemoveFromGameAsync has started leaving.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VaultMoney_WhileLeaving_IsRefusedAndConservesZen()
    {
        this.Money = InitialBagZen;
        await this.OpenVaultWithMoneyAsync(InitialVaultZen).ConfigureAwait(false);
        var character = this.Player.SelectedCharacter!;
        var accountVault = this.Player.Account!.Vault!;

        // Hold the persistence turn so RemoveFromGameAsync sets IsLeaving without changing PlayerState yet.
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = Task.Run(() => this.Player.RunPersistenceExclusiveAsync(async () =>
        {
            entered.SetResult();
            await release.Task.ConfigureAwait(false);
        }).AsTask());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var leavingTask = Task.Run(() => this.Player.RemoveFromGameAsync().AsTask());
        Assert.That(await WaitUntilAsync(() => this.Player.CurrentMap is null, TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.True);

        Assert.That(this.Player.TryDepositVaultMoney(100), Is.False);
        Assert.That(this.Player.TryTakeVaultMoney(100), Is.False);

        release.SetResult();
        await Task.WhenAll(holder, leavingTask).ConfigureAwait(false);

        Assert.That((character.Inventory!.Money, accountVault.Money), Is.EqualTo((InitialBagZen, InitialVaultZen)));
    }

    /// <summary>Verifies normal Chaos Machine item move and dialog close returns items to inventory cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosMachineItemMove_NormalBaseline_ReturnsItemOnClose()
    {
        var item = await this.AddAsync(Bag, this.Kind()).ConfigureAwait(false);
        this.Money = InitialBagZen;

        await new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(this.Window.Items, Is.EqualTo(new Item[] { item }));
        Assert.That(this.Player.Inventory!.Items, Is.Empty);

        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);

        Assert.That(this.Player.TemporaryStorage!.Items, Is.Empty);
        Assert.That(this.Player.Inventory.Items, Is.EqualTo(new Item[] { item }));
        Assert.That(this.Player.Money, Is.EqualTo(InitialBagZen));
    }

    /// <summary>Verifies disconnecting while a Chaos Machine item move is suspended aborts cleanly with zero loss/duplication.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosMachineItemMove_DisconnectWhileInFlight_ConservesItemsAndZen()
    {
        this.World.PlugInManager.RegisterPlugIn<IItemMovingPlugIn, GatedItemMovingPlugIn>();
        var item = await this.AddAsync(Bag, this.Kind()).ConfigureAwait(false);
        this.Money = InitialBagZen;
        var character = this.Player.SelectedCharacter!;
        var temporary = this.Player.TemporaryStorage!;

        GatedItemMovingPlugIn.Arm();
        var moveTask = Task.Run(() => new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).AsTask());
        await GatedItemMovingPlugIn.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var disconnectTask = Task.Run(() => this.Player.DisconnectAsync().AsTask());
        Assert.That(await WaitUntilAsync(() => this.Player.PlayerState.CurrentState == PlayerState.Disconnected, TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.True);
        GatedItemMovingPlugIn.Release.TrySetResult();

        await Task.WhenAll(moveTask, disconnectTask).ConfigureAwait(false);

        Assert.That(character.Inventory!.Items, Is.EqualTo(new Item[] { item }));
        Assert.That(temporary.Items, Is.Empty);
        Assert.That(character.Inventory.Money, Is.EqualTo(InitialBagZen));
    }

    /// <summary>Verifies an item already placed in Chaos Machine TemporaryStorage returns to inventory on concurrent disconnect.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosMachineItemInTransit_Disconnect_ReturnsItemToInventory()
    {
        var item = await this.AddAsync(Bag, this.Kind()).ConfigureAwait(false);
        this.Money = InitialBagZen;
        var character = this.Player.SelectedCharacter!;
        var temporary = this.Player.TemporaryStorage!;

        await new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(temporary.Items, Is.EqualTo(new Item[] { item }));

        await this.Player.DisconnectAsync().ConfigureAwait(false);

        Assert.That(character.Inventory!.Items, Is.EqualTo(new Item[] { item }));
        Assert.That(item.ItemSlot, Is.EqualTo(Bag));
        Assert.That(temporary.Items, Is.Empty);
        Assert.That(character.Inventory.Money, Is.EqualTo(InitialBagZen));
    }

    /// <summary>Verifies disconnecting after a Chaos Machine mix conserves post-mix items and deducted Zen.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosMachineMix_NormalThenDisconnect_ConservesPostMixItemsAndZen()
    {
        await this.OpenAsync(0, 0).ConfigureAwait(false);
        var (inputKind, resultKind) = this.ConfigureMixRecipe();
        var input = await this.AddAsync(Bag, inputKind).ConfigureAwait(false);
        this.Money = InitialBagZen;
        var character = this.Player.SelectedCharacter!;
        var temporary = this.Player.TemporaryStorage!;

        await new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        await new ItemCraftAction().MixItemsAsync(this.Player, Number, 0).ConfigureAwait(false);
        await this.Player.DisconnectAsync().ConfigureAwait(false);

        Assert.That(temporary.Items, Is.Empty);
        Assert.That(character.Inventory!.Items, Has.Count.EqualTo(1));
        Assert.That(character.Inventory.Items.Single(), Is.Not.SameAs(input));
        Assert.That(character.Inventory.Items.Single().Definition, Is.SameAs(resultKind));
        Assert.That(character.Inventory.Money, Is.EqualTo(InitialBagZen - MixPrice));
    }

    /// <summary>Verifies a dialog closed mid-mix (e.g. death clearing OpenedNpc) does not resurrect consumed items from a stale backup.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosMachineMix_DeathMidMixThenDisconnect_DoesNotDuplicateConsumedItem()
    {
        await this.OpenAsync(0, 0).ConfigureAwait(false);
        var (inputKind, resultKind) = this.ConfigureMixRecipe();
        var input = await this.AddAsync(Bag, inputKind).ConfigureAwait(false);
        this.Money = InitialBagZen;
        var character = this.Player.SelectedCharacter!;
        var temporary = this.Player.TemporaryStorage!;

        // Record the input in the crafting backup before moving it to TemporaryStorage.
        await new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        this.World.CastleSiegeTaxes = new DeathOnPayTaxProvider();

        await new ItemCraftAction().MixItemsAsync(this.Player, Number, 0).ConfigureAwait(false);
        await this.Player.DisconnectAsync().ConfigureAwait(false);

        Assert.That(temporary.Items, Is.Empty);
        Assert.That(character.Inventory!.Items, Has.Count.EqualTo(1));
        Assert.That(character.Inventory.Items.Single(), Is.Not.SameAs(input));
        Assert.That(character.Inventory.Items.Single().Definition, Is.SameAs(resultKind));
        Assert.That(character.Inventory.Money, Is.EqualTo(InitialBagZen - MixPrice));
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(5).ConfigureAwait(false);
        }

        return condition();
    }

    private (Model.ItemDefinition Input, Model.ItemDefinition Result) ConfigureMixRecipe()
    {
        var inputKind = this.Known(12, 15);
        var resultKind = this.Known(14, 13);
        this.Settings.Money = MixPrice;
        this.Settings.SuccessPercent = 100;
        this.Require(inputKind, x => x.SuccessResult = MixResult.Disappear);
        this.Give(resultKind);
        return (inputKind, resultKind);
    }

    private async Task<IStorage> OpenVaultWithMoneyAsync(int vaultZen)
    {
        await new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        var vault = this.Player.Vault!;
        vault.ItemStorage.Money = vaultZen;
        return vault;
    }

    private int TotalZen()
        => this.Player.Money + (this.Player.Account?.Vault?.Money ?? 0);

    private int TotalItemLocations(Item item)
    {
        var count = 0;
        if (this.Player.Inventory?.ItemStorage.Items.Contains(item) is true)
        {
            count++;
        }

        if (this.Player.Account?.Vault?.Items.Contains(item) is true)
        {
            count++;
        }

        if (this.Player.TemporaryStorage?.Items.Contains(item) is true)
        {
            count++;
        }

        return count;
    }

    [Guid("B9C3D86D-0F68-4A54-83D1-4D873A9B64E2")]
    private sealed class GatedItemMovingPlugIn : IItemMovingPlugIn
    {
        private static bool _armed;

        public static TaskCompletionSource Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public static TaskCompletionSource Release { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public static void Reset()
        {
            _armed = false;
            Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public static void Arm()
        {
            Reset();
            _armed = true;
        }

        public async ValueTask ItemMovingAsync(Player player, Item item, Storages toStorage, byte toSlot, CancelEventArgs args)
        {
            if (!_armed)
            {
                return;
            }

            _armed = false;
            Entered.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
    }

    private sealed class DeathOnPayTaxProvider : ICastleSiegeTaxProvider
    {
        public ValueTask<bool> TryPayStoreCostAsync(Player player, long cost) => ValueTask.FromResult(cost >= 0 && cost <= int.MaxValue && player.TryRemoveMoney((int)cost));

        public async ValueTask<bool> TryPayChaosCostAsync(Player player, long cost)
        {
            if (cost < 0 || cost > int.MaxValue || !player.TryRemoveMoney((int)cost))
            {
                return false;
            }

            await player.KillInstantlyAsync().ConfigureAwait(false);

            // DieAsync clears OpenedNpc under Player._lock while MixItemsAsync holds RunPersistenceExclusiveAsync.
            await WaitUntilAsync(() => player.OpenedNpc is null, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            return true;
        }

        public ValueTask<bool> TryPayHuntEntryFeeAsync(Player player) => ValueTask.FromResult(true);
    }
}
