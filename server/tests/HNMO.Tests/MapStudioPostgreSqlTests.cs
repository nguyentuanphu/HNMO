// <copyright file="MapStudioPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MapStudio;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.MapStudio;
using HNMO.Interfaces;
using HNMO.Interfaces.SignedStudio;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// PostgreSQL integration tests for Map Studio tile overrides:
/// <c>pk_free</c> and <c>safezone</c> on two servers of one season at once, and a persisted player
/// standing on a square that becomes a wall. Set <c>HNMO_TEST_POSTGRES</c> to run.
/// </summary>
[TestFixture]
internal class MapStudioPostgreSqlTests
{
    private readonly string _databaseName = "hnmo_mapstudio_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider? _contextProvider;
    private GameConfiguration? _configuration;

    /// <summary>Creates a disposable PostgreSQL database and initializes Season 6.3 data.</summary>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL Map Studio tests.");
        }

        var server = new NpgsqlConnectionStringBuilder(connectionString);
        var databaseConnection = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={this._databaseName};Command Timeout=120;Maximum Pool Size=50;";
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider(databaseConnection));

        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        var maintenance = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false };
        await using (var connection = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var create = connection.CreateCommand();
            create.CommandText = $"CREATE DATABASE \"{this._databaseName}\"";
            await create.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        this._contextProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this._contextProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await new Persistence.Initialization.Version075.DataInitialization(this._contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = this._contextProvider.CreateNewConfigurationContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
    }

    /// <summary>Drops the disposable PostgreSQL database.</summary>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        if (this._connectionSettings is null)
        {
            return;
        }

        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var context = new EntityDataContext();
            await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>
    /// Verifies <c>pk_free</c> and <c>safezone</c> on two servers of one season at once, and a player
    /// standing on a square that becomes a wall, against live PostgreSQL persistence.
    /// </summary>
    [Test]
    public async Task TwoServersOneSeason_PkFreeSafezone_AndWallEvacuation_OnPostgreSqlAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-mspg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
            var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
            var s6Dir = Path.Combine(tempDir, "s6-main");
            Directory.CreateDirectory(s6Dir);
            var plugInConfigs = new System.Collections.Generic.List<PlugInConfiguration>
            {
                new() { TypeId = typeof(MapStudioTileSyncPlugIn).GUID, IsActive = true },
                new() { TypeId = typeof(MapStudioPkExemptionPlugIn).GUID, IsActive = true },
            };

            var init1 = new MapInitializer(this._configuration!, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
            var pm1 = new PlugInManager(plugInConfigs, new NullLoggerFactory(), null, null);
            await using var ctx1 = new GameContext(this._configuration!, this._contextProvider!, init1, new NullLoggerFactory(), pm1, NullDropGenerator.Instance, new ConfigurationChangeMediator());
            init1.PlugInManager = ctx1.PlugInManager;
            init1.PathFinderPool = ctx1.PathFinderPool;

            var init2 = new MapInitializer(this._configuration!, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
            var pm2 = new PlugInManager(plugInConfigs, new NullLoggerFactory(), null, null);
            await using var ctx2 = new GameContext(this._configuration!, this._contextProvider!, init2, new NullLoggerFactory(), pm2, NullDropGenerator.Instance, new ConfigurationChangeMediator());
            init2.PlugInManager = ctx2.PlugInManager;
            init2.PathFinderPool = ctx2.PathFinderPool;

            var map1 = (await ctx1.GetMapAsync(0).ConfigureAwait(false))!;
            var map2 = (await ctx2.GetMapAsync(0).ConfigureAwait(false))!;

            // Pick real walkable, non-safezone Lorencia cells (never (0,0), which is warped away).
            Point FindWalkableNonSafeCell(byte startX, byte startY, params Point[] exclude)
            {
                for (var x = startX; x < 240; x++)
                {
                    for (var y = startY; y < 240; y++)
                    {
                        var p = new Point(x, y);
                        if (map1.Terrain.WalkMap[x, y]
                            && !map1.Terrain.SafezoneMap[x, y]
                            && !exclude.Contains(p))
                        {
                            return p;
                        }
                    }
                }

                throw new InvalidOperationException("No walkable non-safezone Lorencia cell found.");
            }

            var safeCell = FindWalkableNonSafeCell(175, 115);
            var pkCell1 = FindWalkableNonSafeCell(180, 120, safeCell);
            var pkCell2 = FindWalkableNonSafeCell(180, 120, safeCell, pkCell1);
            var wallCell = FindWalkableNonSafeCell(185, 125, safeCell, pkCell1, pkCell2);

            var payload = new MapOverridePayload
            {
                HostId = "0123456789abcdef",
                RealmKey = "s6-main",
                SeasonCode = "season63",
                Tier = "tier_2_map_studio",
                FeatureSwitch = "map-studio:enabled",
                MapId = 0,
                Revision = 1,
                IssuedAtUtc = now,
                ExpiresAtUtc = now.AddHours(1),
                Nonce = Guid.NewGuid().ToString("N"),
                TileOverrides =
                [
                    new MapTileOverrideEntry { X1 = safeCell.X, Y1 = safeCell.Y, X2 = safeCell.X, Y2 = safeCell.Y, Flag = "safezone" },
                    new MapTileOverrideEntry { X1 = pkCell1.X, Y1 = pkCell1.Y, X2 = pkCell1.X, Y2 = pkCell1.Y, Flag = "pk_free" },
                    new MapTileOverrideEntry { X1 = pkCell2.X, Y1 = pkCell2.Y, X2 = pkCell2.X, Y2 = pkCell2.Y, Flag = "pk_free" },
                    new MapTileOverrideEntry { X1 = wallCell.X, Y1 = wallCell.Y, X2 = wallCell.X, Y2 = wallCell.Y, Flag = "wall_blocked" },
                ],
            };
            var envelope = TestEd25519Helper.SignEnvelope(
                SignedStudioDomains.MapOverrideDomain,
                SignedStudioDomains.MapOverridePrefix,
                "hub-ed25519-2026-q4",
                1,
                payload,
                priv);
            File.WriteAllBytes(Path.Combine(s6Dir, "map-0.json"), envelope);

            // A character standing on a blocked cell is warped away when entering, and then has no map. So each one starts on its own walkable cell.
            static async Task<Player> EnterAtAsync(GameContext context, Point cell)
            {
                var character = PlayerTestHelper.CreateCharacter(context);
                character.PositionX = cell.X;
                character.PositionY = cell.Y;
                var player = await PlayerTestHelper.CreatePlayerAsync(context, character).ConfigureAwait(false);
                Assert.That(player.CurrentMap, Is.Not.Null);
                Assert.That(player.Position, Is.EqualTo(cell));
                return player;
            }

            var walledPlayer = await EnterAtAsync(ctx1, wallCell).ConfigureAwait(false);
            var attacker1 = await EnterAtAsync(ctx1, pkCell1).ConfigureAwait(false);
            var defender1 = await EnterAtAsync(ctx1, pkCell2).ConfigureAwait(false);
            var attacker2 = await EnterAtAsync(ctx2, pkCell1).ConfigureAwait(false);
            var defender2 = await EnterAtAsync(ctx2, pkCell2).ConfigureAwait(false);

            SignedPackVerificationContext CreateContext() => new()
            {
                HostId = "0123456789abcdef",
                RealmKey = "s6-main",
                SeasonCode = "season63",
                NowUtc = now,
                TrustedKeysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["hub-ed25519-2026-q4"] = pub },
                VerifiedPolicySwitches = new Dictionary<string, bool>(StringComparer.Ordinal) { ["map-studio:enabled"] = true },
            };

            MapStudioTileSyncPlugIn.ConfigureServer(ctx1, new MapOverridePackStore(tempDir), CreateContext);
            MapStudioTileSyncPlugIn.ConfigureServer(ctx2, new MapOverridePackStore(tempDir), CreateContext);

            await Task.WhenAll(
                MapStudioTileSyncPlugIn.SyncNowAsync(ctx1),
                MapStudioTileSyncPlugIn.SyncNowAsync(ctx2)).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(map1.Terrain.SafezoneMap[safeCell.X, safeCell.Y], Is.True);
                Assert.That(map2.Terrain.SafezoneMap[safeCell.X, safeCell.Y], Is.True);
                Assert.That(map1.Terrain.FreePkMap[pkCell1.X, pkCell1.Y], Is.True);
                Assert.That(map2.Terrain.FreePkMap[pkCell1.X, pkCell1.Y], Is.True);
                Assert.That(attacker1.IsExemptedFromPlayerKillPenalty(defender1), Is.True);
                Assert.That(attacker2.IsExemptedFromPlayerKillPenalty(defender2), Is.True);
                Assert.That(map1.Terrain.WalkMap[wallCell.X, wallCell.Y], Is.False);
                Assert.That(map2.Terrain.WalkMap[wallCell.X, wallCell.Y], Is.False);
                Assert.That(walledPlayer.Position, Is.Not.EqualTo(wallCell));
                Assert.That(map1.Terrain.WalkMap[walledPlayer.Position.X, walledPlayer.Position.Y], Is.True);
            });
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
