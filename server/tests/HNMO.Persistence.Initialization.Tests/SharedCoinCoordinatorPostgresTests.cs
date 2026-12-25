// <copyright file="SharedCoinCoordinatorPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Two-database PostgreSQL integration tests (<c>HNMO_TEST_POSTGRES=1</c>) verifying real
/// <c>PREPARE TRANSACTION</c>, local <see cref="AssetOperation"/> commit, full fee refusal,
/// and locked recovery across canonical (<c>hnmo</c>) and Season 9 (<c>hnmo_s9</c>) databases.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class SharedCoinCoordinatorPostgresTests
{
    private const string Login = "twodbcoin";
    private const string OtherRealmLogin = "twodbother";

    private string _canonicalConn = string.Empty;
    private SeasonNineConnectionSettingProvider? _localSettings;
    private PersistenceContextProvider _localProvider = null!;
    private GameConfiguration _localConfig = null!;
    private ConfigFileDatabaseConnectionStringProvider? _canonicalSettings;
    private PersistenceContextProvider _canonicalProvider = null!;
    private GameConfiguration _canonicalConfig = null!;

    /// <summary>Initializes both canonical and Season 9 databases when <c>HNMO_TEST_POSTGRES=1</c>.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task SetUpDatabasesAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs two PostgreSQL databases; set HNMO_TEST_POSTGRES=1.");
        }

        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());

        if (!ConnectionConfigurator.IsInitialized)
        {
            await new ConfigFileDatabaseConnectionStringProvider().InitializeAsync(default).ConfigureAwait(false);
        }

        var baseProvider = new ConfigFileDatabaseConnectionStringProvider();
        this._canonicalSettings = baseProvider;
        using (ConnectionConfigurator.UseTemporarily(baseProvider))
        {
            var canonProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
            using (await canonProvider.ReCreateDatabaseAsync().ConfigureAwait(false))
            {
            }

            await new VersionSeasonSix.DataInitialization(canonProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
            this._canonicalConn = PersistenceContextProvider.ResolveConnectionString()!;
            this._canonicalProvider = canonProvider;
            this._canonicalConfig = (GameConfiguration)await new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), canonProvider).GetOwnerAsync().ConfigureAwait(false);
        }

        this._localSettings = new SeasonNineConnectionSettingProvider(baseProvider);
        using (ConnectionConfigurator.UseTemporarily(this._localSettings))
        {
            this._localProvider = new PersistenceContextProvider(new NullLoggerFactory(), null);
            using (await this._localProvider.ReCreateDatabaseAsync().ConfigureAwait(false))
            {
            }

            await new VersionSeasonSix.DataInitialization(this._localProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
            this._localConfig = (GameConfiguration)await new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), this._localProvider).GetOwnerAsync().ConfigureAwait(false);
        }
    }

    private sealed class SeasonNineConnectionSettingProvider(ConfigFileDatabaseConnectionStringProvider inner) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => inner.Initialization;

        public Task InitializeAsync(System.Threading.CancellationToken cancellationToken) => inner.InitializeAsync(cancellationToken);

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : Microsoft.EntityFrameworkCore.DbContext => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
        {
            var src = inner.GetConnectionSetting(contextType);
            return new ConnectionSetting
            {
                ContextTypeName = src.ContextTypeName,
                DatabaseEngine = src.DatabaseEngine,
                ConnectionString = ConfigFileDatabaseConnectionStringProvider.SeasonConnectionString(HnmoSeasonInstance.SeasonNine, src.ConnectionString!),
            };
        }
    }

    /// <summary>Gives each task the season database it works for, as each season's program has its own.</summary>
    private sealed class SeasonOfTheTaskSettingProvider(IDatabaseConnectionSettingProvider inner) : IDatabaseConnectionSettingProvider
    {
        public static AsyncLocal<string?> Database { get; } = new();

        private static AsyncLocal<string?> ProgramName { get; } = new();

        public static void Use(string? database, string? programName)
        {
            Database.Value = database;
            ProgramName.Value = programName;
        }

        public Task? Initialization => inner.Initialization;

        public Task InitializeAsync(CancellationToken cancellationToken) => inner.InitializeAsync(cancellationToken);

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : Microsoft.EntityFrameworkCore.DbContext => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
        {
            var setting = inner.GetConnectionSetting(contextType);
            return Database.Value is not { } database
                ? setting
                : new ConnectionSetting
                {
                    ContextTypeName = setting.ContextTypeName,
                    DatabaseEngine = setting.DatabaseEngine,
                    ConnectionString = WithName(new NpgsqlConnectionStringBuilder(setting.ConnectionString) { Database = database }),
                };
        }

        private static string WithName(NpgsqlConnectionStringBuilder builder)
        {
            if (ProgramName.Value is { } name)
            {
                builder.ApplicationName = name;
            }

            return builder.ConnectionString;
        }
    }

    /// <summary>Executes commit, full fee refusal, and locked recovery against real PostgreSQL 2PC.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TwoDatabaseCoordinatorCommitsRefusesAndRecoversOnPostgresAsync()
    {
        using var localScope = ConnectionConfigurator.UseTemporarily(this._localSettings!);
        var store = new PostgresSharedAccountStore(this._canonicalConn);

        await using (var conn = new NpgsqlConnection(this._canonicalConn))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                DELETE FROM data."Account" WHERE "LoginName" IN (@login, @otherLogin);
                INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "IsTemplate", "IsBot", "IsNetworkObservationActive", "VaultPassword", "WCoinC", "WCoinP", "GoblinPoints")
                VALUES
                    (@id, @login, 'x', '', '', now(), 0, 0, false, false, false, false, '', 100, 0, 0),
                    (@otherId, @otherLogin, 'x', '', '', now(), 0, 0, false, false, false, false, '', 100, 0, 0);
                """;
            cmd.Parameters.AddWithValue("id", GuidV7.NewGuid());
            cmd.Parameters.AddWithValue("otherId", GuidV7.NewGuid());
            cmd.Parameters.AddWithValue("login", Login);
            cmd.Parameters.AddWithValue("otherLogin", OtherRealmLogin);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        Guid localAccId;
        using (var local = this._localProvider.CreateNewPlayerContext(this._localConfig))
        {
            if (await local.GetAccountByLoginNameAsync(Login).ConfigureAwait(false) is { } old)
            {
                await local.DeleteAsync(old).ConfigureAwait(false);
                await local.SaveChangesAsync().ConfigureAwait(false);
            }

            var acc = local.CreateNew<Account>();
            acc.LoginName = Login;
            acc.PasswordHash = "x";
            acc.Vault = local.CreateNew<ItemStorage>();
            acc.WCoinC = 100;
            await local.SaveChangesAsync().ConfigureAwait(false);
            localAccId = acc.GetId();
        }

        // 1. Insufficient fee is refused in full.
        using (var local = this._localProvider.CreateNewPlayerContext(this._localConfig))
        {
            var acc = (await local.GetAccountByLoginNameAsync(Login).ConfigureAwait(false))!;
            var refused = await SharedCoinCoordinator.ExecuteAsync(
                store,
                local,
                () => this._localProvider.CreateNewPlayerContext(this._localConfig),
                acc,
                Guid.NewGuid(),
                new CoinBalances(-150, 0, 0),
                "shared-coin-spend",
                "game",
                "h-ins",
                "s9").ConfigureAwait(false);
            Assert.That(refused.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Refused));
        }

        // 2. Valid spend commits canonical PREPARE + local receipt together.
        var opCommit = Guid.NewGuid();
        using (var local = this._localProvider.CreateNewPlayerContext(this._localConfig))
        {
            var acc = (await local.GetAccountByLoginNameAsync(Login).ConfigureAwait(false))!;
            var ok = await SharedCoinCoordinator.ExecuteAsync(
                store,
                local,
                () => this._localProvider.CreateNewPlayerContext(this._localConfig),
                acc,
                opCommit,
                new CoinBalances(-40, 0, 0),
                "shared-coin-spend",
                "game",
                "h-40",
                "s9").ConfigureAwait(false);
            Assert.That(ok.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed));
        }

        // 3. Prepared orphan without local receipt is rolled back by recovery, while prepared tx for other realm is untouched.
        var orphanGid = SharedCoinGid.Build("s9", Guid.NewGuid());
        var otherGid = SharedCoinGid.Build("arena", Guid.NewGuid());
        var pOrphan = (await store.BeginPreparedCoinChangeAsync(Login, new CoinBalances(-20, 0, 0), orphanGid, SharedCoinGid.OperationLockKey(orphanGid)).ConfigureAwait(false))!;
        await pOrphan.DisposeAsync().ConfigureAwait(false);
        var pOther = (await store.BeginPreparedCoinChangeAsync(OtherRealmLogin, new CoinBalances(-5, 0, 0), otherGid, SharedCoinGid.OperationLockKey(otherGid)).ConfigureAwait(false))!;
        await pOther.DisposeAsync().ConfigureAwait(false);

        try
        {
            var report = await SharedCoinCoordinator.RecoverAsync(
                store,
                () => this._localProvider.CreateNewPlayerContext(this._localConfig),
                "s9").ConfigureAwait(false);
            Assert.That(report.RolledBack, Is.EqualTo(new[] { orphanGid }));
            Assert.That(await store.ListPreparedTransactionsAsync("arena").ConfigureAwait(false), Does.Contain(otherGid));
        }
        finally
        {
            await store.RollbackPreparedAsync(otherGid).ConfigureAwait(false);
        }

        var sharedFinal = await store.FindAsync(Login).ConfigureAwait(false);
        Assert.That(sharedFinal!.Coins.WCoinC, Is.EqualTo(60));
        using (var verifyLocal = this._localProvider.CreateNewPlayerContext(this._localConfig))
        {
            Assert.That((await verifyLocal.GetAssetOperationAsync(opCommit).ConfigureAwait(false))?.AccountId, Is.EqualTo(localAccId));
        }
    }

    /// <summary>Coin changes of twenty accounts at once with a single connection to the shared database: all finish, with the right sums on both sides.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ManyCoinChangesFinishWithOneSharedConnectionAsync()
    {
        using var localScope = ConnectionConfigurator.UseTemporarily(this._localSettings!);
        var store = new PostgresSharedAccountStore(this.OneConnection("coins-many", 60));
        var logins = Enumerable.Range(0, 20).Select(i => $"onecon{i:00}").ToList();
        foreach (var login in logins)
        {
            await this.ResetAccountsAsync(100, login).ConfigureAwait(false);
        }

        var results = await Task.WhenAll(logins.Select((login, i) => Task.Run(() => this.SpendAsync(store, login, Guid.NewGuid(), i + 1)))).ConfigureAwait(false);

        Assert.That(results.Select(r => r.Outcome), Is.All.EqualTo(SharedCoinCommitOutcome.Committed));
        for (var i = 0; i < logins.Count; i++)
        {
            await this.AssertCoinsAsync(logins[i], 100 - (i + 1)).ConfigureAwait(false);
        }

        Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.OpenLocksAsync("coins-many").ConfigureAwait(false), Is.Zero);
    }

    /// <summary>The connection breaks after the change was prepared: the change is still ended once, on another connection.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CoinChangeSurvivesALostConnectionAfterThePrepareAsync()
    {
        using var localScope = ConnectionConfigurator.UseTemporarily(this._localSettings!);
        var store = new PostgresSharedAccountStore(this.OneConnection("coins-lost", 15));
        await this.ResetAccountsAsync(100).ConfigureAwait(false);

        var recoveryStore = new PostgresSharedAccountStore(this._canonicalConn);
        Func<IPlayerContext> local = () => this._localProvider.CreateNewPlayerContext(this._localConfig);
        SharedCoinRecoveryReport? during = null;

        // The lock is gone with the connection, but the recovery still leaves the change alone.
        var result = await this.SpendAsync(store, Login, Guid.NewGuid(), 30, async () =>
        {
            await this.EndConnectionsAsync("coins-lost").ConfigureAwait(false);
            during = await SharedCoinCoordinator.RecoverAsync(recoveryStore, local, "s9").ConfigureAwait(false);
        }).ConfigureAwait(false);
        Assert.That(during!.SkippedActive, Has.Count.EqualTo(1));
        Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed));
        await this.AssertCoinsAsync(Login, 70).ConfigureAwait(false);

        // The same, and the program stops before the end of the change: the recovery ends it, and only once.
        result = await this.SpendAsync(new CommitDiesStore(store), Login, Guid.NewGuid(), 20, () => this.EndConnectionsAsync("coins-lost")).ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.CanonicalCommitDeferred));
        Assert.That((await SharedCoinCoordinator.RecoverAsync(recoveryStore, local, "s9").ConfigureAwait(false)).Committed, Has.Count.EqualTo(1));
        Assert.That((await SharedCoinCoordinator.RecoverAsync(recoveryStore, local, "s9").ConfigureAwait(false)).Committed, Is.Empty);
        await this.AssertCoinsAsync(Login, 50).ConfigureAwait(false);
    }

    /// <summary>The recovery leaves a change alone while its own save runs.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RecoverySkipsACoinChangeWhoseSaveRunsAsync()
    {
        using var localScope = ConnectionConfigurator.UseTemporarily(this._localSettings!);
        var store = new PostgresSharedAccountStore(this.OneConnection("coins-saving", 15));
        await this.ResetAccountsAsync(100).ConfigureAwait(false);
        var operation = Guid.NewGuid();
        SharedCoinRecoveryReport? during = null;
        var locks = 0L;

        var result = await this.SpendAsync(store, Login, operation, 30, async () =>
        {
            locks = await this.OpenLocksAsync("coins-saving").ConfigureAwait(false);
            during = await SharedCoinCoordinator.RecoverAsync(
                new PostgresSharedAccountStore(this._canonicalConn),
                () => this._localProvider.CreateNewPlayerContext(this._localConfig),
                "s9").ConfigureAwait(false);
        }).ConfigureAwait(false);

        Assert.That(locks, Is.EqualTo(1), "the session's lock is the only one, and no transaction is open");
        Assert.That(during!.SkippedActive, Is.EqualTo(new[] { SharedCoinGid.Build("s9", operation) }));
        Assert.That(during.RolledBack.Concat(during.Committed), Is.Empty);
        Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed));
        await this.AssertCoinsAsync(Login, 70).ConfigureAwait(false);
    }

    /// <summary>A refused, failed or canceled change gives its connection back without lock and without transaction.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FailedCoinChangeGivesItsConnectionBackCleanAsync()
    {
        using var localScope = ConnectionConfigurator.UseTemporarily(this._localSettings!);
        var store = new PostgresSharedAccountStore(this.OneConnection("coins-failed", 15));
        await this.ResetAccountsAsync(100).ConfigureAwait(false);

        async Task<PreparedCoinTransaction?> BeginAsync(int coins, CancellationToken cancellationToken = default)
        {
            var gid = SharedCoinGid.Build("s9", Guid.NewGuid());
            return await store.BeginPreparedCoinChangeAsync(Login, new CoinBalances(coins, 0, 0), gid, SharedCoinGid.OperationLockKey(gid), cancellationToken).ConfigureAwait(false);
        }

        Assert.That(await BeginAsync(-1000).ConfigureAwait(false), Is.Null);
        Assert.That(await this.OpenLocksAsync("coins-failed").ConfigureAwait(false), Is.Zero, "refused");

        await using (var other = new NpgsqlConnection(this._canonicalConn))
        {
            await other.OpenAsync().ConfigureAwait(false);
            await using var transaction = await other.BeginTransactionAsync().ConfigureAwait(false);
            await using (var hold = new NpgsqlCommand("""SELECT 1 FROM data."Account" WHERE "LoginName" = @login FOR UPDATE""", other, transaction))
            {
                hold.Parameters.AddWithValue("login", Login);
                await hold.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            Assert.CatchAsync<PostgresException>(async () => await BeginAsync(-10).ConfigureAwait(false), "gives up waiting for the row");
            Assert.That(await this.OpenLocksAsync("coins-failed").ConfigureAwait(false), Is.Zero, "failed");

            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            Assert.CatchAsync<OperationCanceledException>(async () => await BeginAsync(-10, cancel.Token).ConfigureAwait(false));
            Assert.That(await this.OpenLocksAsync("coins-failed").ConfigureAwait(false), Is.Zero, "canceled");
        }

        Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);
        Assert.That((await this.SpendAsync(store, Login, Guid.NewGuid(), 10).ConfigureAwait(false)).Outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed));
        await this.AssertCoinsAsync(Login, 90).ConfigureAwait(false);
    }

    /// <summary>A change canceled at any point leaves no lock, no open transaction and no changed balance.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CoinChangeCanceledAtAnyPointLeavesNothingBehindAsync()
    {
        using var localScope = ConnectionConfigurator.UseTemporarily(this._localSettings!);
        var store = new PostgresSharedAccountStore(this.OneConnection("coins-canceled", 15));
        await this.ResetAccountsAsync(100).ConfigureAwait(false);

        // How long a change takes here, so that the cancellations are spread over all of its commands.
        var whole = TimeSpan.MaxValue;
        for (var i = 0; i < 5; i++)
        {
            var gid = SharedCoinGid.Build("s9", Guid.NewGuid());
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await using var prepared = await store.BeginPreparedCoinChangeAsync(Login, new CoinBalances(-10, 0, 0), gid, SharedCoinGid.OperationLockKey(gid)).ConfigureAwait(false);
            whole = watch.Elapsed < whole ? watch.Elapsed : whole;
            await store.RollbackPreparedAsync(gid).ConfigureAwait(false);
        }

        const int attempts = 100;
        var canceled = 0;
        for (var i = 0; i < attempts; i++)
        {
            var gid = SharedCoinGid.Build("s9", Guid.NewGuid());
            using var cancel = new CancellationTokenSource();
            var delay = whole * (1.5 * i / attempts);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var canceling = Task.Run(() =>
            {
                SpinWait.SpinUntil(() => watch.Elapsed >= delay);
                cancel.Cancel();
            });
            try
            {
                if (await store.BeginPreparedCoinChangeAsync(Login, new CoinBalances(-10, 0, 0), gid, SharedCoinGid.OperationLockKey(gid), cancel.Token).ConfigureAwait(false) is { } prepared)
                {
                    await store.RollbackPreparedAsync(gid).ConfigureAwait(false);
                    await prepared.DisposeAsync().ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                canceled++;
            }

            await canceling.ConfigureAwait(false);
            Assert.That(await this.OpenLocksAsync("coins-canceled").ConfigureAwait(false), Is.Zero, $"canceled after {delay}");
        }

        TestContext.Out.WriteLine($"{canceled} of {attempts} changes were canceled before they were prepared (a whole one takes {whole.TotalMilliseconds:0.0} ms).");
        Assert.That(canceled, Is.Positive);
        await SharedCoinCoordinator.RecoverAsync(new PostgresSharedAccountStore(this._canonicalConn), () => this._localProvider.CreateNewPlayerContext(this._localConfig), "s9").ConfigureAwait(false);
        Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);
        await this.AssertCoinsAsync(Login, 100).ConfigureAwait(false);
    }

    /// <summary>
    /// Three seasons, each with a database and a shared pool of its own, change the coins of the same hundred accounts at
    /// once, some requests are sent twice, and the recovery runs meanwhile: nothing is lost, doubled or left behind.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ThreeSeasonsChangeTheSameCoinsAtOnceAsync()
    {
        const int accountCount = 100;
        const int changesPerSeason = 200;
        const int startCoins = 1000;
        string[] seasons = [HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];
        var poolSize = DatabaseConnectionLimits.SharedDatabasePoolSizeFor(DatabaseConnectionLimits.ProgramsPerServer);
        var logins = Enumerable.Range(0, accountCount).Select(i => $"load{i:000}").ToList();
        using (ConnectionConfigurator.UseTemporarily(this._localSettings!))
        {
            foreach (var login in logins)
            {
                await this.ResetAccountsAsync(startCoins, login).ConfigureAwait(false);
            }
        }

        var template = new NpgsqlConnectionStringBuilder(this._localSettings!.GetConnectionSetting(typeof(EntityDataContext)).ConnectionString!).Database!;
        var databases = seasons.ToDictionary(season => season, season => $"{template}_load_{season}");
        try
        {
            foreach (var database in databases.Values)
            {
                await this.CopyDatabaseAsync(template, database).ConfigureAwait(false);
            }

            using var localScope = ConnectionConfigurator.UseTemporarily(new SeasonOfTheTaskSettingProvider(this._localSettings!));
            var stores = seasons.ToDictionary(season => season, season => new PostgresSharedAccountStore(new NpgsqlConnectionStringBuilder(this._canonicalConn)
            {
                MinPoolSize = 0,
                MaxPoolSize = poolSize,
                Timeout = DatabaseConnectionLimits.PoolWaitSeconds,
                ApplicationName = $"coins-load-{season}",
            }.ConnectionString));

            // As the server does: one change of an account at a time in each season, the seasons know nothing of each other.
            var accountLocks = seasons.SelectMany(season => logins.Select(login => (season, login))).ToDictionary(key => key, _ => new SemaphoreSlim(1, 1));
            var seasonCoins = new System.Collections.Concurrent.ConcurrentDictionary<(string Season, string Login), int>();
            var outcomes = new System.Collections.Concurrent.ConcurrentBag<SharedCoinCommitOutcome>();
            var random = new Random(20261224);
            var changes = seasons.SelectMany(season => Enumerable.Range(0, changesPerSeason).Select(i => (
                Season: season,
                Login: logins[i < accountCount ? i : random.Next(10)],
                Coins: random.Next(1, 10),
                Operation: Guid.NewGuid(),
                Twice: i % 10 == 0))).OrderBy(_ => random.Next()).ToList();

            async Task ChangeAsync((string Season, string Login, int Coins, Guid Operation, bool Twice) change)
            {
                SeasonOfTheTaskSettingProvider.Database.Value = databases[change.Season];
                var accountLock = accountLocks[(change.Season, change.Login)];
                await accountLock.WaitAsync().ConfigureAwait(false);
                try
                {
                    var result = await this.SpendAsync(stores[change.Season], change.Login, change.Operation, change.Coins, realm: change.Season).ConfigureAwait(false);
                    outcomes.Add(result.Outcome);

                    // A repeated request reads the shared balance, but saves nothing.
                    if (result.Outcome == SharedCoinCommitOutcome.Committed)
                    {
                        seasonCoins[(change.Season, change.Login)] = result.After.WCoinC;
                    }
                }
                finally
                {
                    accountLock.Release();
                }
            }

            using var finished = new CancellationTokenSource();
            var recoveries = 0;
            var watching = this.WatchConnectionsAsync("coins-load-", finished.Token);
            var recovering = seasons.Select(season => Task.Run(async () =>
            {
                SeasonOfTheTaskSettingProvider.Database.Value = databases[season];
                while (!finished.IsCancellationRequested)
                {
                    var report = await SharedCoinCoordinator.RecoverAsync(stores[season], () => this._localProvider.CreateNewPlayerContext(this._localConfig), season).ConfigureAwait(false);
                    Assert.That(report.RolledBack, Is.Empty, "no change died");
                    Interlocked.Increment(ref recoveries);
                    await Task.Delay(100).ConfigureAwait(false);
                }
            })).ToList();

            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await Task.WhenAll(changes.Concat(changes.Where(change => change.Twice)).Select(change => Task.Run(() => ChangeAsync(change)))).ConfigureAwait(false);
            }
            finally
            {
                watch.Stop();
                await finished.CancelAsync().ConfigureAwait(false);
            }

            await Task.WhenAll(recovering).ConfigureAwait(false);
            var (peak, peakOfOne) = await watching.ConfigureAwait(false);
            TestContext.Out.WriteLine($"{changes.Count} changes ({outcomes.Count} requests) of {accountCount} accounts in {watch.Elapsed.TotalSeconds:0.0} s, {recoveries} recoveries, at most {peak} connections ({peakOfOne} of one season; pools {seasons.Length} x {poolSize}).");

            Assert.That(outcomes.Count(o => o == SharedCoinCommitOutcome.Committed), Is.EqualTo(changes.Count));
            Assert.That(outcomes.Count(o => o == SharedCoinCommitOutcome.AlreadyCommitted), Is.EqualTo(changes.Count(change => change.Twice)));
            Assert.That(peak, Is.Positive.And.LessThanOrEqualTo(seasons.Length * poolSize));
            Assert.That(peakOfOne, Is.LessThanOrEqualTo(poolSize));

            // The shared balances: every change of every season, once.
            foreach (var login in logins)
            {
                var spent = changes.Where(change => change.Login == login).Sum(change => change.Coins);
                Assert.That((await stores[seasons[0]].FindAsync(login).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(startCoins - spent), login);
            }

            foreach (var season in seasons)
            {
                Assert.That(await stores[season].ListPreparedTransactionsAsync(season).ConfigureAwait(false), Is.Empty, season);
                Assert.That(await this.OpenLocksAsync($"coins-load-{season}").ConfigureAwait(false), Is.Zero, season);

                // The season's side: exactly its own receipts with the right amounts, and the balance after its last change.
                var expected = changes.Where(change => change.Season == season).ToDictionary(change => change.Operation, change => (change.Login, -change.Coins));
                Assert.That(await this.ReadReceiptsAsync(databases[season]).ConfigureAwait(false), Is.EquivalentTo(expected), season);
                SeasonOfTheTaskSettingProvider.Database.Value = databases[season];
                using var context = this._localProvider.CreateNewPlayerContext(this._localConfig);
                foreach (var login in logins)
                {
                    Assert.That((await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.WCoinC, Is.EqualTo(seasonCoins[(season, login)]), $"{login}, {season}");
                }
            }
        }
        finally
        {
            SeasonOfTheTaskSettingProvider.Database.Value = null;
            foreach (var database in databases.Values)
            {
                await this.DropDatabaseAsync(database).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// All four seasons at their busiest: 300 saves, 100 logins and 200 coin changes at once, with the running marks, the
    /// recoveries and a backup of all databases next to them. Everything is saved, nothing waits too long for a
    /// connection, and the connections stay within the limit.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FourSeasonsSaveLogInAndChangeCoinsDuringABackupAsync()
    {
        const int savesPerSeason = 75;
        const int loginsPerSeason = 25;
        const int coinChangesPerSeason = 50;
        const int startCoins = 1000;
        const int mostConnections = 253; // the programs' budget of 247, four running marks and two recoveries
        const string programPrefix = "four-";
        string[] seasons = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];
        var coinLogins = Enumerable.Range(0, coinChangesPerSeason).Select(i => $"load{i:000}").ToList();
        var saveLogins = Enumerable.Range(0, savesPerSeason).Select(i => $"save{i:000}").ToList();
        using (ConnectionConfigurator.UseTemporarily(this._localSettings!))
        {
            foreach (var login in coinLogins.Concat(saveLogins))
            {
                await this.ResetAccountsAsync(startCoins, login).ConfigureAwait(false);
            }
        }

        var template = new NpgsqlConnectionStringBuilder(this._localSettings!.GetConnectionSetting(typeof(EntityDataContext)).ConnectionString!).Database!;
        var databases = seasons.ToDictionary(season => season, season => $"{template}_four_{season}");
        var programCount = Environment.GetEnvironmentVariable(DatabaseConnectionLimits.ProgramCountVariableName);
        Environment.SetEnvironmentVariable(DatabaseConnectionLimits.ProgramCountVariableName, "4");
        var marks = new List<SharedCoinRealmPresence>();
        try
        {
            foreach (var database in databases.Values)
            {
                await this.CopyDatabaseAsync(template, database).ConfigureAwait(false);
            }

            using var localScope = ConnectionConfigurator.UseTemporarily(new SeasonOfTheTaskSettingProvider(this._localSettings!));
            string Shared(string name) => new NpgsqlConnectionStringBuilder(this._canonicalConn)
            {
                MinPoolSize = 0,
                MaxPoolSize = DatabaseConnectionLimits.SharedDatabasePoolSizeFor(DatabaseConnectionLimits.ProgramsPerServer),
                Timeout = DatabaseConnectionLimits.PoolWaitSeconds,
                ApplicationName = programPrefix + name,
            }.ConnectionString;
            var stores = seasons.ToDictionary(season => season, season => new PostgresSharedAccountStore(Shared(season)));
            foreach (var season in seasons)
            {
                marks.Add(new SharedCoinRealmPresence(Shared(season), season));
                await marks[^1].EnsureHeldAsync(default).ConfigureAwait(false);
            }

            var item = this._localConfig.Items.First(definition => definition is { Group: 14, Number: 13 });

            async Task SaveAsync(string season, int index)
            {
                SeasonOfTheTaskSettingProvider.Use(databases[season], programPrefix + season);
                using var context = this._localProvider.CreateNewPlayerContext(this._localConfig);
                var account = (await context.GetAccountByLoginNameAsync(saveLogins[index]).ConfigureAwait(false))!;
                account.Vault!.Money = MoneyOf(season, index);
                var jewel = context.CreateNew<Item>();
                jewel.Definition = item;
                jewel.ItemSlot = (byte)(index % 100);
                jewel.Durability = 1;
                account.Vault.Items.Add(jewel);
                Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True, $"{saveLogins[index]}, {season}");
            }

            async Task LogInAsync(string season, int index)
            {
                SeasonOfTheTaskSettingProvider.Use(databases[season], programPrefix + season);
                using var context = this._localProvider.CreateNewPlayerContext(this._localConfig);
                Assert.That(await context.GetAccountByLoginNameAsync(coinLogins[index]).ConfigureAwait(false), Is.Not.Null);
                Assert.That(await stores[season].FindAsync(coinLogins[index]).ConfigureAwait(false), Is.Not.Null);
            }

            async Task ChangeCoinsAsync(string season, int index, Guid operation)
            {
                SeasonOfTheTaskSettingProvider.Use(databases[season], programPrefix + season);
                var result = await this.SpendAsync(stores[season], coinLogins[index], operation, CoinsOf(season, index), realm: season).ConfigureAwait(false);
                Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed), $"{coinLogins[index]}, {season}");
            }

            using var finished = new CancellationTokenSource();
            var watching = this.WatchConnectionsAsync(programPrefix, finished.Token);
            var watchingBackup = this.WatchConnectionsAsync("pg_dump", finished.Token);
            var hostRecovery = new SharedCoinLeftoverRecovery(Shared("host"), null, null, NullLogger.Instance);
            var recovering = Task.Run(async () =>
            {
                while (!finished.IsCancellationRequested)
                {
                    var report = await hostRecovery.ResolveAsync(TimeSpan.Zero, default).ConfigureAwait(false);
                    Assert.That(report.Committed.Concat(report.RolledBack), Is.Empty, "all seasons run");
                    await Task.Delay(50).ConfigureAwait(false);
                }
            });

            var operations = seasons.SelectMany(season => Enumerable.Range(0, coinChangesPerSeason).Select(i => (Season: season, Index: i, Id: Guid.NewGuid()))).ToList();
            var random = new Random(20261224);
            var work = seasons.SelectMany(season => Enumerable.Range(0, savesPerSeason).Select(i => (Func<Task>)(() => SaveAsync(season, i))))
                .Concat(seasons.SelectMany(season => Enumerable.Range(0, loginsPerSeason).Select(i => (Func<Task>)(() => LogInAsync(season, i)))))
                .Concat(operations.Select(o => (Func<Task>)(() => ChangeCoinsAsync(o.Season, o.Index, o.Id))))
                .OrderBy(_ => random.Next()).ToList();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var backup = this.BackUpAsync([new NpgsqlConnectionStringBuilder(this._canonicalConn).Database!, .. databases.Values]);
            try
            {
                await Task.WhenAll(work.Select(Task.Run)).ConfigureAwait(false);
            }
            finally
            {
                watch.Stop();
                await backup.ConfigureAwait(false);
                await finished.CancelAsync().ConfigureAwait(false);
            }

            await recovering.ConfigureAwait(false);
            var (peak, peakOfOne) = await watching.ConfigureAwait(false);
            var (peakOfBackup, _) = await watchingBackup.ConfigureAwait(false);
            TestContext.Out.WriteLine($"{work.Count} operations of four seasons in {watch.Elapsed.TotalSeconds:0.0} s, at most {peak} connections ({peakOfOne} of one season), backup {(await backup ? "done" : "not tried")} with {peakOfBackup}.");
            Assert.That(peak, Is.Positive.And.LessThanOrEqualTo(mostConnections));

            foreach (var login in coinLogins.Index())
            {
                var spent = seasons.Sum(season => CoinsOf(season, login.Index));
                Assert.That((await stores[seasons[0]].FindAsync(login.Item).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(startCoins - spent), login.Item);
            }

            foreach (var season in seasons)
            {
                Assert.That(await stores[season].ListPreparedTransactionsAsync(season).ConfigureAwait(false), Is.Empty, season);
                var expected = operations.Where(o => o.Season == season).ToDictionary(o => o.Id, o => (coinLogins[o.Index], -CoinsOf(season, o.Index)));
                Assert.That(await this.ReadReceiptsAsync(databases[season]).ConfigureAwait(false), Is.EquivalentTo(expected), season);
                SeasonOfTheTaskSettingProvider.Use(databases[season], programPrefix + season);
                using var context = this._localProvider.CreateNewPlayerContext(this._localConfig);
                foreach (var login in saveLogins.Index())
                {
                    var vault = (await context.GetAccountByLoginNameAsync(login.Item).ConfigureAwait(false))!.Vault!;
                    Assert.That((vault.Money, vault.Items.Count), Is.EqualTo((MoneyOf(season, login.Index), 1)), $"{login.Item}, {season}");
                }
            }
        }
        finally
        {
            SeasonOfTheTaskSettingProvider.Use(null, null);
            Environment.SetEnvironmentVariable(DatabaseConnectionLimits.ProgramCountVariableName, programCount);
            foreach (var mark in marks)
            {
                await mark.DisposeAsync().ConfigureAwait(false);
            }

            foreach (var database in databases.Values)
            {
                await this.DropDatabaseAsync(database).ConfigureAwait(false);
            }
        }

        int MoneyOf(string season, int index) => (10_000 * (Array.IndexOf(seasons, season) + 1)) + index;

        int CoinsOf(string season, int index) => Array.IndexOf(seasons, season) + 1 + (index % 7);
    }

    /// <summary>Saves the databases one after the other, as the launcher does.</summary>
    /// <param name="databases">The databases.</param>
    /// <returns>Whether the PostgreSQL programs are there.</returns>
    private async Task<bool> BackUpAsync(IReadOnlyList<string> databases)
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES_BIN") is not { Length: > 0 } programs)
        {
            return false;
        }

        var server = new NpgsqlConnectionStringBuilder(this._canonicalConn);
        foreach (var database in databases)
        {
            var file = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"{database}-{Guid.NewGuid():N}.dump");
            var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(programs, "pg_dump")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            start.Environment["PGPASSWORD"] = server.Password;
            foreach (var argument in new[] { "-h", server.Host!, "-p", server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), "-U", server.Username!, "-Fc", "-f", file, database })
            {
                start.ArgumentList.Add(argument);
            }

            try
            {
                using var process = System.Diagnostics.Process.Start(start)!;
                var errors = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
                await process.WaitForExitAsync().ConfigureAwait(false);
                Assert.That(process.ExitCode, Is.Zero, errors);
                Assert.That(new FileInfo(file).Length, Is.Positive);
            }
            finally
            {
                File.Delete(file);
            }
        }

        return true;
    }

    private async Task<(long All, long One)> WatchConnectionsAsync(string prefix, CancellationToken cancellationToken)
    {
        var all = 0L;
        var one = 0L;
        await using var conn = new NpgsqlConnection(this._canonicalConn);
        await conn.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        while (!cancellationToken.IsCancellationRequested)
        {
            await using (var cmd = new NpgsqlCommand("SELECT count(*) FROM pg_stat_activity WHERE starts_with(application_name, @prefix) GROUP BY application_name", conn))
            {
                cmd.Parameters.AddWithValue("prefix", prefix);
                var sum = 0L;
                await using var reader = await cmd.ExecuteReaderAsync(CancellationToken.None).ConfigureAwait(false);
                while (await reader.ReadAsync(CancellationToken.None).ConfigureAwait(false))
                {
                    one = Math.Max(one, reader.GetInt64(0));
                    sum += reader.GetInt64(0);
                }

                all = Math.Max(all, sum);
            }

            await Task.Delay(10, CancellationToken.None).ConfigureAwait(false);
        }

        return (all, one);
    }

    private async Task<Dictionary<Guid, (string Login, int Coins)>> ReadReceiptsAsync(string database)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(this._canonicalConn) { Database = database, Pooling = false }.ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""SELECT "Id", "Detail" FROM data."AssetOperation" WHERE "Detail" LIKE '%"loginName":"load%'""", conn);
        var receipts = new Dictionary<Guid, (string Login, int Coins)>();
        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            using var detail = System.Text.Json.JsonDocument.Parse(reader.GetString(1));
            receipts.Add(reader.GetGuid(0), (detail.RootElement.GetProperty("loginName").GetString()!, detail.RootElement.GetProperty("delta").GetProperty("c").GetInt32()));
        }

        return receipts;
    }

    private async Task CopyDatabaseAsync(string from, string to)
    {
        await this.DropDatabaseAsync(to).ConfigureAwait(false);
        NpgsqlConnection.ClearAllPools();
        await this.ExecuteOnServerAsync($"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{from}'").ConfigureAwait(false);
        await this.ExecuteOnServerAsync($"CREATE DATABASE \"{to}\" TEMPLATE \"{from}\"").ConfigureAwait(false);
    }

    private Task DropDatabaseAsync(string database) => this.ExecuteOnServerAsync($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");

    private async Task ExecuteOnServerAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(this._canonicalConn) { Database = "postgres", Pooling = false }.ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private string OneConnection(string name, int waitSeconds)
        => new NpgsqlConnectionStringBuilder(this._canonicalConn) { MinPoolSize = 0, MaxPoolSize = 1, Timeout = waitSeconds, ApplicationName = name }.ConnectionString;

    private async Task<SharedCoinCommitResult> SpendAsync(ICoordinatedSharedCoinStore store, string login, Guid operation, int coins, Func<Task>? duringSave = null, string realm = "s9")
    {
        Func<IPlayerContext> create = () => this._localProvider.CreateNewPlayerContext(this._localConfig);
        using var context = create();
        var account = (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
        return await SharedCoinCoordinator.ExecuteAsync(
            store,
            context,
            create,
            account,
            operation,
            new CoinBalances(-coins, 0, 0),
            "shared-coin-spend",
            "game",
            "h",
            realm,
            beforeLocalSave: async (_, _) => await (duringSave?.Invoke() ?? Task.CompletedTask).ConfigureAwait(false)).ConfigureAwait(false);
    }

    private async Task AssertCoinsAsync(string login, int coins)
    {
        Assert.That((await new PostgresSharedAccountStore(this._canonicalConn).FindAsync(login).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(coins), $"{login}, shared");
        using var context = this._localProvider.CreateNewPlayerContext(this._localConfig);
        Assert.That((await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.WCoinC, Is.EqualTo(coins), $"{login}, season");
    }

    private async Task<long> OpenLocksAsync(string name)
    {
        await using var conn = new NpgsqlConnection(this._canonicalConn);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT (SELECT count(*) FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid WHERE a.application_name = @name AND l.locktype = 'advisory')
                 + (SELECT count(*) FROM pg_stat_activity WHERE application_name = @name AND state <> 'idle')
            """,
            conn);
        cmd.Parameters.AddWithValue("name", name);
        return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task EndConnectionsAsync(string name)
    {
        await using var conn = new NpgsqlConnection(this._canonicalConn);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE application_name = @name", conn);
        cmd.Parameters.AddWithValue("name", name);
        Assert.That(await cmd.ExecuteScalarAsync().ConfigureAwait(false), Is.EqualTo(1L), "the change holds exactly one connection");
    }

    /// <summary>
    /// Recovery after the Season 9 server died at each stage of a spend: after PREPARE (no local receipt: rolled back),
    /// after the local commit (receipt there, canonical still prepared: committed), and with the local database unreadable
    /// (kept prepared, then rolled back once it can be read). Nothing stays in pg_prepared_xacts.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RecoveryResolvesEachStageOfADeadSpendOnPostgresAsync()
    {
        using var localScope = ConnectionConfigurator.UseTemporarily(this._localSettings!);
        var store = new PostgresSharedAccountStore(this._canonicalConn);
        await this.ResetAccountsAsync(100).ConfigureAwait(false);
        Func<IPlayerContext> local = () => this._localProvider.CreateNewPlayerContext(this._localConfig);

        // After PREPARE: the process died before its local commit.
        var afterPrepare = SharedCoinGid.Build("s9", Guid.NewGuid());
        await (await store.BeginPreparedCoinChangeAsync(Login, new CoinBalances(-20, 0, 0), afterPrepare, SharedCoinGid.OperationLockKey(afterPrepare)).ConfigureAwait(false))!.DisposeAsync().ConfigureAwait(false);
        Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Does.Contain(afterPrepare));
        var first = await SharedCoinCoordinator.RecoverAsync(store, local, "s9").ConfigureAwait(false);
        Assert.That(first.RolledBack, Is.EqualTo(new[] { afterPrepare }));
        Assert.That((await store.FindAsync(Login).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(100));

        // After the local commit: the receipt is there, the canonical COMMIT PREPARED never ran.
        var operation = Guid.NewGuid();
        var dying = new CommitDiesStore(store);
        using (var context = local())
        {
            var account = (await context.GetAccountByLoginNameAsync(Login).ConfigureAwait(false))!;
            var result = await SharedCoinCoordinator.ExecuteAsync(dying, context, local, account, operation, new CoinBalances(-30, 0, 0), "shared-coin-spend", "game", "h-30", "s9").ConfigureAwait(false);
            Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.CanonicalCommitDeferred));
        }

        var afterLocalCommit = SharedCoinGid.Build("s9", operation);
        Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Does.Contain(afterLocalCommit));
        var second = await SharedCoinCoordinator.RecoverAsync(store, local, "s9").ConfigureAwait(false);
        Assert.That(second.Committed, Is.EqualTo(new[] { afterLocalCommit }));
        Assert.That((await store.FindAsync(Login).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(70));
        using (var check = local())
        {
            Assert.That(await check.GetAssetOperationAsync(operation).ConfigureAwait(false), Is.Not.Null, "the local receipt");
        }

        // The local database can't be read: the prepared transaction stays until it can.
        var unreadable = SharedCoinGid.Build("s9", Guid.NewGuid());
        await (await store.BeginPreparedCoinChangeAsync(Login, new CoinBalances(-5, 0, 0), unreadable, SharedCoinGid.OperationLockKey(unreadable)).ConfigureAwait(false))!.DisposeAsync().ConfigureAwait(false);
        var third = await SharedCoinCoordinator.RecoverAsync(store, () => throw new InvalidOperationException("local database down"), "s9").ConfigureAwait(false);
        Assert.That(third.KeptPendingLocalUnreadable, Is.EqualTo(new[] { unreadable }), $"lock={third.LockAcquired} committed=[{string.Join(",", third.Committed)}] rolledBack=[{string.Join(",", third.RolledBack)}] skippedActive=[{string.Join(",", third.SkippedActive)}] prepared=[{string.Join(",", await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false))}]");
        var fourth = await SharedCoinCoordinator.RecoverAsync(store, local, "s9").ConfigureAwait(false);
        Assert.That(fourth.RolledBack, Is.EqualTo(new[] { unreadable }));

        Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);
        Assert.That((await store.FindAsync(Login).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(70));
    }

    /// <summary>
    /// While a prepared transaction of a dead season server holds an account's row, a canonical write of that account's
    /// coins (raw SQL, as the website does, and the game's own save) gives up after lock_timeout instead of hanging.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CanonicalCoinWriteFailsFastWhileAPreparedTransactionHoldsTheRowAsync()
    {
        using var localScope = ConnectionConfigurator.UseTemporarily(this._localSettings!);
        var store = new PostgresSharedAccountStore(this._canonicalConn);
        await this.ResetAccountsAsync(100).ConfigureAwait(false);
        var gid = SharedCoinGid.Build("s9", Guid.NewGuid());
        await (await store.BeginPreparedCoinChangeAsync(Login, new CoinBalances(-10, 0, 0), gid, SharedCoinGid.OperationLockKey(gid)).ConfigureAwait(false))!.DisposeAsync().ConfigureAwait(false);
        var previous = Environment.GetEnvironmentVariable("HNMO_DB_LOCK_TIMEOUT_MS");
        Environment.SetEnvironmentVariable("HNMO_DB_LOCK_TIMEOUT_MS", "1500");
        try
        {
            // Raw SQL on a connection string of the server (the default lock_timeout comes with it).
            var raw = ConnectionConfigurator.WithLockTimeout(new NpgsqlConnectionStringBuilder(this._canonicalConn) { Options = null }.ConnectionString);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await using (var conn = new NpgsqlConnection(raw))
            {
                await conn.OpenAsync().ConfigureAwait(false);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """UPDATE data."Account" SET "WCoinC" = "WCoinC" + 1 WHERE "LoginName" = @login""";
                cmd.Parameters.AddWithValue("login", Login);
                var error = Assert.ThrowsAsync<PostgresException>(async () => await cmd.ExecuteNonQueryAsync().ConfigureAwait(false));
                Assert.That(ConnectionConfigurator.IsLockTimeout(error), Is.True, error?.SqlState);
            }

            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(8)), "gave up instead of waiting without end");

            // The game's own save of the account (Entity Framework) gives up the same way.
            using (ConnectionConfigurator.UseTemporarily(this._canonicalSettings!))
            using (var context = this._canonicalProvider.CreateNewPlayerContext(this._canonicalConfig))
            {
                var account = (await context.GetAccountByLoginNameAsync(Login).ConfigureAwait(false))!;
                account.WCoinC += 5;

                // Only the save itself: loading the first account of a process takes seconds on a busy computer.
                watch.Restart();
                var error = Assert.CatchAsync(async () => await context.SaveChangesAsync().ConfigureAwait(false));
                watch.Stop();
                Assert.That(ConnectionConfigurator.IsLockTimeout(error), Is.True, error?.ToString());
            }

            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(8)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_DB_LOCK_TIMEOUT_MS", previous);
            await store.RollbackPreparedAsync(gid).ConfigureAwait(false);
        }

        Assert.That((await store.FindAsync(Login).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(100), "nothing was written");
    }

    /// <summary>
    /// The answer of the season's commit is lost while PostgreSQL still works on it: the receipt isn't visible yet, but
    /// the coins must not go back. Once the commit has landed, the recovery takes the coins.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ReceiptStillBeingCommittedNeverGivesTheCoinsBackOnPostgresAsync()
    {
        using var localScope = ConnectionConfigurator.UseTemporarily(this._localSettings!);
        var store = new PostgresSharedAccountStore(this._canonicalConn);
        await this.ResetAccountsAsync(100).ConfigureAwait(false);
        Func<IPlayerContext> local = () => this._localProvider.CreateNewPlayerContext(this._localConfig);
        var operation = Guid.NewGuid();
        var gid = SharedCoinGid.Build("s9", operation);

        await using var finishing = new NpgsqlConnection(PersistenceContextProvider.ResolveConnectionString()!);
        await finishing.OpenAsync().ConfigureAwait(false);
        await using var transaction = await finishing.BeginTransactionAsync().ConfigureAwait(false);
        async ValueTask<AssetCommitStatus> LoseTheAnswerAsync()
        {
            await InsertReceiptAsync(finishing, transaction, operation).ConfigureAwait(false);
            throw new IOException("the answer of the commit was lost");
        }

        var lostAnswer = new Moq.Mock<IPlayerContext>();
        lostAnswer.Setup(c => c.SaveChangesWithAssetOperationAsync(Moq.It.IsAny<AssetOperationRequest>(), Moq.It.IsAny<CancellationToken>()))
            .Returns(() => LoseTheAnswerAsync());

        using (var context = local())
        {
            var account = (await context.GetAccountByLoginNameAsync(Login).ConfigureAwait(false))!;
            var result = await SharedCoinCoordinator.ExecuteAsync(store, lostAnswer.Object, local, account, operation, new CoinBalances(-30, 0, 0), "shared-coin-spend", "game", "h", "s9").ConfigureAwait(false);
            Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Uncertain));
        }

        var open = await SharedCoinCoordinator.RecoverAsync(store, local, "s9").ConfigureAwait(false);
        Assert.That(open.KeptPendingLocalUnreadable, Is.EqualTo(new[] { gid }));

        await transaction.CommitAsync().ConfigureAwait(false);
        var settled = await SharedCoinCoordinator.RecoverAsync(store, local, "s9").ConfigureAwait(false);
        Assert.That(settled.Committed, Is.EqualTo(new[] { gid }));
        Assert.That((await store.FindAsync(Login).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(70));
    }

    /// <summary>
    /// The program with the shared database settles what a stopped season left open, by the receipt in that season's
    /// database. It leaves young ones, those of a running season and those it can't read alone.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LeftoversOfAStoppedSeasonAreSettledFromItsReceiptsOnPostgresAsync()
    {
        using var localScope = ConnectionConfigurator.UseTemporarily(this._localSettings!);
        var store = new PostgresSharedAccountStore(this._canonicalConn);
        await this.ResetAccountsAsync(100).ConfigureAwait(false);
        var recovery = new SharedCoinLeftoverRecovery(this._canonicalConn, null, null, NullLogger.Instance);

        // Stopped after its local commit: the receipt is there.
        var bought = Guid.NewGuid();
        var boughtGid = await PrepareLeftoverAsync(store, "s9", bought, -30).ConfigureAwait(false);
        await using (var season = new NpgsqlConnection(PersistenceContextProvider.ResolveConnectionString()!))
        {
            await season.OpenAsync().ConfigureAwait(false);
            await InsertReceiptAsync(season, null, bought).ConfigureAwait(false);
        }

        var young = await recovery.ResolveAsync(TimeSpan.FromHours(1), default).ConfigureAwait(false);
        Assert.That(young.Committed.Concat(young.RolledBack).Concat(young.KeptPending), Is.Empty);

        await using (var running = new SharedCoinRealmPresence(this._canonicalConn, "s9"))
        {
            await running.EnsureHeldAsync(default).ConfigureAwait(false);
            await running.EnsureHeldAsync(default).ConfigureAwait(false);
            Assert.That((await recovery.ResolveAsync(TimeSpan.Zero, default).ConfigureAwait(false)).Skipped, Is.EqualTo(new[] { boughtGid }), "the season runs");

            // The running season itself settles it, without waiting for a login.
            var own = new SharedCoinLeftoverRecovery(this._canonicalConn, "s9", PersistenceContextProvider.ResolveConnectionString()!, NullLogger.Instance);
            Assert.That((await own.ResolveAsync(TimeSpan.Zero, default).ConfigureAwait(false)).Committed, Is.EqualTo(new[] { boughtGid }));
        }

        Assert.That((await store.FindAsync(Login).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(70));

        // Stopped before its local commit: no receipt. PostgreSQL needs a moment to notice that the season is gone.
        var brokenGid = await PrepareLeftoverAsync(store, "s9", Guid.NewGuid(), -20).ConfigureAwait(false);
        var report = await recovery.ResolveAsync(TimeSpan.Zero, default).ConfigureAwait(false);
        for (var i = 0; i < 50 && report.Skipped.Count > 0; i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
            report = await recovery.ResolveAsync(TimeSpan.Zero, default).ConfigureAwait(false);
        }

        Assert.That(report.RolledBack, Is.EqualTo(new[] { brokenGid }));
        Assert.That((await store.AddCoinsAsync(Login, new CoinBalances(5, 0, 0)).ConfigureAwait(false))!.Value.WCoinC, Is.EqualTo(75), "the account is free again");

        // A season whose database can't be read: nothing is guessed.
        var unreadableGid = await PrepareLeftoverAsync(store, "norealm", Guid.NewGuid(), -5).ConfigureAwait(false);
        try
        {
            Assert.That((await recovery.ResolveAsync(TimeSpan.Zero, default).ConfigureAwait(false)).KeptPending, Is.EqualTo(new[] { unreadableGid }));
            Assert.That(await store.ListPreparedTransactionsAsync("norealm").ConfigureAwait(false), Does.Contain(unreadableGid));
        }
        finally
        {
            await store.RollbackPreparedAsync(unreadableGid).ConfigureAwait(false);
        }
    }

    private static async Task<string> PrepareLeftoverAsync(PostgresSharedAccountStore store, string realm, Guid operation, int coins)
    {
        var gid = SharedCoinGid.Build(realm, operation);
        await (await store.BeginPreparedCoinChangeAsync(Login, new CoinBalances(coins, 0, 0), gid, SharedCoinGid.OperationLockKey(gid)).ConfigureAwait(false))!.DisposeAsync().ConfigureAwait(false);
        return gid;
    }

    private static async Task InsertReceiptAsync(NpgsqlConnection season, NpgsqlTransaction? transaction, Guid operation)
    {
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO data."AssetOperation" ("Id", "AccountId", "Kind", "PayloadHash", "PendingCount", "Source", "CreatedAt")
            SELECT @id, "Id", 'shared-coin-spend', 'h', 0, 'game', now() FROM data."Account" WHERE "LoginName" = @login
            """,
            season,
            transaction);
        insert.Parameters.AddWithValue("id", operation);
        insert.Parameters.AddWithValue("login", Login);
        Assert.That(await insert.ExecuteNonQueryAsync().ConfigureAwait(false), Is.EqualTo(1));
    }

    private async Task ResetAccountsAsync(int coins, string login = Login)
    {
        await using (var conn = new NpgsqlConnection(this._canonicalConn))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                DELETE FROM data."Account" WHERE "LoginName" = @login;
                INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "IsTemplate", "IsBot", "IsNetworkObservationActive", "VaultPassword", "WCoinC", "WCoinP", "GoblinPoints")
                VALUES (@id, @login, 'x', '', '', now(), 0, 0, false, false, false, false, '', @coins, 0, 0);
                """;
            cmd.Parameters.AddWithValue("id", GuidV7.NewGuid());
            cmd.Parameters.AddWithValue("login", login);
            cmd.Parameters.AddWithValue("coins", coins);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        using var local = this._localProvider.CreateNewPlayerContext(this._localConfig);
        if (await local.GetAccountByLoginNameAsync(login).ConfigureAwait(false) is { } old)
        {
            await local.DeleteAsync(old).ConfigureAwait(false);
            await local.SaveChangesAsync().ConfigureAwait(false);
        }

        var acc = local.CreateNew<Account>();
        acc.LoginName = login;
        acc.PasswordHash = "x";
        acc.Vault = local.CreateNew<ItemStorage>();
        acc.WCoinC = coins;
        await local.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>The canonical store of a season server that dies right after its local commit (COMMIT PREPARED never runs).</summary>
    private sealed class CommitDiesStore(PostgresSharedAccountStore inner) : ICoordinatedSharedCoinStore
    {
        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default) => inner.FindAsync(loginName, cancellationToken);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default) => inner.AddCoinsAsync(loginName, change, cancellationToken);

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default)
            => inner.BeginPreparedCoinChangeAsync(loginName, change, gid, operationLockKey, cancellationToken);

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default) => throw new IOException("the process died before COMMIT PREPARED");

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default) => inner.RollbackPreparedAsync(gid, cancellationToken);

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default) => inner.ListPreparedTransactionsAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default) => inner.TryAcquireRecoveryLockAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default) => inner.TryLockOperationAsync(operationLockKey, cancellationToken);
    }
}
