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

        using var context = this._contextProvider.CreateNewContext();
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
                    new MapTileOverrideEntry { X1 = 50, Y1 = 50, X2 = 52, Y2 = 52, Flag = "safezone" },
                    new MapTileOverrideEntry { X1 = 60, Y1 = 60, X2 = 62, Y2 = 62, Flag = "pk_free" },
                    new MapTileOverrideEntry { X1 = 70, Y1 = 70, X2 = 70, Y2 = 70, Flag = "wall_blocked" },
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

            var walledPlayer = await PlayerTestHelper.CreatePlayerAsync(ctx1).ConfigureAwait(false);
            await walledPlayer.MoveAsync(new Point(70, 70)).ConfigureAwait(false);

            var attacker1 = await PlayerTestHelper.CreatePlayerAsync(ctx1).ConfigureAwait(false);
            var defender1 = await PlayerTestHelper.CreatePlayerAsync(ctx1).ConfigureAwait(false);
            await attacker1.MoveAsync(new Point(60, 60)).ConfigureAwait(false);
            await defender1.MoveAsync(new Point(61, 61)).ConfigureAwait(false);

            var attacker2 = await PlayerTestHelper.CreatePlayerAsync(ctx2).ConfigureAwait(false);
            var defender2 = await PlayerTestHelper.CreatePlayerAsync(ctx2).ConfigureAwait(false);
            await attacker2.MoveAsync(new Point(60, 60)).ConfigureAwait(false);
            await defender2.MoveAsync(new Point(61, 61)).ConfigureAwait(false);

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
