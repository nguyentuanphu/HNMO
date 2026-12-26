// <copyright file="ClassicCashShopVipPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Seasons;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.LoginServer;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// C4 real-PostgreSQL integration tests (<c>HNMO_TEST_POSTGRES_BIN</c> or <c>HNMO_TEST_POSTGRES</c>)
/// proving Classic VIP purchases through both <see cref="WebsiteVipController"/> and <see cref="VipGameActions"/>
/// use two-phase commit (<see cref="SharedCoinCoordinator"/>) against the canonical shared database
/// while keeping VIP entitlements strictly isolated per realm (<c>hnmo_classic</c> vs <c>hnmo</c>/<c>hnmo_s9</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicCashShopVipPostgresTests
{
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string TestPassword = "vip-pg-test-pw";

    private readonly List<string> _createdDatabases = [];
    private ISharedAccountStore? _previousSharedStore;
    private string? _pgTempDir;
    private string? _pgBinDir;
    private bool _ownsPostgresInstance;
    private string _maintenanceConnString = string.Empty;
    private string _baseConnString = string.Empty;

    /// <summary>Starts or attaches to PostgreSQL with <c>max_prepared_transactions=64</c>.</summary>
    [OneTimeSetUp]
    public void SetUpPostgres()
    {
        var raw = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (!string.IsNullOrWhiteSpace(raw) && raw.Contains('=', StringComparison.Ordinal))
        {
            this._baseConnString = raw;
            this._maintenanceConnString = new NpgsqlConnectionStringBuilder(raw)
            {
                Database = "postgres",
                Pooling = false,
                CommandTimeout = 60,
            }.ConnectionString;
            return;
        }

        var bin = Environment.GetEnvironmentVariable(PostgresBinEnv);
        var pgCtlName = OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl";
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, pgCtlName)))
        {
            Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run real-PostgreSQL Classic VIP 2PC tests.");
        }

        this._pgBinDir = bin;
        var pgPort = FindFreeTcpPort();
        this._pgTempDir = Path.Combine(Path.GetTempPath(), $"hnmo-vip2pc-pg-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(this._pgTempDir, "data");
        Directory.CreateDirectory(this._pgTempDir);
        var pwFile = Path.Combine(this._pgTempDir, "pw.txt");
        File.WriteAllText(pwFile, TestPassword);

        RunTool(bin, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C", "--no-sync");
        var socketOpt = OperatingSystem.IsWindows() ? string.Empty : $" -k {dataDir}";
        var startOpts = $"-p {pgPort} -c listen_addresses=127.0.0.1 -c max_connections=200 -c max_prepared_transactions=64 -c fsync=off -c synchronous_commit=off -c full_page_writes=off{socketOpt}";
        RunTool(bin, "pg_ctl", "start", "-D", dataDir, "-l", Path.Combine(this._pgTempDir, "pg.log"), "-o", startOpts, "-w", "-t", "60");
        this._ownsPostgresInstance = true;

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = pgPort,
            Username = "postgres",
            Password = TestPassword,
            Database = "postgres",
            Pooling = false,
            CommandTimeout = 60,
        };
        this._maintenanceConnString = builder.ConnectionString;
        this._baseConnString = this._maintenanceConnString;
    }

    /// <summary>Stops ephemeral Postgres and drops temporary databases.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task TearDownPostgresAsync()
    {
        try
        {
            NpgsqlConnection.ClearAllPools();
            if (!string.IsNullOrWhiteSpace(this._maintenanceConnString))
            {
                foreach (var dbName in this._createdDatabases)
                {
                    try
                    {
                        await ExecuteScalarAsync(
                            this._maintenanceConnString,
                            $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = '{dbName}' AND pid <> pg_backend_pid();").ConfigureAwait(false);
                        await ExecuteScalarAsync(
                            this._maintenanceConnString,
                            $"DROP DATABASE IF EXISTS \"{dbName}\"; SELECT 1;").ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }
            }
        }
        finally
        {
            if (this._ownsPostgresInstance && this._pgBinDir is not null && this._pgTempDir is not null)
            {
                var dataDir = Path.Combine(this._pgTempDir, "data");
                if (File.Exists(Path.Combine(dataDir, "postmaster.pid")))
                {
                    try
                    {
                        RunTool(this._pgBinDir, "pg_ctl", "stop", "-D", dataDir, "-m", "fast", "-w", "-t", "30");
                    }
                    catch
                    {
                    }
                }

                try
                {
                    Directory.Delete(this._pgTempDir, recursive: true);
                }
                catch
                {
                }
            }
        }
    }

    /// <summary>Captures shared store before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        SharedAccountAuthorityPostgresTests.ResetStaticPersistenceRegistries();
        this._previousSharedStore = SharedAccountStore.Current;
        SeasonSharedAccounts.Reset();
    }

    /// <summary>Restores shared store after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = this._previousSharedStore;
        SeasonSharedAccounts.Reset();
        SharedAccountAuthorityPostgresTests.ResetStaticPersistenceRegistries();
    }

    /// <summary>
    /// Proves that BOTH portal (<see cref="WebsiteVipController"/>) and in-game (<see cref="VipGameActions"/>)
    /// Classic VIP purchases use <see cref="SharedCoinCoordinator"/> 2PC against real PostgreSQL, refuse when
    /// canonical shared WCoin is insufficient, commit atomically when sufficient, and keep VIP grants isolated
    /// strictly per realm (<c>hnmo_classic</c> vs <c>hnmo</c> S6).
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task WebsiteAndGameVipPurchases_UseRealPostgresTwoPhaseCommitAndIsolateVipPerRealmAsync()
    {
        var env = await this.CreateTwoDatabaseEnvAsync("vip2pc").ConfigureAwait(false);
        var now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
        var vipConfig = new VipConfiguration { Enabled = true };
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        loginServer.Setup(l => l.ReleaseAccountReservationAsync(It.IsAny<string>(), It.IsAny<int>())).Returns(ValueTask.CompletedTask);

        // Seed account in canonical `hnmo` (only 60 WCoinC!) and stale `hnmo_classic` mirror (500 WCoinC!).
        var hash = BCrypt.Net.BCrypt.HashPassword("ClassicPw1!", 4);
        using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.CanonConn)))
        using (var canonCtx = env.CanonProvider.CreateNewPlayerContext(env.CanonConfig))
        {
            var canonAcc = canonCtx.CreateNew<Account>();
            canonAcc.LoginName = "hero097";
            canonAcc.PasswordHash = hash;
            canonAcc.WCoinC = 60;
            canonAcc.Vault = canonCtx.CreateNew<ItemStorage>();
            await canonCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using var scope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.ClassicConn));
        using (var classicCtx = env.ClassicProvider.CreateNewPlayerContext(env.ClassicConfig))
        {
            var classicAcc = classicCtx.CreateNew<Account>();
            classicAcc.LoginName = "hero097";
            classicAcc.PasswordHash = hash;
            classicAcc.WCoinC = 500; // stale mirror before sync
            classicAcc.Vault = classicCtx.CreateNew<ItemStorage>();
            await classicCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var stateStore = VipStateStore.CreateInMemory();
        var configMock = new Mock<IDataSource<GameConfiguration>>();
        configMock.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(env.ClassicConfig);
        var controller = new WebsiteVipController(
            env.ClassicProvider,
            configMock.Object,
            loginServer.Object,
            NullLogger<WebsiteVipController>.Instance,
            stateStore,
            new FixedClock(now))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        // 1. Canonical has 60 < 100 needed: portal VIP purchase MUST refuse cleanly via 2PC without granting local VIP!
        string offerToken;
        var stateResult = await controller.StateAsync(new WebsiteVipRequest("hero097", "ClassicPw1!")).ConfigureAwait(false);
        using (var stateJson = JsonDocument.Parse(((ContentResult)stateResult).Content!))
        {
            offerToken = stateJson.RootElement.GetProperty("offers")[0].GetProperty("offerToken").GetString()!;
        }

        var opDenied = Guid.NewGuid();
        var deniedResult = await controller.PurchaseAsync(
            new WebsiteVipRequest("hero097", "ClassicPw1!", opDenied, vipConfig.Levels[0].Id, 7, offerToken)).ConfigureAwait(false);
        using (var json = JsonDocument.Parse(((ContentResult)deniedResult).Content!))
        {
            Assert.That(json.RootElement.GetProperty("status").GetString(), Is.EqualTo("Refused"), "Website VIP purchase must refuse when canonical DB cannot cover 100 WCoinC.");
        }

        Assert.That(await ScalarIntAsync(env.CanonConn, """SELECT "WCoinC" FROM data."Account" WHERE "LoginName" = 'hero097'""").ConfigureAwait(false), Is.EqualTo(60));
        Assert.That(await ScalarIntAsync(env.ClassicConn, """SELECT count(*) FROM data."AccountAttributeGrant" """).ConfigureAwait(false), Is.Zero);
        Assert.That(await ScalarIntAsync(env.ClassicConn, """SELECT count(*) FROM data."AssetOperation" """).ConfigureAwait(false), Is.Zero);

        // 2. Credit canonical `hnmo` +100 -> canonical now 160 >= 100: portal VIP purchase succeeds via 2PC!
        await env.CanonStore.AddCoinsAsync("hero097", new CoinBalances(100, 0, 0)).ConfigureAwait(false);
        var opWebsiteOk = Guid.NewGuid();
        var websiteOkResult = await controller.PurchaseAsync(
            new WebsiteVipRequest("hero097", "ClassicPw1!", opWebsiteOk, vipConfig.Levels[0].Id, 7, offerToken)).ConfigureAwait(false);
        using (var json = JsonDocument.Parse(((ContentResult)websiteOkResult).Content!))
        {
            Assert.That(json.RootElement.GetProperty("status").GetString(), Is.EqualTo("Applied"));
        }

        Assert.That(await ScalarIntAsync(env.CanonConn, """SELECT "WCoinC" FROM data."Account" WHERE "LoginName" = 'hero097'""").ConfigureAwait(false), Is.EqualTo(60));
        Assert.That(await ScalarIntAsync(env.ClassicConn, """SELECT "WCoinC" FROM data."Account" WHERE "LoginName" = 'hero097'""").ConfigureAwait(false), Is.EqualTo(60));
        Assert.That(await ScalarIntAsync(env.ClassicConn, """SELECT count(*) FROM data."AccountAttributeGrant" """).ConfigureAwait(false), Is.EqualTo(3));
        Assert.That(await ScalarIntAsync(env.ClassicConn, """SELECT count(*) FROM data."AssetOperation" """).ConfigureAwait(false), Is.GreaterThanOrEqualTo(1));
        Assert.That(await ScalarIntAsync(env.CanonConn, """SELECT count(*) FROM data."AccountAttributeGrant" """).ConfigureAwait(false), Is.Zero, "VIP grants must stay isolated per realm (zero VIP on canonical S6).");

        // 3. In-game VipGameActions purchase: canonical has 60, try buying 100 -> refused; add 100 -> committed cleanly via 2PC and never double-charged on SaveProgressAsync!
        var gameContext = CreateGameContext(env.ClassicProvider, env.ClassicConfig, loginServer.Object);
        var player = new TestGamePlayer(gameContext);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        using (var charCtx = env.ClassicProvider.CreateNewPlayerContext(env.ClassicConfig))
        {
            var classicAcc = (await charCtx.GetAccountByLoginNameAsync("hero097").ConfigureAwait(false))!;
            var c = charCtx.CreateNew<Character>();
            c.Name = "Hero097";
            c.CharacterClass = env.ClassicConfig.CharacterClasses.First();
            c.CurrentMap = env.ClassicConfig.Maps.First();
            c.Inventory = charCtx.CreateNew<ItemStorage>();
            classicAcc.Characters.Add(c);
            await charCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        try
        {
            var pAcc = (await player.PersistenceContext.GetAccountByLoginNameAsync("hero097").ConfigureAwait(false))!;
            player.Account = pAcc;
            await player.SetSelectedCharacterAsync(pAcc.Characters.First()).ConfigureAwait(false);
            var gameActions = new VipGameActions(vipConfig, stateStore, new FixedClock(now));

            var extendToken1 = await GetOfferTokenAsync(gameActions, player).ConfigureAwait(false);
            var opGameRefused = Guid.NewGuid();
            var gameRefusedReply = await gameActions.HandleAsync(player, new VipGameRequest("purchase", opGameRefused, vipConfig.Levels[0].Id, 7, extendToken1)).ConfigureAwait(false);
            using (var json = JsonDocument.Parse(gameRefusedReply!))
            {
                Assert.That(json.RootElement.GetProperty("status").GetString(), Is.EqualTo("Refused"));
            }

            Assert.That(await ScalarIntAsync(env.CanonConn, """SELECT "WCoinC" FROM data."Account" WHERE "LoginName" = 'hero097'""").ConfigureAwait(false), Is.EqualTo(60));

            await env.CanonStore.AddCoinsAsync("hero097", new CoinBalances(100, 0, 0)).ConfigureAwait(false);
            var opGameOk = Guid.NewGuid();
            var extendToken2 = await GetOfferTokenAsync(gameActions, player).ConfigureAwait(false);
            var gameOkReply = await gameActions.HandleAsync(player, new VipGameRequest("purchase", opGameOk, vipConfig.Levels[0].Id, 7, extendToken2)).ConfigureAwait(false);
            using (var json = JsonDocument.Parse(gameOkReply!))
            {
                Assert.That(json.RootElement.GetProperty("status").GetString(), Is.EqualTo("Applied"));
            }

            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            Assert.That(await ScalarIntAsync(env.CanonConn, """SELECT "WCoinC" FROM data."Account" WHERE "LoginName" = 'hero097'""").ConfigureAwait(false), Is.EqualTo(60), "Subsequent SaveProgressAsync must never double-charge canonical WCoin.");
            Assert.That(await ScalarIntAsync(env.CanonConn, """SELECT count(*) FROM data."AccountAttributeGrant" """).ConfigureAwait(false), Is.Zero, "S6 canonical realm must stay free of Classic VIP grants.");
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
            await gameContext.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<(string CanonConn, string ClassicConn, PostgresSharedAccountStore CanonStore, PersistenceContextProvider CanonProvider, GameConfiguration CanonConfig, PersistenceContextProvider ClassicProvider, GameConfiguration ClassicConfig)>
        CreateTwoDatabaseEnvAsync(string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var canonDb = $"hnmo_{prefix}_s6_{suffix}";
        var classicDb = $"hnmo_{prefix}_classic_{suffix}";
        this._createdDatabases.Add(canonDb);
        this._createdDatabases.Add(classicDb);

        await ExecuteNonQueryAsync(this._maintenanceConnString, $"CREATE DATABASE \"{canonDb}\";").ConfigureAwait(false);
        await ExecuteNonQueryAsync(this._maintenanceConnString, $"CREATE DATABASE \"{classicDb}\";").ConfigureAwait(false);

        var canonConn = new NpgsqlConnectionStringBuilder(this._baseConnString) { Database = canonDb, CommandTimeout = 60 }.ConnectionString;
        var classicConn = new NpgsqlConnectionStringBuilder(this._baseConnString) { Database = classicDb, CommandTimeout = 60 }.ConnectionString;

        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());

        PersistenceContextProvider canonProvider;
        GameConfiguration canonConfig;
        using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(canonConn)))
        {
            canonProvider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            await canonProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            canonConfig = await EnsureMinimalVipConfigAsync(canonProvider).ConfigureAwait(false);
        }

        var canonStore = new PostgresSharedAccountStore(canonConn, NullLoggerFactory.Instance);
        await canonStore.EnsureSharedSchemaMigratedAsync().ConfigureAwait(false);

        PersistenceContextProvider classicProvider;
        GameConfiguration classicConfig;
        using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(classicConn)))
        {
            classicProvider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            classicProvider.EnableHnmoRowPersistence();
            await classicProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            classicConfig = await EnsureMinimalVipConfigAsync(classicProvider).ConfigureAwait(false);
        }

        SharedAccountStore.Current = canonStore;
        return (canonConn, classicConn, canonStore, canonProvider, canonConfig, classicProvider, classicConfig);
    }

    private static async Task<GameConfiguration> EnsureMinimalVipConfigAsync(PersistenceContextProvider provider)
    {
        using var ctx = provider.CreateNewContext();
        var config = ctx.CreateNew<GameConfiguration>();
        var map = ctx.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.Name = "Lorencia";
        map.TerrainData = new byte[ushort.MaxValue + 3];
        config.Maps.Add(map);

        var cls = ctx.CreateNew<CharacterClass>();
        cls.Name = "Dark Knight";
        cls.HomeMap = map;
        config.CharacterClasses.Add(cls);

        foreach (var attribute in new[] { Stats.IsVip, Stats.BonusExperienceRate, Stats.MoneyAmountRate })
        {
            config.Attributes.Add(ctx.CreateNew<AttributeDefinition>(attribute.Id, attribute.Designation, attribute.Description));
        }

        var vipPlugin = ctx.CreateNew<PlugInConfiguration>();
        vipPlugin.TypeId = typeof(VipPlugIn).GUID;
        vipPlugin.IsActive = true;
        vipPlugin.CustomConfiguration = JsonSerializer.Serialize(new VipConfiguration { Enabled = true });

        config.MaximumPartySize = 5;
        config.RecoveryInterval = int.MaxValue;
        config.MaximumInventoryMoney = int.MaxValue;
        config.ItemDropDuration = TimeSpan.FromMinutes(1);
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        return (GameConfiguration)await new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider)
            .GetOwnerAsync(Guid.Empty, CancellationToken.None).ConfigureAwait(false);
    }

    private static async ValueTask<string> GetOfferTokenAsync(VipGameActions actions, Player player)
    {
        using var json = JsonDocument.Parse((await actions.HandleAsync(player, new("state")).ConfigureAwait(false))!);
        return json.RootElement.GetProperty("offers")[0].GetProperty("offerToken").GetString()!;
    }

    private static GameServerContext CreateGameContext(IPersistenceContextProvider persistence, GameConfiguration config, ILoginServer loginServer)
    {
        var mapInitializer = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var def = new GameServerDefinition
        {
            ServerID = 0,
            GameConfiguration = config,
            ServerConfiguration = new HNMO.Persistence.BasicModel.GameServerConfiguration { MaximumPlayers = 20 },
        };
        var ctx = new GameServerContext(
            def,
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            loginServer,
            new Mock<IFriendServer>().Object,
            persistence,
            mapInitializer,
            NullLoggerFactory.Instance,
            new PlugInManager([], NullLoggerFactory.Instance, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = ctx.PlugInManager;
        mapInitializer.PathFinderPool = ctx.PathFinderPool;
        return ctx;
    }

    private static async Task ExecuteNonQueryAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<long> ExecuteScalarAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        var result = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        return result is null or DBNull ? 0 : Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static Task<long> ScalarIntAsync(string connectionString, string sql) => ExecuteScalarAsync(connectionString, sql);

    private static int FindFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void RunTool(string bin, string tool, params string[] arguments)
    {
        var exe = Path.Combine(bin, OperatingSystem.IsWindows() ? tool + ".exe" : tool);
        using var process = Process.Start(new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException($"Failed to start {exe}");
        if (!process.WaitForExit(300_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{tool} timed out after 300s.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{tool} exited with {process.ExitCode}.");
        }
    }

    private sealed class FixedClock(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow);
    }

    private sealed class SingleDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType) => new()
        {
            ContextTypeName = contextType.FullName ?? contextType.Name,
            DatabaseEngine = DatabaseEngine.Npgsql,
            ConnectionString = connectionString,
        };
    }

    private sealed class TestGamePlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<HNMO.GameLogic.Views.IViewPlugIn> CreateViewPlugInContainer()
            => new NoopViewContainer();

        private sealed class NoopViewContainer : ICustomPlugInContainer<HNMO.GameLogic.Views.IViewPlugIn>
        {
            public T? GetPlugIn<T>() where T : class, HNMO.GameLogic.Views.IViewPlugIn => null;
        }
    }

    /// <summary>
    /// Claim 3: Proves Classic VIP purchase duplicate retries, controller restarts, <see cref="SharedCoinCoordinator"/>
    /// replays, short-balance refusal (non-clamping), uncoordinated <c>Pending</c>, realm pinning (<c>realm_mismatch</c>),
    /// and a concurrent Classic vs S9 race for one canonical balance against real PostgreSQL.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task ClassicWebsiteVipPurchase_DuplicateRetryRestartRaceAndShortBalanceAsync()
    {
        var previousRealm = Environment.GetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName);
        var createdExtraDbs = new List<string>();
        try
        {
            Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, HnmoSeasonInstance.Classic);
            SeasonSharedAccounts.Reset();

            var env = await this.CreateTwoDatabaseEnvAsync("vipc3").ConfigureAwait(false);
            var s9Db = $"hnmo_vipc3_s9_{Guid.NewGuid():N}"[..24];
            createdExtraDbs.Add(s9Db);
            await ExecuteNonQueryAsync(this._maintenanceConnString, $"CREATE DATABASE \"{s9Db}\";").ConfigureAwait(false);
            var s9Conn = new NpgsqlConnectionStringBuilder(this._baseConnString) { Database = s9Db, Pooling = false }.ConnectionString;
            PersistenceContextProvider s9MigratorProvider;
            GameConfiguration s9Config;
            using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(s9Conn)))
            {
                s9MigratorProvider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
                s9MigratorProvider.EnableHnmoRowPersistence();
                await s9MigratorProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
                s9Config = await EnsureMinimalVipConfigAsync(s9MigratorProvider).ConfigureAwait(false);
            }

            var classicExplicitProvider = new ExplicitClassicDbPersistenceProvider(env.ClassicConn);
            var s9ExplicitProvider = new ExplicitClassicDbPersistenceProvider(s9Conn);
            var now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
            var pwHash = BCrypt.Net.BCrypt.HashPassword("ClassicPw1!", 4);
            using var classicScope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.ClassicConn));

            // Seed replay account alicec3 (160 canonical, stale 999 Classic) and race account racec3 (100 canonical).
            await SeedMirroredPairAsync(env.CanonStore, env.CanonConfig, classicExplicitProvider, env.ClassicConfig, "alicec3", pwHash, canonCoins: 160, realmCoins: 999).ConfigureAwait(false);
            await SeedMirroredPairAsync(env.CanonStore, env.CanonConfig, classicExplicitProvider, env.ClassicConfig, "racec3", pwHash, canonCoins: 100, realmCoins: 100).ConfigureAwait(false);
            using (var s9Ctx = s9ExplicitProvider.CreateNewPlayerContext(s9Config))
            {
                var acc = s9Ctx.CreateNew<Account>();
                acc.LoginName = "racec3";
                acc.PasswordHash = pwHash;
                acc.WCoinC = 100;
                acc.Vault = s9Ctx.CreateNew<ItemStorage>();
                await s9Ctx.SaveChangesAsync().ConfigureAwait(false);
            }

            var loginServer = new Mock<ILoginServer>();
            loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
            loginServer.Setup(l => l.ReleaseAccountReservationAsync(It.IsAny<string>(), It.IsAny<int>())).Returns(ValueTask.CompletedTask);
            var classicCfgSource = new Mock<IDataSource<GameConfiguration>>();
            classicCfgSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(env.ClassicConfig);
            var s9CfgSource = new Mock<IDataSource<GameConfiguration>>();
            s9CfgSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(s9Config);

            WebsiteVipController CreateClassicController(VipStateStore? customStore = null) => new(
                classicExplicitProvider,
                classicCfgSource.Object,
                loginServer.Object,
                NullLogger<WebsiteVipController>.Instance,
                customStore ?? VipStateStore.CreateInMemory(),
                new FixedClock(now),
                env.CanonStore,
                HnmoSeasonInstance.Classic)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };

            var stateDoc = ParseActionContent(await CreateClassicController().StateAsync(new WebsiteVipRequest("alicec3", "ClassicPw1!")).ConfigureAwait(false));
            Assert.That(stateDoc.GetProperty("realm").GetString(), Is.EqualTo(HnmoSeasonInstance.Classic));
            var offer = stateDoc.GetProperty("offers")[0];
            var levelId = offer.GetProperty("levelId").GetInt32();
            var days = offer.GetProperty("days").GetInt32();
            var token = offer.GetProperty("offerToken").GetString()!;

            // 1. Purchase + 5 retries across fresh controllers (restarted in-memory VipStateStore).
            var opId = Guid.NewGuid();
            var req = new WebsiteVipRequest("alicec3", "ClassicPw1!", opId, levelId, days, token, Realm: HnmoSeasonInstance.Classic);
            for (var i = 0; i < 6; i++)
            {
                var reply = ParseActionContent(await CreateClassicController().PurchaseAsync(req).ConfigureAwait(false));
                Assert.That(reply.GetProperty("status").GetString(), Is.EqualTo("Applied"), $"Replay attempt #{i + 1}");
            }

            // Subsequent StateAsync must keep Classic synced to 60 (not stale 999 or double debited).
            _ = ParseActionContent(await CreateClassicController().StateAsync(new WebsiteVipRequest("alicec3", "ClassicPw1!")).ConfigureAwait(false));

            // 2. SharedCoinCoordinator replay 5 times across fresh contexts (-50 WCoinC).
            var coordOpId = Guid.NewGuid();
            for (var i = 0; i < 5; i++)
            {
                using var localCtx = classicExplicitProvider.CreateNewPlayerContext(env.ClassicConfig);
                var acc = (await localCtx.GetAccountByLoginNameAsync("alicec3").ConfigureAwait(false))!;
                var coordRes = await SharedCoinCoordinator.ExecuteAsync(
                    env.CanonStore,
                    localCtx,
                    () => classicExplicitProvider.CreateNewPlayerContext(env.ClassicConfig),
                    acc,
                    coordOpId,
                    new CoinBalances(-50, 0, 0),
                    "classic-vip-replay",
                    "website",
                    "classic-payload-50",
                    HnmoSeasonInstance.Classic,
                    NullLogger.Instance).ConfigureAwait(false);
                Assert.That(coordRes.Outcome, Is.EqualTo(i == 0 ? SharedCoinCommitOutcome.Committed : SharedCoinCommitOutcome.AlreadyCommitted));
            }

            // 3. Realm mismatch guard rejects S9 / S6 payloads cleanly with 0 balance change.
            var mismatchRealm = await CreateClassicController().PurchaseAsync(new WebsiteVipRequest("alicec3", "ClassicPw1!", Guid.NewGuid(), levelId, days, token, Realm: HnmoSeasonInstance.SeasonNine)).ConfigureAwait(false);
            Assert.That(mismatchRealm, Is.TypeOf<BadRequestObjectResult>());
            var mismatchSeason = await CreateClassicController().PurchaseAsync(new WebsiteVipRequest("alicec3", "ClassicPw1!", Guid.NewGuid(), levelId, days, token, Season: HnmoSeasonInstance.SeasonSix)).ConfigureAwait(false);
            Assert.That(mismatchSeason, Is.TypeOf<BadRequestObjectResult>());

            // 4. Short balance (10 < 100) must refuse without clamping canonical WCoinC to 0.
            var freshState = ParseActionContent(await CreateClassicController().StateAsync(new WebsiteVipRequest("alicec3", "ClassicPw1!")).ConfigureAwait(false));
            var nextToken = freshState.GetProperty("offers")[0].GetProperty("offerToken").GetString()!;
            var shortReply = ParseActionContent(await CreateClassicController().PurchaseAsync(new WebsiteVipRequest("alicec3", "ClassicPw1!", Guid.NewGuid(), levelId, days, nextToken)).ConfigureAwait(false));
            Assert.That(shortReply.GetProperty("status").GetString(), Is.EqualTo("Refused"));
            Assert.That(shortReply.GetProperty("rule").GetString(), Is.EqualTo("InsufficientCoins"));

            var canonAfterReplay = await ScalarIntAsync(env.CanonConn, """SELECT "WCoinC" FROM data."Account" WHERE "LoginName" = 'alicec3'""").ConfigureAwait(false);
            var classicAfterReplay = await ScalarIntAsync(env.ClassicConn, """SELECT "WCoinC" FROM data."Account" WHERE "LoginName" = 'alicec3'""").ConfigureAwait(false);
            var classicGrantsReplay = await ScalarIntAsync(env.ClassicConn, """SELECT count(*) FROM data."AccountAttributeGrant" g JOIN data."Account" a ON a."Id" = g."AccountId" WHERE a."LoginName" = 'alicec3'""").ConfigureAwait(false);
            var canonGrantsReplay = await ScalarIntAsync(env.CanonConn, """SELECT count(*) FROM data."AccountAttributeGrant" g JOIN data."Account" a ON a."Id" = g."AccountId" WHERE a."LoginName" = 'alicec3'""").ConfigureAwait(false);
            var classicReceipts = await ScalarIntAsync(env.ClassicConn, """SELECT count(*) FROM data."CashShopCoinGrant" g JOIN data."Account" a ON a."Id" = g."AccountId" WHERE a."LoginName" = 'alicec3' AND g."Reference" LIKE 'vip:%'""").ConfigureAwait(false);
            var classicAssetOps = await ScalarIntAsync(env.ClassicConn, $"""SELECT count(*) FROM data."AssetOperation" WHERE "Id" IN ('{opId}', '{coordOpId}')""").ConfigureAwait(false);
            var preparedClassic = await env.CanonStore.ListPreparedTransactionsAsync(HnmoSeasonInstance.Classic).ConfigureAwait(false);

            // 5. Without ICoordinatedSharedCoinStore: Pending without debiting or granting VIP.
            await env.CanonStore.AddCoinsAsync("alicec3", new CoinBalances(100, 0, 0)).ConfigureAwait(false); // 10 -> 110
            var nonCoord = new NonCoordinatedClassicStore(env.CanonStore);
            SharedAccountStore.Current = nonCoord;
            SeasonSharedAccounts.Reset();
            try
            {
                var nonCoordCtrl = new WebsiteVipController(
                    classicExplicitProvider,
                    classicCfgSource.Object,
                    loginServer.Object,
                    NullLogger<WebsiteVipController>.Instance,
                    VipStateStore.CreateInMemory(),
                    new FixedClock(now),
                    nonCoord,
                    HnmoSeasonInstance.Classic)
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                };
                var pendingReply = ParseActionContent(await nonCoordCtrl.PurchaseAsync(new WebsiteVipRequest("alicec3", "ClassicPw1!", Guid.NewGuid(), levelId, days, nextToken)).ConfigureAwait(false));
                Assert.That(pendingReply.GetProperty("status").GetString(), Is.EqualTo("Pending"));
                Assert.That(await ScalarIntAsync(env.CanonConn, """SELECT "WCoinC" FROM data."Account" WHERE "LoginName" = 'alicec3'""").ConfigureAwait(false), Is.EqualTo(110));
            }
            finally
            {
                SharedAccountStore.Current = env.CanonStore;
                SeasonSharedAccounts.Reset();
            }

            // 6. Concurrent Classic vs S9 race for one 100 canonical balance: exactly 1 Applied, 1 Refused, 100 -> 0.
            var classicRaceCtrl = CreateClassicController();
            var s9RaceCtrl = new WebsiteVipController(
                s9ExplicitProvider,
                s9CfgSource.Object,
                loginServer.Object,
                NullLogger<WebsiteVipController>.Instance,
                VipStateStore.CreateInMemory(),
                new FixedClock(now),
                env.CanonStore,
                HnmoSeasonInstance.SeasonNine)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            var classicRaceState = ParseActionContent(await classicRaceCtrl.StateAsync(new WebsiteVipRequest("racec3", "ClassicPw1!")).ConfigureAwait(false));
            var s9RaceState = ParseActionContent(await s9RaceCtrl.StateAsync(new WebsiteVipRequest("racec3", "ClassicPw1!")).ConfigureAwait(false));
            var classicRaceToken = classicRaceState.GetProperty("offers")[0].GetProperty("offerToken").GetString()!;
            var s9RaceToken = s9RaceState.GetProperty("offers")[0].GetProperty("offerToken").GetString()!;

            var raceResults = await Task.WhenAll(
                CreateClassicController().PurchaseAsync(new WebsiteVipRequest("racec3", "ClassicPw1!", Guid.NewGuid(), levelId, days, classicRaceToken, Realm: HnmoSeasonInstance.Classic)),
                new WebsiteVipController(s9ExplicitProvider, s9CfgSource.Object, loginServer.Object, NullLogger<WebsiteVipController>.Instance, VipStateStore.CreateInMemory(), new FixedClock(now), env.CanonStore, HnmoSeasonInstance.SeasonNine)
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                }.PurchaseAsync(new WebsiteVipRequest("racec3", "ClassicPw1!", Guid.NewGuid(), levelId, days, s9RaceToken, Realm: HnmoSeasonInstance.SeasonNine))).ConfigureAwait(false);

            var raceStatuses = raceResults.Select(r => ParseActionContent(r).GetProperty("status").GetString()!).ToArray();
            var canonRaceAfter = await ScalarIntAsync(env.CanonConn, """SELECT "WCoinC" FROM data."Account" WHERE "LoginName" = 'racec3'""").ConfigureAwait(false);
            var raceClassicGrants = await ScalarIntAsync(env.ClassicConn, """SELECT count(*) FROM data."AccountAttributeGrant" g JOIN data."Account" a ON a."Id" = g."AccountId" WHERE a."LoginName" = 'racec3'""").ConfigureAwait(false);
            var raceS9Grants = await ScalarIntAsync(s9Conn, """SELECT count(*) FROM data."AccountAttributeGrant" g JOIN data."Account" a ON a."Id" = g."AccountId" WHERE a."LoginName" = 'racec3'""").ConfigureAwait(false);
            var preparedS9 = await env.CanonStore.ListPreparedTransactionsAsync(HnmoSeasonInstance.SeasonNine).ConfigureAwait(false);

            TestContext.Progress.WriteLine($"[Claim 3] alicec3 canon 160->{canonAfterReplay}, classic->{classicAfterReplay}, grants={classicGrantsReplay}, vipReceipts={classicReceipts}, assetOps={classicAssetOps}; racec3 canon 100->{canonRaceAfter}, statuses=[{string.Join(',', raceStatuses)}], classicGrants={raceClassicGrants}, s9Grants={raceS9Grants}");

            Assert.Multiple(() =>
            {
                Assert.That(canonAfterReplay, Is.EqualTo(10), "160 - 100 (6 replays = 1 debit) - 50 (5 coord replays = 1 debit) = 10");
                Assert.That(classicAfterReplay, Is.EqualTo(10));
                Assert.That(classicGrantsReplay, Is.EqualTo(3));
                Assert.That(canonGrantsReplay, Is.Zero);
                Assert.That(classicReceipts, Is.EqualTo(1));
                Assert.That(classicAssetOps, Is.EqualTo(2));
                Assert.That(preparedClassic, Is.Empty);

                Assert.That(raceStatuses, Is.EquivalentTo(new[] { "Applied", "Refused" }));
                Assert.That(canonRaceAfter, Is.Zero);
                Assert.That(raceClassicGrants + raceS9Grants, Is.EqualTo(3));
                Assert.That(preparedS9, Is.Empty);
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, previousRealm);
            SeasonSharedAccounts.Reset();
            NpgsqlConnection.ClearAllPools();
            foreach (var db in createdExtraDbs)
            {
                try
                {
                    await ExecuteNonQueryAsync(this._maintenanceConnString, $"DROP DATABASE IF EXISTS \"{db}\" WITH (FORCE);").ConfigureAwait(false);
                }
                catch
                {
                }
            }
        }
    }

    /// <summary>
    /// Claim 4: With Classic Cash Shop OFF (default), both <see cref="WebsiteVipController"/> and
    /// <see cref="VipGameActions"/> return <c>DailyUnavailable</c> with zero coin grants AND hide daily coin UI/Guide
    /// fields (<c>dailyCoins=0</c>, <c>daily.available=false</c>). When Cash Shop is ON, outage preserves
    /// <c>DailyPending</c> and recovery/reconciliation settles canonical outbox <c>vip-daily</c> and realm coins once.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task ClassicWebsiteAndGameVipDaily_BlockedWhileCashShopOff_AndIdempotentOutboxWhenOnAsync()
    {
        var previousRealm = Environment.GetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName);
        try
        {
            Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, HnmoSeasonInstance.Classic);
            SeasonSharedAccounts.Reset();

            var env = await this.CreateTwoDatabaseEnvAsync("vipc4").ConfigureAwait(false);
            var classicExplicitProvider = new ExplicitClassicDbPersistenceProvider(env.ClassicConn);
            var now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
            var pwHash = BCrypt.Net.BCrypt.HashPassword("ClassicPw1!", 4);
            var vipConfig = new VipConfiguration { Enabled = true };
            using var classicScope = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(env.ClassicConn));

            // Ensure Classic DB explicitly holds CashShopFeaturePlugIn with IsActive = false (Classic default).
            Guid cashShopConfigRowId;
            using (var cfgCtx = classicExplicitProvider.CreateNewContext())
            {
                var attachedCfg = await cfgCtx.GetByIdAsync<GameConfiguration>(env.ClassicConfig.GetId()).ConfigureAwait(false);
                var shopRow = cfgCtx.CreateNew<PlugInConfiguration>();
                shopRow.TypeId = typeof(HNMO.GameLogic.CashShop.CashShopFeaturePlugIn).GUID;
                shopRow.IsActive = false;
                attachedCfg!.PlugInConfigurations.Add(shopRow);
                await cfgCtx.SaveChangesAsync().ConfigureAwait(false);
                cashShopConfigRowId = shopRow.GetId();
            }

            await SeedMirroredPairAsync(env.CanonStore, env.CanonConfig, classicExplicitProvider, env.ClassicConfig, "dailyweb", pwHash, canonCoins: 100, realmCoins: 100).ConfigureAwait(false);
            await SeedMirroredPairAsync(env.CanonStore, env.CanonConfig, classicExplicitProvider, env.ClassicConfig, "dailygame", pwHash, canonCoins: 100, realmCoins: 100).ConfigureAwait(false);

            var loginServer = new Mock<ILoginServer>();
            loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
            loginServer.Setup(l => l.ReleaseAccountReservationAsync(It.IsAny<string>(), It.IsAny<int>())).Returns(ValueTask.CompletedTask);
            var classicCfgSource = new Mock<IDataSource<GameConfiguration>>();
            classicCfgSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(env.ClassicConfig);
            var webStore = VipStateStore.CreateInMemory();
            var gameStore = VipStateStore.CreateInMemory();

            var toggleStore = new ToggleFailingClassicStore(env.CanonStore);
            SharedAccountStore.Current = toggleStore;

            WebsiteVipController CreateWebCtrl() => new(
                classicExplicitProvider,
                classicCfgSource.Object,
                loginServer.Object,
                NullLogger<WebsiteVipController>.Instance,
                webStore,
                new FixedClock(now),
                toggleStore,
                HnmoSeasonInstance.Classic)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };

            // Buy VIP on dailyweb & dailygame so both have an active subscription whose Bronze DailyCoins == 10.
            foreach (var accountName in new[] { "dailyweb", "dailygame" })
            {
                var st = ParseActionContent(await CreateWebCtrl().StateAsync(new WebsiteVipRequest(accountName, "ClassicPw1!")).ConfigureAwait(false));
                var offer = st.GetProperty("offers")[0];
                var buy = ParseActionContent(await CreateWebCtrl().PurchaseAsync(new WebsiteVipRequest(
                    accountName,
                    "ClassicPw1!",
                    Guid.NewGuid(),
                    offer.GetProperty("levelId").GetInt32(),
                    offer.GetProperty("days").GetInt32(),
                    offer.GetProperty("offerToken").GetString()!,
                    Realm: HnmoSeasonInstance.Classic)).ConfigureAwait(false));
                Assert.That(buy.GetProperty("status").GetString(), Is.EqualTo("Applied"));
            }

            // Seed characters on dailyweb & dailygame so in-game VipGameActions enters world cleanly.
            foreach (var (acct, cname) in new[] { ("dailyweb", "DWeb97"), ("dailygame", "DGame97") })
            {
                using var charCtx = classicExplicitProvider.CreateNewPlayerContext(env.ClassicConfig);
                var classicAcc = (await charCtx.GetAccountByLoginNameAsync(acct).ConfigureAwait(false))!;
                var c = charCtx.CreateNew<Character>();
                c.Name = cname;
                c.CharacterClass = env.ClassicConfig.CharacterClasses.First();
                c.CurrentMap = env.ClassicConfig.Maps.First();
                c.Inventory = charCtx.CreateNew<ItemStorage>();
                classicAcc.Characters.Add(c);
                await charCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            // Build in-game player for dailyweb WITHOUT CashShopFeaturePlugIn (Cash Shop OFF).
            var gameContextOff = CreateGameContext(classicExplicitProvider, env.ClassicConfig, loginServer.Object);
            gameContextOff.PlugInManager.DeactivatePlugIn<HNMO.GameLogic.PlugIns.Onboarding.OnboardingPlugIn>();
            gameContextOff.PlugInManager.DeactivatePlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>();
            Assert.That(HNMO.GameLogic.CashShop.CashShopFeaturePlugIn.GetSettings(gameContextOff), Is.Null);
            gameContextOff.PlugInManager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn, VipPlugIn>();
            gameContextOff.PlugInManager.ActivatePlugIn<VipPlugIn>();
            VipPlugIn.Get(gameContextOff)!.Configuration = vipConfig;
            var playerWebOff = await CreateEnteredClassicPlayerAsync(gameContextOff, "dailyweb").ConfigureAwait(false);

            try
            {
                // Server Guide must hide dailyCoins when CashShop is OFF on the running game server.
                var mockServer = new Mock<HNMO.Interfaces.IGameServer>();
                mockServer.As<IGameServerContextProvider>().SetupGet(s => s.Context).Returns(gameContextOff);
                using var guideCache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
                var guideCtrl = new WebsiteServerGuideController(
                    new Dictionary<int, HNMO.Interfaces.IGameServer> { [1] = mockServer.Object },
                    classicExplicitProvider,
                    guideCache)
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                };
                var guideOk = (OkObjectResult)await guideCtrl.GetAsync().ConfigureAwait(false);
                var guideJson = JsonSerializer.SerializeToNode(guideOk.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                Assert.That(guideJson["servers"]![0]!["facts"]!["vip"]![0]!["dailyCoins"]!.GetValue<int>(), Is.Zero, "Server guide must show dailyCoins=0 while Classic Cash Shop is OFF.");

                // Part A (Cash Shop OFF): Website and Game UI state + daily claim must be consistent (dailyCoins=0, daily.available=false, DailyUnavailable).
                var webStateOff = ParseActionContent(await CreateWebCtrl().StateAsync(new WebsiteVipRequest("dailyweb", "ClassicPw1!")).ConfigureAwait(false));
                Assert.That(webStateOff.GetProperty("offers")[0].GetProperty("dailyCoins").GetInt32(), Is.Zero, "Web offers must hide dailyCoins when Classic Cash Shop is OFF.");
                Assert.That(webStateOff.GetProperty("active").GetProperty("dailyCoins").GetInt32(), Is.Zero, "Web active benefit must hide dailyCoins when Classic Cash Shop is OFF.");
                Assert.That(webStateOff.GetProperty("daily").GetProperty("available").GetBoolean(), Is.False, "Web daily.available must be false when Classic Cash Shop is OFF.");

                var actionsOff = new VipGameActions(vipConfig, webStore, new FixedClock(now));
                using var gameStateOffDoc = JsonDocument.Parse((await actionsOff.HandleAsync(playerWebOff, new("state")).ConfigureAwait(false))!);
                var gameStateOff = gameStateOffDoc.RootElement;
                Assert.That(gameStateOff.GetProperty("offers")[0].GetProperty("dailyCoins").GetInt32(), Is.Zero, "Game offers must hide dailyCoins when Classic Cash Shop is OFF.");
                Assert.That(gameStateOff.GetProperty("active").GetProperty("dailyCoins").GetInt32(), Is.Zero, "Game active benefit must hide dailyCoins when Classic Cash Shop is OFF.");
                Assert.That(gameStateOff.GetProperty("daily").GetProperty("available").GetBoolean(), Is.False, "Game daily.available must be false when Classic Cash Shop is OFF.");

                var webDailyOff = ParseActionContent(await CreateWebCtrl().DailyAsync(new WebsiteVipRequest("dailyweb", "ClassicPw1!")).ConfigureAwait(false));
                using var gameDailyOffDoc = JsonDocument.Parse((await actionsOff.HandleAsync(playerWebOff, new("daily")).ConfigureAwait(false))!);
                Assert.That(webDailyOff.GetProperty("status").GetString(), Is.EqualTo("DailyUnavailable"));
                Assert.That(gameDailyOffDoc.RootElement.GetProperty("status").GetString(), Is.EqualTo("DailyUnavailable"));

                var canonOffGoblin = await ScalarIntAsync(env.CanonConn, """SELECT "GoblinPoints" FROM data."Account" WHERE "LoginName" = 'dailyweb'""").ConfigureAwait(false);
                var classicOffGoblin = await ScalarIntAsync(env.ClassicConn, """SELECT "GoblinPoints" FROM data."Account" WHERE "LoginName" = 'dailyweb'""").ConfigureAwait(false);
                var receiptsOff = await ScalarIntAsync(env.ClassicConn, """SELECT count(*) FROM data."CashShopCoinGrant" WHERE "Reference" LIKE 'vipdaily:%'""").ConfigureAwait(false);
                Assert.That(canonOffGoblin, Is.Zero);
                Assert.That(classicOffGoblin, Is.Zero);
                Assert.That(receiptsOff, Is.Zero);
            }
            finally
            {
                await playerWebOff.DisposeAsync().ConfigureAwait(false);
            }

            // Part B (Cash Shop ON): enable CashShopFeaturePlugIn in DB and GameContext; test outage -> recovery -> outbox idempotency.
            using (var cfgCtx = classicExplicitProvider.CreateNewContext())
            {
                var shopRow = await cfgCtx.GetByIdAsync<PlugInConfiguration>(cashShopConfigRowId).ConfigureAwait(false);
                shopRow!.IsActive = true;
                await cfgCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            var webStateOn = ParseActionContent(await CreateWebCtrl().StateAsync(new WebsiteVipRequest("dailyweb", "ClassicPw1!")).ConfigureAwait(false));
            Assert.That(webStateOn.GetProperty("offers")[0].GetProperty("dailyCoins").GetInt32(), Is.EqualTo(10));
            Assert.That(webStateOn.GetProperty("active").GetProperty("dailyCoins").GetInt32(), Is.EqualTo(10));
            Assert.That(webStateOn.GetProperty("daily").GetProperty("available").GetBoolean(), Is.True);

            // B1: Website daily under canonical outage -> DailyPending, 0 coins, local pending grant AppliedAt IS NULL.
            toggleStore.FailWrites = true;
            var webPending = ParseActionContent(await CreateWebCtrl().DailyAsync(new WebsiteVipRequest("dailyweb", "ClassicPw1!")).ConfigureAwait(false));
            Assert.That(webPending.GetProperty("status").GetString(), Is.EqualTo("DailyPending"));
            Assert.That(await ScalarIntAsync(env.CanonConn, """SELECT "GoblinPoints" FROM data."Account" WHERE "LoginName" = 'dailyweb'""").ConfigureAwait(false), Is.Zero);
            Assert.That(await ScalarIntAsync(env.ClassicConn, """SELECT count(*) FROM data."CashShopCoinGrant" g JOIN data."Account" a ON a."Id" = g."AccountId" WHERE a."LoginName" = 'dailyweb' AND g."Reference" LIKE 'vipdaily:%' AND g."AppliedAt" IS NULL""").ConfigureAwait(false), Is.EqualTo(1));

            // B2: Recovery -> retry returns DailyApplied once (+10 canonical & Classic), replay from web & game -> AlreadyClaimed.
            toggleStore.FailWrites = false;
            var webApplied = ParseActionContent(await CreateWebCtrl().DailyAsync(new WebsiteVipRequest("dailyweb", "ClassicPw1!")).ConfigureAwait(false));
            Assert.That(webApplied.GetProperty("status").GetString(), Is.EqualTo("DailyApplied"));
            var webReplay = ParseActionContent(await CreateWebCtrl().DailyAsync(new WebsiteVipRequest("dailyweb", "ClassicPw1!")).ConfigureAwait(false));
            Assert.That(webReplay.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));

            var gameContextOn = CreateGameContext(classicExplicitProvider, env.ClassicConfig, loginServer.Object);
            gameContextOn.PlugInManager.DeactivatePlugIn<HNMO.GameLogic.PlugIns.Onboarding.OnboardingPlugIn>();
            if (HNMO.GameLogic.CashShop.CashShopFeaturePlugIn.GetSettings(gameContextOn) is null)
            {
                gameContextOn.FeaturePlugIns.AddPlugIn(new HNMO.GameLogic.CashShop.CashShopFeaturePlugIn(), true);
            }

            var playerWebOn = await CreateEnteredClassicPlayerAsync(gameContextOn, "dailyweb").ConfigureAwait(false);
            var actionsOnWeb = new VipGameActions(vipConfig, webStore, new FixedClock(now));
            try
            {
                using var gameCrossReplay = JsonDocument.Parse((await actionsOnWeb.HandleAsync(playerWebOn, new("daily")).ConfigureAwait(false))!);
                Assert.That(gameCrossReplay.RootElement.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));
            }
            finally
            {
                await playerWebOn.DisposeAsync().ConfigureAwait(false);
            }

            // B3: Game-first daily claim on dailygame during outage -> DailyPending, then reconciliation/auth sync -> settled ONCE.
            var playerGameOn = await CreateEnteredClassicPlayerAsync(gameContextOn, "dailygame").ConfigureAwait(false);
            var actionsOnGame = new VipGameActions(vipConfig, gameStore, new FixedClock(now));
            try
            {
                toggleStore.FailWrites = true;
                using (var gamePending = JsonDocument.Parse((await actionsOnGame.HandleAsync(playerGameOn, new("daily")).ConfigureAwait(false))!))
                {
                    Assert.That(gamePending.RootElement.GetProperty("status").GetString(), Is.EqualTo("DailyPending"));
                }

                Assert.That(await ScalarIntAsync(env.CanonConn, """SELECT "GoblinPoints" FROM data."Account" WHERE "LoginName" = 'dailygame'""").ConfigureAwait(false), Is.Zero);

                toggleStore.FailWrites = false;
                var reconciled = await SeasonSharedAccounts.ApplyPendingGrantsAsync(toggleStore, playerGameOn, now).ConfigureAwait(false);
                Assert.That(reconciled, Is.EqualTo(1));

                using (var gameAfter = JsonDocument.Parse((await actionsOnGame.HandleAsync(playerGameOn, new("daily")).ConfigureAwait(false))!))
                {
                    Assert.That(gameAfter.RootElement.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));
                }
            }
            finally
            {
                await playerGameOn.DisposeAsync().ConfigureAwait(false);
            }

            var webAfterAgain = ParseActionContent(await CreateWebCtrl().DailyAsync(new WebsiteVipRequest("dailygame", "ClassicPw1!")).ConfigureAwait(false));
            Assert.That(webAfterAgain.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));

            var canonWebGoblin = await ScalarIntAsync(env.CanonConn, """SELECT "GoblinPoints" FROM data."Account" WHERE "LoginName" = 'dailyweb'""").ConfigureAwait(false);
            var classicWebGoblin = await ScalarIntAsync(env.ClassicConn, """SELECT "GoblinPoints" FROM data."Account" WHERE "LoginName" = 'dailyweb'""").ConfigureAwait(false);
            var canonWebOutbox = await ScalarIntAsync(env.CanonConn, """SELECT count(*) FROM data."CashShopCoinGrant" g JOIN data."Account" a ON a."Id" = g."AccountId" WHERE a."LoginName" = 'dailyweb' AND g."Reference" LIKE 'vip-daily:%'""").ConfigureAwait(false);
            var canonGameGoblin = await ScalarIntAsync(env.CanonConn, """SELECT "GoblinPoints" FROM data."Account" WHERE "LoginName" = 'dailygame'""").ConfigureAwait(false);
            var classicGameGoblin = await ScalarIntAsync(env.ClassicConn, """SELECT "GoblinPoints" FROM data."Account" WHERE "LoginName" = 'dailygame'""").ConfigureAwait(false);
            var canonGameOutbox = await ScalarIntAsync(env.CanonConn, """SELECT count(*) FROM data."CashShopCoinGrant" g JOIN data."Account" a ON a."Id" = g."AccountId" WHERE a."LoginName" = 'dailygame' AND g."Reference" LIKE 'vip-daily:%'""").ConfigureAwait(false);

            TestContext.Progress.WriteLine($"[Claim 4] dailyweb canon 0->{canonWebGoblin}, classic 0->{classicWebGoblin}, outboxReceipts={canonWebOutbox}; dailygame canon 0->{canonGameGoblin}, classic 0->{classicGameGoblin}, outboxReceipts={canonGameOutbox}");

            Assert.Multiple(() =>
            {
                Assert.That(canonWebGoblin, Is.EqualTo(10));
                Assert.That(classicWebGoblin, Is.EqualTo(10));
                Assert.That(canonWebOutbox, Is.EqualTo(1));
                Assert.That(canonGameGoblin, Is.EqualTo(10));
                Assert.That(classicGameGoblin, Is.EqualTo(10));
                Assert.That(canonGameOutbox, Is.EqualTo(1));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, previousRealm);
            SeasonSharedAccounts.Reset();
        }
    }

    private static async Task SeedMirroredPairAsync(
        PostgresSharedAccountStore canonStore,
        GameConfiguration canonConfig,
        IPersistenceContextProvider realmProvider,
        GameConfiguration realmConfig,
        string login,
        string pwHash,
        int canonCoins,
        int realmCoins)
    {
        using (var canonCtx = canonStore.CreateNewPlayerContext(canonConfig))
        {
            var canonAcc = canonCtx.CreateNew<Account>();
            canonAcc.LoginName = login;
            canonAcc.PasswordHash = pwHash;
            canonAcc.WCoinC = canonCoins;
            canonAcc.Vault = canonCtx.CreateNew<ItemStorage>();
            await canonCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using var realmCtx = realmProvider.CreateNewPlayerContext(realmConfig);
        var realmAcc = realmCtx.CreateNew<Account>();
        realmAcc.LoginName = login;
        realmAcc.PasswordHash = pwHash;
        realmAcc.WCoinC = realmCoins;
        realmAcc.Vault = realmCtx.CreateNew<ItemStorage>();
        await realmCtx.SaveChangesAsync().ConfigureAwait(false);
    }

    private static async Task<TestGamePlayer> CreateEnteredClassicPlayerAsync(GameServerContext gameContext, string login)
    {
        var player = new TestGamePlayer(gameContext);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var account = (await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
        player.Account = account;
        await player.SetSelectedCharacterAsync(account.Characters.First()).ConfigureAwait(false);
        return player;
    }

    private static JsonElement ParseActionContent(IActionResult result)
    {
        var content = (ContentResult)result;
        using var doc = JsonDocument.Parse(content.Content!);
        return doc.RootElement.Clone();
    }

    private sealed class NonCoordinatedClassicStore(PostgresSharedAccountStore inner)
        : ISharedAccountStore, ISharedPersistenceContextProvider
    {
        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => inner.CreateNewPlayerContext(gameConfiguration);

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default) => inner.FindAsync(loginName, cancellationToken);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default) => inner.AddCoinsAsync(loginName, change, cancellationToken);

        public ValueTask<(CoinBalances Before, CoinBalances After)?> AddCoinsAndReportAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default) => inner.AddCoinsAndReportAsync(loginName, change, cancellationToken);

        public ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsAsync(string loginName, DateTime nowUtc, CancellationToken cancellationToken = default) => inner.ApplyPendingGrantsAsync(loginName, nowUtc, cancellationToken);

        public ValueTask<bool> SetAccountStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default) => inner.SetAccountStateAsync(loginName, state, cancellationToken);

        public ValueTask<bool> SetAccountLanguageAsync(string loginName, string languageIsoCode, CancellationToken cancellationToken = default) => inner.SetAccountLanguageAsync(loginName, languageIsoCode, cancellationToken);
    }

    private sealed class ToggleFailingClassicStore(PostgresSharedAccountStore inner)
        : ICoordinatedSharedCoinStore, ISharedPersistenceContextProvider
    {
        public bool FailWrites { get; set; }

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
        {
            var real = inner.CreateNewPlayerContext(gameConfiguration);
            if (!this.FailWrites)
            {
                return real;
            }

            var proxy = System.Reflection.DispatchProxy.Create<IPlayerContext, FailingClassicWritePlayerContextProxy>();
            ((FailingClassicWritePlayerContextProxy)(object)proxy).Inner = real;
            return proxy;
        }

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default) => inner.FindAsync(loginName, cancellationToken);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException<CoinBalances?>(new InvalidOperationException("Simulated canonical outage.")) : inner.AddCoinsAsync(loginName, change, cancellationToken);

        public ValueTask<(CoinBalances Before, CoinBalances After)?> AddCoinsAndReportAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException<(CoinBalances, CoinBalances)?>(new InvalidOperationException("Simulated canonical outage.")) : inner.AddCoinsAndReportAsync(loginName, change, cancellationToken);

        public ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsAsync(string loginName, DateTime nowUtc, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException<SharedCoinGrantApplyResult?>(new InvalidOperationException("Simulated canonical outage.")) : inner.ApplyPendingGrantsAsync(loginName, nowUtc, cancellationToken);

        public ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyKeyedDailyGrantAsync(string loginName, string sydneyDay, CashShopCoinType coinType, int amount, DateTime nowUtc, string? grantedBy, string? reason, string? realm = null, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException<SharedDailyOutboxResult?>(new InvalidOperationException("Simulated canonical outage.")) : inner.EnqueueAndApplyKeyedDailyGrantAsync(loginName, sydneyDay, coinType, amount, nowUtc, grantedBy, reason, realm, cancellationToken);

        public ValueTask<bool> SetAccountStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default) => inner.SetAccountStateAsync(loginName, state, cancellationToken);

        public ValueTask<bool> SetAccountLanguageAsync(string loginName, string languageIsoCode, CancellationToken cancellationToken = default) => inner.SetAccountLanguageAsync(loginName, languageIsoCode, cancellationToken);

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException<PreparedCoinTransaction?>(new InvalidOperationException("Simulated canonical prepare outage.")) : inner.BeginPreparedCoinChangeAsync(loginName, change, gid, operationLockKey, cancellationToken);

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
            => this.FailWrites ? ValueTask.FromException(new InvalidOperationException("Simulated canonical commit outage.")) : inner.CommitPreparedAsync(gid, cancellationToken);

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default) => inner.RollbackPreparedAsync(gid, cancellationToken);

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default) => inner.ListPreparedTransactionsAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default) => inner.TryAcquireRecoveryLockAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default) => inner.TryLockOperationAsync(operationLockKey, cancellationToken);
    }

    private class FailingClassicWritePlayerContextProxy : System.Reflection.DispatchProxy
    {
        public IPlayerContext Inner { get; set; } = null!;

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                throw new MissingMethodException();
            }

            if (targetMethod.Name == nameof(IContext.SaveChangesAsync))
            {
                return ValueTask.FromException<bool>(new InvalidOperationException("Simulated canonical outage."));
            }

            if (targetMethod.Name == nameof(IPlayerContext.SaveChangesWithAssetOperationAsync))
            {
                return ValueTask.FromException<AssetCommitStatus>(new InvalidOperationException("Simulated canonical outage."));
            }

            try
            {
                return targetMethod.Invoke(this.Inner, args);
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }
    }

    private sealed class ExplicitClassicDbPersistenceProvider : IPersistenceContextProvider
    {
        private readonly string _connStr;
        private readonly PersistenceContextProvider _inner;
        private readonly PostgresSharedAccountStore _playerStore;

        public ExplicitClassicDbPersistenceProvider(string connStr)
        {
            this._connStr = connStr;
            this._playerStore = new PostgresSharedAccountStore(connStr, NullLoggerFactory.Instance);
            using (ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(connStr)))
            {
                this._inner = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            }
        }

        public IRepositoryProvider RepositoryProvider => ((IPersistenceContextProvider)this._inner).RepositoryProvider;

        public IContext CreateNewContext() => this._inner.CreateNewContext();

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => this._inner.CreateNewContext(gameConfiguration);

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
            => this._playerStore.CreateNewPlayerContext(gameConfiguration);

        public IConfigurationContext CreateNewConfigurationContext() => this._inner.CreateNewConfigurationContext();

        public IContext CreateNewTradeContext() => throw new NotSupportedException();

        public IFriendServerContext CreateNewFriendServerContext() => throw new NotSupportedException();

        public IGuildServerContext CreateNewGuildContext() => throw new NotSupportedException();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
            => this._inner.CreateNewTypedContext(editType, useCache, gameConfiguration);
    }
}
