// <copyright file="WebMapAndItemEditorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.ComponentModel;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Web.ItemEditor;
using HNMO.Web.Map;
using HNMO.Web.Map.Map;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Microsoft.JSInterop.Infrastructure;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for <c>HNMO.Core.Web.Map</c> and <c>HNMO.Core.Web.ItemEditor</c>.</summary>
[TestFixture]
internal sealed class WebMapAndItemEditorTests
{
    /// <summary>CircuitConnectionState raises ConnectionRestored only on disconnected-to-connected transition.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CircuitConnectionStateTransitionsAsync()
    {
        var state = new CircuitConnectionState();
        var restored = 0;
        state.ConnectionRestored += (_, _) => restored++;

        await state.OnConnectionUpAsync(null!, CancellationToken.None).ConfigureAwait(false);
        Assert.That(restored, Is.Zero);

        await state.OnConnectionDownAsync(null!, CancellationToken.None).ConfigureAwait(false);
        Assert.That(state.IsConnected, Is.False);

        await state.OnConnectionUpAsync(null!, CancellationToken.None).ConfigureAwait(false);
        Assert.That(state.IsConnected, Is.True);
        Assert.That(restored, Is.EqualTo(1));
    }

    /// <summary>JsInteropQueue delivers void calls non-blockingly and passes value calls directly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JsInteropQueueDeliversAndDisposesAsync()
    {
        var state = new CircuitConnectionState();
        var runtime = new StubJsRuntime();
        await using var queue = new JsInteropQueue(runtime, state);

        await queue.InvokeVoidAsync("test.voidCall", "a").ConfigureAwait(false);
        var val = await queue.InvokeAsync<int>("test.valueCall").ConfigureAwait(false);
        Assert.That(val, Is.EqualTo(42));
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(runtime.VoidCalls, Is.EqualTo(new[] { "test.voidCall" }));
    }

    /// <summary>ItemViewModel formats icon paths according to §3.6 EffectLevel and OptionSuffix rules.</summary>
    [Test]
    public void ItemViewModelIconGrammarMatchesSpec()
    {
        var armorSlot = new Model.ItemSlotType();
        armorSlot.ItemSlots.Add(2);
        var wingSlot = new Model.ItemSlotType();
        wingSlot.ItemSlots.Add(7);
        var armorDef = new Model.ItemDefinition { Group = 7, Number = 1, Width = 2, Height = 2, ItemSlot = armorSlot };
        var wingDef = new Model.ItemDefinition { Group = 12, Number = 3, Width = 3, Height = 2, MaximumItemLevel = 15, Durability = 220, ItemSlot = wingSlot };
        var boxDef = new Model.ItemDefinition { Group = 14, Number = 11, Width = 1, Height = 1 };

        var excOpt = new Model.ItemOptionLink { ItemOption = new Model.IncreasableItemOption { OptionType = ItemOptionTypes.Excellent } };
        var ancOpt = new Model.ItemOptionLink { ItemOption = new Model.IncreasableItemOption { OptionType = ItemOptionTypes.AncientOption } };

        var armor = new Model.Item { Definition = armorDef, Level = 13 };
        armor.ItemOptions.Add(excOpt);
        Assert.That(armor.AsViewModel().IconPath, Is.EqualTo("item-icons/items/item_7_1_13_e.png"));

        var armor10 = new Model.Item { Definition = armorDef, Level = 10 };
        armor10.ItemOptions.Add(ancOpt);
        Assert.That(armor10.AsViewModel().IconPath, Is.EqualTo("item-icons/items/item_7_1_9_a.png"));

        var wing = new Model.Item { Definition = wingDef, Level = 15 };
        Assert.That(wing.AsViewModel().IconPath, Is.EqualTo("item-icons/items/item_12_3_0.png"));

        var box = new Model.Item { Definition = boxDef, Level = 5 };
        Assert.That(box.AsViewModel().IconPath, Is.EqualTo("item-icons/items/item_14_11_5.png"));
    }

    /// <summary>InventoryPlacementService detects collisions, finds free slots, and moves items cleanly.</summary>
    [Test]
    public void InventoryPlacementAndKeyboardMovement()
    {
        var storage = new Model.ItemStorage();
        var def = new Model.ItemDefinition { Group = 14, Number = 0, Width = 2, Height = 2 };
        var blocker = new Model.Item { Definition = def, ItemSlot = 12 };
        storage.Items.Add(blocker);

        var vm = StorageViewModelFactory.CreateViewModel(storage, StorageType.Inventory);
        var moving = new Model.Item { Definition = new Model.ItemDefinition { Group = 14, Number = 1, Width = 1, Height = 1 } };

        Assert.That(InventoryPlacementService.CanMoveItem(vm, moving, 0, 0, out _), Is.False);
        Assert.That(InventoryPlacementService.CanMoveItem(vm, moving, 2, 0, out var slot), Is.True);
        Assert.That(slot, Is.EqualTo(14));

        moving.ItemSlot = slot;
        Assert.That(moving.MoveRight(vm), Is.True);
        Assert.That(moving.ItemSlot, Is.EqualTo(15));
        Assert.That(moving.MoveDown(vm), Is.True);
        Assert.That(moving.ItemSlot, Is.EqualTo(23));
        Assert.That(InventoryPlacementService.FindFreeSlot([vm], moving), Is.EqualTo((byte)14));
    }

    /// <summary>JavascriptMapFactory formats container IDs, creates MapController, and registers/unregisters observer.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JavascriptMapFactoryCreatesAndDisposesControllerAsync()
    {
        var state = new CircuitConnectionState();
        var runtime = new StubJsRuntime();
        var factory = new JavascriptMapFactory(runtime, state, NullLogger<MapController>.Instance);
        var mapId = Guid.Parse("11223344-5566-7788-99aa-bbccddeeff00");

        Assert.That(factory.GetMapContainerIdentifier(3, mapId), Is.EqualTo("map_3_112233445566778899aabbccddeeff00"));

        var server = new StubObservableServer(3);
        var controller = await factory.CreateMapAsync(server, mapId).ConfigureAwait(false);
        Assert.That(runtime.VoidCalls, Does.Contain("CreateMap"));
        Assert.That(server.RegisteredCount, Is.EqualTo(1));

        await controller.DisposeAsync().ConfigureAwait(false);
        Assert.That(runtime.VoidCalls, Does.Contain("DisposeMap"));
        Assert.That(server.UnregisteredCount, Is.EqualTo(1));
    }

    /// <summary>CustomPlugInContainer stores and resolves registered view plug-ins.</summary>
    [Test]
    public void CustomPlugInContainerResolvesAndThrowsOnMissing()
    {
        var container = new CustomPlugInContainer<IViewPlugIn>();
        var plugIn = new StubViewPlugIn();
        container.RegisterPlugIn<IStubViewPlugIn>(plugIn);

        Assert.That(container.GetPlugIn<IStubViewPlugIn>(), Is.SameAs(plugIn));
        Assert.That(() => container.GetPlugIn<IOtherViewPlugIn>(), Throws.TypeOf<KeyNotFoundException>());
    }

    private interface IStubViewPlugIn : IViewPlugIn
    {
    }

    private interface IOtherViewPlugIn : IViewPlugIn
    {
    }

    private sealed class StubViewPlugIn : IStubViewPlugIn
    {
    }

    private sealed class StubObservableServer(int id) : IObservableGameServer
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public int Id => id;

        public IList<IGameMapInfo> Maps { get; } = [];

        public int RegisteredCount { get; private set; }

        public int UnregisteredCount { get; private set; }

        public ValueTask RegisterMapObserverAsync(Guid mapId, ILocateable worldObserver)
        {
            if (worldObserver is ISupportIdUpdate idUpdate)
            {
                idUpdate.Id = 7;
            }

            this.RegisteredCount++;
            this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.Maps)));
            return ValueTask.CompletedTask;
        }

        public ValueTask UnregisterMapObserverAsync(Guid mapId, ushort worldObserverId)
        {
            this.UnregisteredCount++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubJsRuntime : IJSRuntime
    {
        public List<string> VoidCalls { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => this.InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (typeof(TValue) == typeof(IJSVoidResult))
            {
                lock (this.VoidCalls)
                {
                    this.VoidCalls.Add(identifier);
                }

                return default;
            }

            object result = 42;
            return new((TValue)result);
        }
    }
}
