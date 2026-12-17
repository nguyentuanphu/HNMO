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

        RunTool(bin, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C");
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
            ServerConfiguration = new GameServerConfiguration { MaximumPlayers = 20 },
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
        if (!process.WaitForExit(180_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{tool} timed out after 180s.");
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
}
