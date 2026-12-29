// <copyright file="WebMapAndItemEditorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.ItemEditor;
using HNMO.Web.Map;
using HNMO.Web.Map.Map;
using HNMO.Web.Shared;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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

    /// <summary>Covers <see cref="MonsterFilterMatch"/>, <see cref="Step"/>, and <see cref="MapObject"/> payloads.</summary>
    [Test]
    public void MapPayloadModelsPreserveValues()
    {
        var filter = new MonsterFilterMatch { Id = 42, Name = "Spider", X = 120, Y = 135 };
        var step = new Step(10, 20, 3);
        var mapObj = new MapObject { Id = 7, Name = "Hero", MapId = 2, X = 15, Y = 25, Direction = 6, NpcObjectKind = 1, Level = 350, MasterLevel = 50 };

        Assert.Multiple(() =>
        {
            Assert.That((filter.Id, filter.Name, filter.X, filter.Y), Is.EqualTo((42, "Spider", 120, 135)));
            Assert.That((step.X, step.Y, step.Direction), Is.EqualTo(((byte)10, (byte)20, 3)));
            Assert.That((mapObj.Id, mapObj.Name, mapObj.MapId, mapObj.X, mapObj.Y, mapObj.Direction, mapObj.NpcObjectKind, mapObj.Level, mapObj.MasterLevel), Is.EqualTo((7, "Hero", 2, (byte)15, (byte)25, 6, 1, 350, 50)));
        });
    }

    /// <summary>Covers <see cref="GameMapInfoExtensions"/> PNG stream/data-URL helpers and null guards.</summary>
    [Test]
    public void GameMapInfoExtensionsProducePngOutputs()
    {
        var terrain = new byte[3 + (256 * 256)];
        var info = new StubGameMapInfo(Guid.NewGuid(), 0, "Lorencia", terrain);

        using var stream = info.GetTerrainStream();
        var dataUrl = info.GetTerrainString();
        Assert.Multiple(() =>
        {
            Assert.That(stream.Length, Is.GreaterThan(0));
            Assert.That(dataUrl, Does.StartWith("data:image/png;base64,"));
            Assert.That(() => ((IGameMapInfo)null!).GetTerrainStream(), Throws.ArgumentNullException);
            Assert.That(() => ((IGameMapInfo)null!).GetTerrainString(), Throws.ArgumentNullException);
        });
    }

    /// <summary>Covers <see cref="TerrainController"/> 404 and PNG 200 responses.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TerrainControllerServesPngOrNotFoundAsync()
    {
        var (context, mapDef, _) = CreateMinimalMapContext();
        var server = GameServerProxy.Create(5, context);
        var controller = new TerrainController([server])
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        Assert.That(await controller.GetAsync(999, mapDef.GetId()).ConfigureAwait(false), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.GetAsync(5, Guid.NewGuid()).ConfigureAwait(false), Is.TypeOf<NotFoundResult>());

        var result = await controller.GetAsync(5, mapDef.GetId()).ConfigureAwait(false) as FileStreamResult;
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.ContentType, Is.EqualTo("image/png"));
            Assert.That(controller.Response.ContentLength, Is.EqualTo(result.FileStream.Length));
        });
        result?.FileStream.Dispose();
    }

    /// <summary>Covers <see cref="GameMapInfoAdapter"/> and <see cref="ObservableGameServerAdapter"/> initialization, observer add/remove, and disposal.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MapAndServerAdaptersTrackMapsAndObserversAsync()
    {
        var (context, mapDef, map) = CreateMinimalMapContext();
        using var mapAdapter = new GameMapInfoAdapter(map, subscribeEvents: true);
        Assert.Multiple(() =>
        {
            Assert.That(mapAdapter.Id, Is.EqualTo(mapDef.GetId()));
            Assert.That(mapAdapter.MapNumber, Is.EqualTo(mapDef.Number));
            Assert.That(mapAdapter.PlayerCount, Is.Zero);
        });

        using var serverAdapter = new ObservableGameServerAdapter(context);
        var mapsChanged = 0;
        serverAdapter.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ObservableGameServerAdapter.Maps))
            {
                mapsChanged++;
            }
        };

        await serverAdapter.InitializeAsync(withMapInfos: false).ConfigureAwait(false);
        Assert.That(serverAdapter.Maps, Is.Empty);

        await serverAdapter.InitializeAsync(withMapInfos: true).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(serverAdapter.Id, Is.EqualTo(context.Id));
            Assert.That(serverAdapter.Maps, Has.Count.EqualTo(1));
            Assert.That(mapsChanged, Is.EqualTo(1));
        });

        var observer = new StubWorldObserver { Id = 123, CurrentMap = map };
        await serverAdapter.RegisterMapObserverAsync(mapDef.GetId(), observer).ConfigureAwait(false);
        Assert.That(map.GetObject(observer.Id), Is.SameAs(observer));

        await serverAdapter.UnregisterMapObserverAsync(mapDef.GetId(), observer.Id).ConfigureAwait(false);
        Assert.That(map.GetObject(observer.Id), Is.Null);

        // Missing map IDs are safe no-ops; double Dispose is idempotent.
        await serverAdapter.RegisterMapObserverAsync(Guid.NewGuid(), observer).ConfigureAwait(false);
        await serverAdapter.UnregisterMapObserverAsync(Guid.NewGuid(), observer.Id).ConfigureAwait(false);
        serverAdapter.Dispose();
        serverAdapter.Dispose();
    }

    /// <summary>Covers <see cref="StorageViewModelFactory"/> for all <see cref="StorageType"/> variants and invalid enum handling.</summary>
    [Test]
    public void StorageViewModelFactorySupportsAllStorageTypes()
    {
        var storage = new Model.ItemStorage();
        Assert.Multiple(() =>
        {
            Assert.That(StorageViewModelFactory.CreateViewModel(storage, StorageType.Merchant), Has.Property("Rows").EqualTo(15).And.Property("Columns").EqualTo(8).And.Property("StartSlot").EqualTo((byte)0));
            Assert.That(StorageViewModelFactory.CreateViewModel(storage, StorageType.Inventory), Has.Property("Rows").EqualTo(8).And.Property("Columns").EqualTo(8).And.Property("StartSlot").EqualTo((byte)12));
            Assert.That(StorageViewModelFactory.CreateViewModel(storage, StorageType.InventoryExtension, extensionIndex: 1), Has.Property("Rows").EqualTo(4).And.Property("Columns").EqualTo(8).And.Property("StartSlot").EqualTo((byte)108));
            Assert.That(StorageViewModelFactory.CreateViewModel(storage, StorageType.PersonalStore, inventoryExtensions: 2), Has.Property("Rows").EqualTo(4).And.Property("Columns").EqualTo(8).And.Property("StartSlot").EqualTo((byte)140));
            Assert.That(StorageViewModelFactory.CreateViewModel(storage, StorageType.Vault), Has.Property("Rows").EqualTo(15).And.Property("Columns").EqualTo(8).And.Property("StartSlot").EqualTo((byte)0));
            Assert.That(StorageViewModelFactory.CreateViewModel(storage, StorageType.VaultExtension), Has.Property("Rows").EqualTo(15).And.Property("Columns").EqualTo(8).And.Property("StartSlot").EqualTo((byte)120));
            Assert.That(() => StorageViewModelFactory.CreateViewModel(null!, StorageType.Inventory), Throws.ArgumentNullException);
            Assert.That(() => StorageViewModelFactory.CreateViewModel(storage, (StorageType)99), Throws.TypeOf<ArgumentOutOfRangeException>());
        });
    }

    /// <summary>Covers <see cref="ItemExtensions.MoveLeft"/>, <see cref="ItemExtensions.MoveUp"/>, boundary clamping, and out-of-range slots.</summary>
    [Test]
    public void ItemExtensionsEdgeMovesAndBoundsClamping()
    {
        var storage = new Model.ItemStorage();
        var vm = StorageViewModelFactory.CreateViewModel(storage, StorageType.Inventory);
        var item = new Model.Item { Definition = new Model.ItemDefinition { Group = 14, Number = 1, Width = 1, Height = 1 }, ItemSlot = 12 };
        storage.Items.Add(item);

        // Top-left corner cannot move left or up.
        Assert.Multiple(() =>
        {
            Assert.That(item.MoveLeft(vm), Is.False);
            Assert.That(item.MoveUp(vm), Is.False);
            Assert.That(item.ItemSlot, Is.EqualTo((byte)12));
        });

        // Move right & down then back left & up.
        Assert.That(item.MoveRight(vm), Is.True);
        Assert.That(item.MoveDown(vm), Is.True);
        Assert.That(item.ItemSlot, Is.EqualTo((byte)21));
        Assert.That(item.MoveLeft(vm), Is.True);
        Assert.That(item.MoveUp(vm), Is.True);
        Assert.That(item.ItemSlot, Is.EqualTo((byte)12));

        // Bottom-right corner cannot move right or down; out-of-range slot cannot move.
        item.ItemSlot = (byte)(vm.EndSlot - 1);
        Assert.Multiple(() =>
        {
            Assert.That(item.MoveRight(vm), Is.False);
            Assert.That(item.MoveDown(vm), Is.False);
        });
        item.ItemSlot = 0;
        Assert.That(item.MoveRight(vm), Is.False);
    }

    /// <summary>Covers multi-tile placement, full-storage detection, drop coordinates, and equip-slot compatibility.</summary>
    [Test]
    public void InventoryPlacementMultiTileFullStorageDropAndEquip()
    {
        var storage = new Model.ItemStorage();
        var vm = StorageViewModelFactory.CreateViewModel(storage, StorageType.Inventory);
        var fullDef = new Model.ItemDefinition { Group = 0, Number = 1, Width = 8, Height = 8 };
        var bigSword = new Model.ItemDefinition { Group = 0, Number = 2, Width = 2, Height = 3 };
        var swordItem = new Model.Item { Definition = bigSword };

        Assert.Multiple(() =>
        {
            Assert.That(InventoryPlacementService.GetDropPosition(vm, swordItem, -1, 0), Is.Null);
            Assert.That(InventoryPlacementService.GetDropPosition(vm, swordItem, 0, 0, boxSize: 0), Is.Null);
            Assert.That(InventoryPlacementService.GetDropPosition(vm, swordItem, 7 * 42, 0), Is.Null);
            Assert.That(InventoryPlacementService.GetDropPosition(vm, swordItem, 2 * 42, 1 * 42), Is.EqualTo(((byte)2, (byte)1)));
        });

        storage.Items.Add(new Model.Item { Definition = fullDef, ItemSlot = 12 });
        Assert.That(InventoryPlacementService.FindFreeSlot([vm], swordItem), Is.Null);

        var handSlot = new Model.ItemSlotType();
        handSlot.ItemSlots.Add(0);
        var weapon = new Model.Item { Definition = new Model.ItemDefinition { Group = 0, Number = 5, Width = 1, Height = 2, ItemSlot = handSlot }, ItemSlot = 12 };
        Assert.Multiple(() =>
        {
            Assert.That(InventoryPlacementService.CanEquipItem(vm, weapon, 0), Is.True);
            Assert.That(InventoryPlacementService.CanEquipItem(vm, weapon, 1), Is.False);
            Assert.That(InventoryPlacementService.CanEquipItem(vm, weapon, 12), Is.False);
        });

        storage.Items.Add(new Model.Item { Definition = weapon.Definition, ItemSlot = 0 });
        Assert.That(InventoryPlacementService.CanEquipItem(vm, weapon, 0), Is.False);
    }

    private static (IGameServerContext Context, Model.GameMapDefinition MapDef, GameMap Map) CreateMinimalMapContext()
    {
        var config = new Model.GameConfiguration();
        var mapDef = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 0, Name = "Lorencia", TerrainData = new byte[3 + (256 * 256)] };
        config.Maps.Add(mapDef);
        var map = new GameMap(mapDef);
        var context = GameServerContextProxy.Create(5, config, mapDef, map);
        return (context, mapDef, map);
    }

    private sealed record StubGameMapInfo(Guid Id, short MapNumber, string MapName, byte[]? TerrainData) : IGameMapInfo
    {
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
            }

            remove
            {
            }
        }

        public IList<IPlayerInfo> Players { get; } = [];

        public int PlayerCount => this.Players.Count;
    }

    /// <summary>Proxy implementing <see cref="IGameServerContext"/> for minimal map/server adapter tests.</summary>
    public class GameServerContextProxy : DispatchProxy
    {
        private byte _id;
        private GameConfiguration _configuration = null!;
        private GameMapDefinition _mapDef = null!;
        private GameMap _map = null!;

        internal static IGameServerContext Create(byte id, GameConfiguration configuration, GameMapDefinition mapDef, GameMap map)
        {
            var proxy = Create<IGameServerContext, GameServerContextProxy>();
            var self = (GameServerContextProxy)(object)proxy;
            self._id = id;
            self._configuration = configuration;
            self._mapDef = mapDef;
            self._map = map;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            "get_Id" => this._id,
            "get_Configuration" => this._configuration,
            "GetMapAsync" => new ValueTask<GameMap?>(args?[0] is GameMapDefinition d && d.GetId() == this._mapDef.GetId() ? this._map : null),
            _ => throw new NotSupportedException(targetMethod?.Name),
        };
    }

    private interface ICombinedGameServer : IGameServer, IGameServerContextProvider
    {
    }

    /// <summary>Proxy implementing <see cref="IGameServer"/> and <see cref="IGameServerContextProvider"/> for <see cref="TerrainController"/> tests.</summary>
    public class GameServerProxy : DispatchProxy
    {
        private int _id;
        private IGameServerContext _context = null!;

        internal static IGameServer Create(int id, IGameServerContext context)
        {
            var proxy = Create<ICombinedGameServer, GameServerProxy>();
            var self = (GameServerProxy)(object)proxy;
            self._id = id;
            self._context = context;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            "get_Id" => this._id,
            "get_Context" => this._context,
            _ => throw new NotSupportedException(targetMethod?.Name),
        };
    }

    private sealed class StubWorldObserver : ILocateable, ISupportIdUpdate
    {
        public ushort Id { get; set; }

        public GameMap? CurrentMap { get; set; }

        public HNMO.Pathfinding.Point Position { get; set; }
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
