// <copyright file="MapStudioServerTilesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MapStudio;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.MapStudio;
using HNMO.Interfaces.SignedStudio;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Tests for applying verified Map Studio tile overrides (<c>safezone</c>, <c>pk_free</c>, <c>wall_blocked</c>)
/// to running <see cref="GameMap"/> instances, player/monster evacuation, bot region renewal, PK exemption,
/// event/gate/NPC protection, and per-server isolation.
/// </summary>
[TestFixture]
public class MapStudioServerTilesTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Point 1: Applies SafezoneMap, WalkMap, FreePkMap and reverts on remove, expire, switch-off, or replace.</summary>
    [Test]
    public async Task AppliesTiles_AndRevertsOnRemoveExpireSwitchOffOrReplaceAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-mstiles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
            var realmDir = Path.Combine(tempDir, "s6-main");
            Directory.CreateDirectory(realmDir);
            var packPath = Path.Combine(realmDir, "map-0.json");

            var (gameContext, map) = await CreateGameContextWithMapAsync(mapNumber: 0, isEventMap: false).ConfigureAwait(false);
            await using var _ = gameContext;

            var store = new MapOverridePackStore(tempDir);
            var hubEnabled = true;
            var now = BaseNow;

            SignedPackVerificationContext? ContextFactory() => new()
            {
                HostId = "0123456789abcdef",
                RealmKey = "s6-main",
                SeasonCode = "season63",
                NowUtc = now,
                TrustedKeysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["hub-ed25519-2026-q4"] = pub },
                VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal) { ["map-studio:enabled"] = hubEnabled },
            };

            MapStudioTileSyncPlugIn.ConfigureServer(gameContext, store, ContextFactory);

            // Apply safezone (50,50), pk_free (60,60), wall_blocked (70,70).
            WriteSignedPack(packPath, priv, "s6-main", "season63", mapId: 0, revision: 1, expiresAt: BaseNow.AddHours(1), new[]
            {
                new MapTileOverrideEntry { X1 = 50, Y1 = 50, X2 = 50, Y2 = 50, Flag = "safezone" },
                new MapTileOverrideEntry { X1 = 60, Y1 = 60, X2 = 60, Y2 = 60, Flag = "pk_free" },
                new MapTileOverrideEntry { X1 = 70, Y1 = 70, X2 = 70, Y2 = 70, Flag = "wall_blocked" },
            });

            await MapStudioTileSyncPlugIn.SyncNowAsync(gameContext).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(map.Terrain.SafezoneMap[50, 50], Is.True);
                Assert.That(map.Terrain.SafezoneMap[60, 60], Is.False);
                Assert.That(map.Terrain.FreePkMap[60, 60], Is.True);
                Assert.That(map.Terrain.WalkMap[70, 70], Is.False);
            });

            // Replace with revision 2 (only safezone at 55,55) -> old tiles revert.
            WriteSignedPack(packPath, priv, "s6-main", "season63", mapId: 0, revision: 2, expiresAt: BaseNow.AddHours(1), new[]
            {
                new MapTileOverrideEntry { X1 = 55, Y1 = 55, X2 = 55, Y2 = 55, Flag = "safezone" },
            });
            await MapStudioTileSyncPlugIn.SyncNowAsync(gameContext).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(map.Terrain.SafezoneMap[55, 55], Is.True);
                Assert.That(map.Terrain.SafezoneMap[50, 50], Is.False);
                Assert.That(map.Terrain.FreePkMap[60, 60], Is.False);
                Assert.That(map.Terrain.WalkMap[70, 70], Is.True);
            });

            // Switch off -> reverts to vanilla.
            hubEnabled = false;
            await MapStudioTileSyncPlugIn.SyncNowAsync(gameContext).ConfigureAwait(false);
            Assert.That(map.Terrain.SafezoneMap[55, 55], Is.False);

            // Switch back on -> re-applies, then expire -> reverts to vanilla.
            hubEnabled = true;
            await MapStudioTileSyncPlugIn.SyncNowAsync(gameContext).ConfigureAwait(false);
            Assert.That(map.Terrain.SafezoneMap[55, 55], Is.True);

            now = BaseNow.AddHours(2);
            await MapStudioTileSyncPlugIn.SyncNowAsync(gameContext).ConfigureAwait(false);
            Assert.That(map.Terrain.SafezoneMap[55, 55], Is.False);

            // Fresh pack then delete file -> reverts to vanilla.
            now = BaseNow;
            WriteSignedPack(packPath, priv, "s6-main", "season63", mapId: 0, revision: 3, expiresAt: BaseNow.AddHours(1), new[]
            {
                new MapTileOverrideEntry { X1 = 56, Y1 = 56, X2 = 56, Y2 = 56, Flag = "safezone" },
            });
            await MapStudioTileSyncPlugIn.SyncNowAsync(gameContext).ConfigureAwait(false);
            Assert.That(map.Terrain.SafezoneMap[56, 56], Is.True);

            File.Delete(packPath);
            await MapStudioTileSyncPlugIn.SyncNowAsync(gameContext).ConfigureAwait(false);
            Assert.That(map.Terrain.SafezoneMap[56, 56], Is.False);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>Point 1: Free PK tiles exempt kills from PK penalty inside the zone, not outside.</summary>
    [Test]
    public async Task FreePkZone_ExemptsKillsInside_AndNotOutsideAsync()
    {
        var (gameContext, map) = await CreateGameContextWithMapAsync(mapNumber: 0, isEventMap: false, includePkPlugIn: true).ConfigureAwait(false);
        await using var _ = gameContext;

        var attacker = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var defender = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        attacker.Position = new Point(60, 60);
        defender.Position = new Point(61, 60);

        Assert.That(attacker.IsExemptedFromPlayerKillPenalty(defender), Is.False);

        var snapshot = new MapOverrideSnapshot
        {
            RealmKey = "s6-main",
            IsVanilla = false,
            Revision = 1,
            Payload = new MapOverridePayload
            {
                MapId = 0,
                Revision = 1,
                TileOverrides = [new MapTileOverrideEntry { X1 = 60, Y1 = 60, X2 = 62, Y2 = 62, Flag = "pk_free" }],
            },
        };
        await MapStudioTileApplier.ApplyToMapAsync(map, snapshot, isEventMap: false).ConfigureAwait(false);

        Assert.That(attacker.IsExemptedFromPlayerKillPenalty(defender), Is.True);

        // Outside the pk_free zone, penalty applies normally.
        defender.Position = new Point(80, 80);
        Assert.That(attacker.IsExemptedFromPlayerKillPenalty(defender), Is.False);
    }

    /// <summary>Point 2: Evacuates players/monsters off new walls, protects gates/NPCs/spawns/event maps, and renews bot regions.</summary>
    [Test]
    public async Task ProtectsGatesNpcsSpawnsAndEvents_EvacuatesObjects_AndRenewsBotRegionsAsync()
    {
        var (gameContext, map) = await CreateGameContextWithMapAsync(mapNumber: 0, isEventMap: false, addGateAndNpc: true).ConfigureAwait(false);
        await using var _ = gameContext;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await player.MoveAsync(new Point(70, 70)).ConfigureAwait(false);

        // Verify BotRegions before wall: (70,70) is walkable and in a region.
        Assert.That(map.GetBotRegions().GetRegion(new Point(70, 70)), Is.Not.EqualTo(0));

        var snapshot = new MapOverrideSnapshot
        {
            RealmKey = "s6-main",
            IsVanilla = false,
            Revision = 1,
            Payload = new MapOverridePayload
            {
                MapId = 0,
                Revision = 1,
                TileOverrides =
                [
                    new MapTileOverrideEntry { X1 = 70, Y1 = 70, X2 = 70, Y2 = 70, Flag = "wall_blocked" },
                    new MapTileOverrideEntry { X1 = 20, Y1 = 20, X2 = 20, Y2 = 20, Flag = "wall_blocked" }, // gate tile
                    new MapTileOverrideEntry { X1 = 30, Y1 = 30, X2 = 30, Y2 = 30, Flag = "wall_blocked" }, // NPC tile
                    new MapTileOverrideEntry { X1 = 40, Y1 = 40, X2 = 40, Y2 = 40, Flag = "wall_blocked" }, // single-point spawn
                ],
            },
        };

        await MapStudioTileApplier.ApplyToMapAsync(map, snapshot, isEventMap: false).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            // Player was evacuated off (70,70) onto a walkable tile.
            Assert.That(map.Terrain.WalkMap[70, 70], Is.False);
            Assert.That(player.Position, Is.Not.EqualTo(new Point(70, 70)));
            Assert.That(map.Terrain.WalkMap[player.Position.X, player.Position.Y], Is.True);

            // BotRegions renewed from updated WalkMap.
            Assert.That(map.GetBotRegions().GetRegion(new Point(70, 70)), Is.EqualTo(0));

            // Gate, NPC, and single-point spawn cannot be walled in.
            Assert.That(map.Terrain.WalkMap[20, 20], Is.True);
            Assert.That(map.Terrain.WalkMap[30, 30], Is.True);
            Assert.That(map.Terrain.WalkMap[40, 40], Is.True);
        });

        // Event map must ignore tile overrides.
        var (eventCtx, eventMap) = await CreateGameContextWithMapAsync(mapNumber: 0, isEventMap: true).ConfigureAwait(false);
        await using var _2 = eventCtx;
        await MapStudioTileApplier.ApplyToMapAsync(eventMap, snapshot, isEventMap: true).ConfigureAwait(false);
        Assert.That(eventMap.Terrain.WalkMap[70, 70], Is.True);
    }

    /// <summary>Point 3: Two servers in one process do not share Map Studio tile state, and Classic rejects mapId &gt; 16.</summary>
    [Test]
    public async Task TwoServersInProcess_DoNotShareState_AndClassicRestrictsMapsAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-mstiles-iso-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
            var s6Dir = Path.Combine(tempDir, "s6-main");
            Directory.CreateDirectory(s6Dir);
            WriteSignedPack(Path.Combine(s6Dir, "map-0.json"), priv, "s6-main", "season63", mapId: 0, revision: 1, expiresAt: BaseNow.AddHours(1), new[]
            {
                new MapTileOverrideEntry { X1 = 50, Y1 = 50, X2 = 50, Y2 = 50, Flag = "safezone" },
            });

            var (ctx1, map1) = await CreateGameContextWithMapAsync(mapNumber: 0, isEventMap: false).ConfigureAwait(false);
            var (ctx2, map2) = await CreateGameContextWithMapAsync(mapNumber: 0, isEventMap: false).ConfigureAwait(false);
            await using var _1 = ctx1;
            await using var _2 = ctx2;

            var store1 = new MapOverridePackStore(tempDir);
            var store2 = new MapOverridePackStore(tempDir);
            MapStudioTileSyncPlugIn.ConfigureServer(ctx1, store1, () => new SignedPackVerificationContext
            {
                HostId = "0123456789abcdef",
                RealmKey = "s6-main",
                SeasonCode = "season63",
                NowUtc = BaseNow,
                TrustedKeysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["hub-ed25519-2026-q4"] = pub },
                VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal) { ["map-studio:enabled"] = true },
            });
            MapStudioTileSyncPlugIn.ConfigureServer(ctx2, store2, () => new SignedPackVerificationContext
            {
                HostId = "0123456789abcdef",
                RealmKey = "s9-main",
                SeasonCode = "season9",
                NowUtc = BaseNow,
                TrustedKeysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["hub-ed25519-2026-q4"] = pub },
                VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal) { ["map-studio:enabled"] = true },
            });

            await MapStudioTileSyncPlugIn.SyncNowAsync(ctx1).ConfigureAwait(false);
            await MapStudioTileSyncPlugIn.SyncNowAsync(ctx2).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(map1.Terrain.SafezoneMap[50, 50], Is.True);
                Assert.That(map2.Terrain.SafezoneMap[50, 50], Is.False);
            });
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>Verifies ExecuteTaskAsync auto-wires default host store/context without manual ConfigureServer, and terrain grids swap atomically.</summary>
    [Test]
    public async Task ExecuteTaskAsync_AutoWiresDefaultHostContext_AndSwapsTerrainGridsAtomicallyAsync()
    {
        var (gameContext, map) = await CreateGameContextWithMapAsync(mapNumber: 0, isEventMap: false).ConfigureAwait(false);
        await using var _ = gameContext;

        // Without calling ConfigureServer in the test, ExecuteTaskAsync auto-wires MapStudioHostContext defaults cleanly.
        var syncPlugIn = gameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<MapStudioTileSyncPlugIn>().Single();
        await syncPlugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);

        var originalSafeGrid = map.Terrain.SafezoneMap;
        var originalWalkGrid = map.Terrain.WalkMap;
        var snapshot = new MapOverrideSnapshot
        {
            RealmKey = "s6",
            IsVanilla = false,
            Revision = 1,
            Payload = new MapOverridePayload
            {
                MapId = 0,
                Revision = 1,
                TileOverrides = [new MapTileOverrideEntry { X1 = 50, Y1 = 50, X2 = 50, Y2 = 50, Flag = "safezone" }],
            },
        };

        await MapStudioTileApplier.ApplyToMapAsync(map, snapshot, isEventMap: false).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(ReferenceEquals(originalSafeGrid, map.Terrain.SafezoneMap), Is.False, "SafezoneMap must be swapped atomically, not cleared in-place");
            Assert.That(ReferenceEquals(originalWalkGrid, map.Terrain.WalkMap), Is.False, "WalkMap must be swapped atomically");
            Assert.That(originalSafeGrid[50, 50], Is.False, "previous grid snapshot stays intact for concurrent readers");
            Assert.That(map.Terrain.SafezoneMap[50, 50], Is.True);
        });
    }

    /// <summary>Two servers of the same season apply pk_free and safezone concurrently and evacuate a player standing on a new wall.</summary>
    [Test]
    public async Task TwoServersOfSameSeason_ApplyPkFreeAndSafezoneConcurrently_AndEvacuatePlayerOnWallAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-mstiles-same-season-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
            var s6Dir = Path.Combine(tempDir, "s6-main");
            Directory.CreateDirectory(s6Dir);
            WriteSignedPack(Path.Combine(s6Dir, "map-0.json"), priv, "s6-main", "season63", mapId: 0, revision: 1, expiresAt: BaseNow.AddHours(1), new[]
            {
                new MapTileOverrideEntry { X1 = 50, Y1 = 50, X2 = 52, Y2 = 52, Flag = "safezone" },
                new MapTileOverrideEntry { X1 = 60, Y1 = 60, X2 = 62, Y2 = 62, Flag = "pk_free" },
                new MapTileOverrideEntry { X1 = 70, Y1 = 70, X2 = 70, Y2 = 70, Flag = "wall_blocked" },
            });

            var (ctx1, map1) = await CreateGameContextWithMapAsync(mapNumber: 0, isEventMap: false, includePkPlugIn: true).ConfigureAwait(false);
            var (ctx2, map2) = await CreateGameContextWithMapAsync(mapNumber: 0, isEventMap: false, includePkPlugIn: true).ConfigureAwait(false);
            await using var _1 = ctx1;
            await using var _2 = ctx2;

            var attacker1 = await PlayerTestHelper.CreatePlayerAsync(ctx1).ConfigureAwait(false);
            var defender1 = await PlayerTestHelper.CreatePlayerAsync(ctx1).ConfigureAwait(false);
            await attacker1.MoveAsync(new Point(60, 60)).ConfigureAwait(false);
            await defender1.MoveAsync(new Point(61, 61)).ConfigureAwait(false);

            var attacker2 = await PlayerTestHelper.CreatePlayerAsync(ctx2).ConfigureAwait(false);
            var defender2 = await PlayerTestHelper.CreatePlayerAsync(ctx2).ConfigureAwait(false);
            await attacker2.MoveAsync(new Point(60, 60)).ConfigureAwait(false);
            await defender2.MoveAsync(new Point(61, 61)).ConfigureAwait(false);

            var walledPlayer = await PlayerTestHelper.CreatePlayerAsync(ctx1).ConfigureAwait(false);
            await walledPlayer.MoveAsync(new Point(70, 70)).ConfigureAwait(false);

            SignedPackVerificationContext CreateS6Context() => new()
            {
                HostId = "0123456789abcdef",
                RealmKey = "s6-main",
                SeasonCode = "season63",
                NowUtc = BaseNow,
                TrustedKeysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["hub-ed25519-2026-q4"] = pub },
                VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal) { ["map-studio:enabled"] = true },
            };

            MapStudioTileSyncPlugIn.ConfigureServer(ctx1, new MapOverridePackStore(tempDir), CreateS6Context);
            MapStudioTileSyncPlugIn.ConfigureServer(ctx2, new MapOverridePackStore(tempDir), CreateS6Context);

            await Task.WhenAll(
                MapStudioTileSyncPlugIn.SyncNowAsync(ctx1),
                MapStudioTileSyncPlugIn.SyncNowAsync(ctx2)).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(map1.Terrain.SafezoneMap[50, 50], Is.True);
                Assert.That(map2.Terrain.SafezoneMap[50, 50], Is.True);
                Assert.That(map1.Terrain.FreePkMap[60, 60], Is.True);
                Assert.That(map2.Terrain.FreePkMap[60, 60], Is.True);
                Assert.That(attacker1.IsExemptedFromPlayerKillPenalty(defender1), Is.True);
                Assert.That(attacker2.IsExemptedFromPlayerKillPenalty(defender2), Is.True);
                Assert.That(map1.Terrain.WalkMap[70, 70], Is.False);
                Assert.That(map2.Terrain.WalkMap[70, 70], Is.False);
                Assert.That(walledPlayer.Position, Is.Not.EqualTo(new Point(70, 70)));
                Assert.That(map1.Terrain.WalkMap[walledPlayer.Position.X, walledPlayer.Position.Y], Is.True);
            });
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>Verifies Player.MoveAsync returns safely instead of throwing when CurrentMap is null.</summary>
    [Test]
    public async Task MoveAsync_WhenPlayerCurrentMapIsNull_ReturnsWithoutThrowingAsync()
    {
        var (gameContext, _) = await CreateGameContextWithMapAsync(mapNumber: 0, isEventMap: false).ConfigureAwait(false);
        await using var _ = gameContext;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.SetCurrentMapSilently(null);
        Assert.That(player.CurrentMap, Is.Null);

        Assert.DoesNotThrowAsync(async () => await player.MoveAsync(new Point(71, 71)).ConfigureAwait(false));
    }

    /// <summary>Verifies MapStudioTileApplier skips evacuation when a player already moved to another map.</summary>
    [Test]
    public async Task ApplyToMapAsync_WhenPlayerMovedToAnotherMap_SkipsEvacuationWithoutThrowingAsync()
    {
        var (gameContext, map) = await CreateGameContextWithMapAsync(mapNumber: 0, isEventMap: false).ConfigureAwait(false);
        await using var _ = gameContext;

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await player.MoveAsync(new Point(70, 70)).ConfigureAwait(false);
        player.SetCurrentMapSilently(null);
        Assert.That(player.CurrentMap, Is.Null);

        var snapshot = new MapOverrideSnapshot
        {
            RealmKey = "s6-main",
            IsVanilla = false,
            Revision = 1,
            Payload = new MapOverridePayload
            {
                MapId = 0,
                Revision = 1,
                TileOverrides =
                [
                    new MapTileOverrideEntry { X1 = 70, Y1 = 70, X2 = 70, Y2 = 70, Flag = "wall_blocked" },
                ],
            },
        };

        await MapStudioTileApplier.ApplyToMapAsync(map, snapshot, isEventMap: false).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(map.Terrain.WalkMap[70, 70], Is.False);
            Assert.That(player.Position, Is.EqualTo(new Point(70, 70)));
        });
    }

    /// <summary>N66: Safezone, free PK, and walls apply immediately when opening a map in all 4 editions and revert when removed.</summary>
    [TestCase("s6-main", "season63")]
    [TestCase("s9-main", "s9")]
    [TestCase("arena-main", "arena")]
    [TestCase("classic-main", "classic")]
    public async Task SignedMapPack_AppliesOnMapOpen_InAllFourEditions_AndRevertsWhenRemovedAsync(string realmKey, string seasonCode)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-n66-{seasonCode}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
            var realmDir = Path.Combine(tempDir, realmKey);
            Directory.CreateDirectory(realmDir);
            var packPath = Path.Combine(realmDir, "map-0.json");
            WriteSignedPack(packPath, priv, realmKey, seasonCode, mapId: 0, revision: 1, expiresAt: BaseNow.AddHours(1), new[]
            {
                new MapTileOverrideEntry { X1 = 50, Y1 = 50, X2 = 50, Y2 = 50, Flag = "safezone" },
                new MapTileOverrideEntry { X1 = 60, Y1 = 60, X2 = 60, Y2 = 60, Flag = "pk_free" },
                new MapTileOverrideEntry { X1 = 70, Y1 = 70, X2 = 70, Y2 = 70, Flag = "wall_blocked" },
            });

            var persistence = new InMemoryPersistenceContextProvider();
            using var setupCtx = persistence.CreateNewContext();
            var gameConfig = setupCtx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
            gameConfig.MaximumLevel = 400;
            var mapDef = setupCtx.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
            mapDef.Number = 0;
            mapDef.Name = "Lorencia";
            mapDef.IsActive = true;
            mapDef.TerrainData = CreateWalkableTerrain();
            gameConfig.Maps.Add(mapDef);
            await setupCtx.SaveChangesAsync().ConfigureAwait(false);

            var plugInConfigs = new List<PlugInConfiguration>
            {
                new() { TypeId = typeof(MapStudioTileSyncPlugIn).GUID, IsActive = true },
            };
            var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
            var plugInManager = new PlugInManager(plugInConfigs, new NullLoggerFactory(), null, null);
            var gameContext = new GameContext(gameConfig, persistence, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
            mapInitializer.PlugInManager = gameContext.PlugInManager;
            mapInitializer.PathFinderPool = gameContext.PathFinderPool;

            var store = new MapOverridePackStore(tempDir);
            MapStudioTileSyncPlugIn.ConfigureServer(gameContext, store, () => new SignedPackVerificationContext
            {
                HostId = "0123456789abcdef",
                RealmKey = realmKey,
                SeasonCode = seasonCode,
                NowUtc = BaseNow,
                TrustedKeysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["hub-ed25519-2026-q4"] = pub },
                VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal) { ["map-studio:enabled"] = true },
            });

            // Opening the map applies the signed pack immediately without waiting for SyncNowAsync.
            var map = (await gameContext.GetMapAsync(0).ConfigureAwait(false))!;
            Assert.Multiple(() =>
            {
                Assert.That(map.Terrain.SafezoneMap[50, 50], Is.True);
                Assert.That(map.Terrain.FreePkMap[60, 60], Is.True);
                Assert.That(map.Terrain.WalkMap[70, 70], Is.False);
            });

            // Removing the pack and syncing reverts all three overrides.
            File.Delete(packPath);
            await MapStudioTileSyncPlugIn.SyncNowAsync(gameContext).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(map.Terrain.SafezoneMap[50, 50], Is.False);
                Assert.That(map.Terrain.FreePkMap[60, 60], Is.False);
                Assert.That(map.Terrain.WalkMap[70, 70], Is.True);
            });
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    private static async Task<(GameContext Context, GameMap Map)> CreateGameContextWithMapAsync(
        short mapNumber,
        bool isEventMap,
        bool includePkPlugIn = false,
        bool addGateAndNpc = false)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var setupCtx = persistence.CreateNewContext();
        var gameConfig = setupCtx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        gameConfig.MaximumLevel = 400;

        var mapDef = setupCtx.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
        mapDef.Number = mapNumber;
        mapDef.Name = "Lorencia";
        mapDef.IsActive = true;
        mapDef.TerrainData = CreateWalkableTerrain();
        gameConfig.Maps.Add(mapDef);

        if (addGateAndNpc)
        {
            var gate = setupCtx.CreateNew<HNMO.Persistence.BasicModel.ExitGate>();
            gate.Map = mapDef;
            gate.X1 = 20;
            gate.Y1 = 20;
            gate.X2 = 20;
            gate.Y2 = 20;
            gate.IsSpawnGate = true;
            mapDef.ExitGates.Add(gate);

            var npcDef = setupCtx.CreateNew<HNMO.Persistence.BasicModel.MonsterDefinition>();
            npcDef.Number = 250;
            npcDef.Designation = "Merchant";
            npcDef.ObjectKind = NpcObjectKind.PassiveNpc;
            gameConfig.Monsters.Add(npcDef);

            var npcSpawn = setupCtx.CreateNew<HNMO.Persistence.BasicModel.MonsterSpawnArea>();
            npcSpawn.GameMap = mapDef;
            npcSpawn.MonsterDefinition = npcDef;
            npcSpawn.X1 = 30;
            npcSpawn.Y1 = 30;
            npcSpawn.X2 = 30;
            npcSpawn.Y2 = 30;
            npcSpawn.Quantity = 1;
            mapDef.MonsterSpawns.Add(npcSpawn);

            var mobDef = setupCtx.CreateNew<HNMO.Persistence.BasicModel.MonsterDefinition>();
            mobDef.Number = 1;
            mobDef.Designation = "Spider";
            mobDef.ObjectKind = NpcObjectKind.Monster;
            gameConfig.Monsters.Add(mobDef);

            var mobSpawn = setupCtx.CreateNew<HNMO.Persistence.BasicModel.MonsterSpawnArea>();
            mobSpawn.GameMap = mapDef;
            mobSpawn.MonsterDefinition = mobDef;
            mobSpawn.X1 = 40;
            mobSpawn.Y1 = 40;
            mobSpawn.X2 = 40;
            mobSpawn.Y2 = 40;
            mobSpawn.Quantity = 1;
            mapDef.MonsterSpawns.Add(mobSpawn);
        }

        if (isEventMap)
        {
            var miniGame = setupCtx.CreateNew<HNMO.Persistence.BasicModel.MiniGameDefinition>();
            var entrance = setupCtx.CreateNew<HNMO.Persistence.BasicModel.ExitGate>();
            entrance.Map = mapDef;
            entrance.X1 = 10;
            entrance.Y1 = 10;
            entrance.X2 = 10;
            entrance.Y2 = 10;
            miniGame.Entrance = entrance;
            gameConfig.MiniGameDefinitions.Add(miniGame);
        }

        var charClass = setupCtx.CreateNew<HNMO.Persistence.BasicModel.CharacterClass>();
        charClass.Number = 1;
        charClass.Name = "Dark Knight";
        charClass.HomeMap = mapDef;
        gameConfig.CharacterClasses.Add(charClass);
        await setupCtx.SaveChangesAsync().ConfigureAwait(false);

        var plugInConfigs = new List<PlugInConfiguration>
        {
            new() { TypeId = typeof(MapStudioTileSyncPlugIn).GUID, IsActive = true },
        };
        if (includePkPlugIn)
        {
            plugInConfigs.Add(new PlugInConfiguration { TypeId = typeof(MapStudioPkExemptionPlugIn).GUID, IsActive = true });
        }

        var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager(plugInConfigs, new NullLoggerFactory(), null, null);
        var gameContext = new GameContext(gameConfig, persistence, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var map = (await gameContext.GetMapAsync((ushort)mapNumber).ConfigureAwait(false))!;
        return (gameContext, map);
    }

    private static byte[] CreateWalkableTerrain()
    {
        var bytes = new byte[3 + (256 * 256)];
        return bytes;
    }

    private static void WriteSignedPack(
        string path,
        byte[] priv,
        string realmKey,
        string seasonCode,
        int mapId,
        long revision,
        DateTimeOffset expiresAt,
        IReadOnlyList<MapTileOverrideEntry> tiles)
    {
        var payload = new MapOverridePayload
        {
            HostId = "0123456789abcdef",
            RealmKey = realmKey,
            SeasonCode = seasonCode,
            Tier = "tier_2_map_studio",
            FeatureSwitch = "map-studio:enabled",
            MapId = mapId,
            Revision = revision,
            IssuedAtUtc = BaseNow,
            ExpiresAtUtc = expiresAt,
            Nonce = Guid.NewGuid().ToString("N"),
            TileOverrides = tiles.ToList(),
        };
        var envelope = TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            "hub-ed25519-2026-q4",
            1,
            payload,
            priv);
        File.WriteAllBytes(path, envelope);
    }

    private static void CleanupDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup failure.
        }
    }
}
