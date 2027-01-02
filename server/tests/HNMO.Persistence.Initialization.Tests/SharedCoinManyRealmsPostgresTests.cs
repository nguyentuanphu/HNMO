// <copyright file="SharedCoinManyRealmsPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Seven realms, each with a database and pools of its own, change the coins of the same accounts at the same time, with
/// the production store (<see cref="PostgresSharedAccountStore"/>) and coordinator (<see cref="SharedCoinCoordinator"/>).
/// <para>
/// The balances are checked against the databases alone (<see cref="FindProblemsAsync"/>): the start balance, plus the
/// receipts which the realms saved, plus the grants which are marked as paid.
/// </para>
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server which allows prepared
/// transactions (64, as the launcher sets it), with a superuser. The databases have unique names and are dropped afterwards.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class SharedCoinManyRealmsPostgresTests
{
    private const string Day = "2026-12-29";

    private static readonly string[] RealmNames = ["s6", "s9", "arena", "classic", "realm5", "realm6", "realm7"];

    private static readonly CoinBalances Start = new(1000, 500, 200);

    private static readonly DateTime Now = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _prefix = "hnmo_coins_" + Guid.NewGuid().ToString("N")[..10];
    private readonly List<Realm> _realms = [];
    private NpgsqlConnectionStringBuilder _server = null!;
    private GameConfiguration _configuration = null!;
    private CancellationTokenSource _timeout = null!;

    private string SharedDatabase => this._prefix + "_shared";

    /// <summary>Creates the shared database and the databases of the realms.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabasesAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the shared coins of many realms.");
        }

        if (!JsonConverterRegistry.Converters.OfType<HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        }

        this._server = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false };
        var needed = RealmNames.Length * DatabaseConnectionLimits.SharedDatabasePoolSize;
        Assert.That(await this.CountAsync("postgres", "SELECT current_setting('max_prepared_transactions')::int").ConfigureAwait(false), Is.GreaterThanOrEqualTo(needed), "max_prepared_transactions");

        var template = this.ConnectionString(this.SharedDatabase, null, 0);
        await PostgresBootstrap.CreateDatabaseAsync(template, CancellationToken.None).ConfigureAwait(false);
        await using (var migration = new EntityDataContext { ConnectionStringOverride = template })
        {
            await migration.Database.MigrateAsync().ConfigureAwait(false);
        }

        await PostgresBootstrap.EnsureSharedSchemaAsync(template).ConfigureAwait(false);
        var provider = new RealmContextProvider(template);
        using (var setup = provider.CreateNewContext())
        {
            var configuration = setup.CreateNew<GameConfiguration>();
            configuration.RecoveryInterval = int.MaxValue;
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        this._configuration = (GameConfiguration)await new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider).GetOwnerAsync().ConfigureAwait(false);
        NpgsqlConnection.ClearAllPools();
        foreach (var name in RealmNames)
        {
            var database = $"{this._prefix}_{name}";
            await this.ExecuteAsync("postgres", $"CREATE DATABASE \"{database}\" TEMPLATE \"{this.SharedDatabase}\"").ConfigureAwait(false);
            this._realms.Add(new Realm(
                name,
                database,
                new RealmContextProvider(this.ConnectionString(database, $"{name}-account", DatabaseConnectionLimits.AccountPoolSize)),
                new PostgresSharedAccountStore(this.ConnectionString(this.SharedDatabase, $"{name}-shared", DatabaseConnectionLimits.SharedDatabasePoolSize))));
        }
    }

    /// <summary>Drops the databases.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabasesAsync()
    {
        if (this._server is null)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await this.EndPreparedAsync().ConfigureAwait(false);
        foreach (var database in this._realms.Select(realm => realm.Database).Append(this.SharedDatabase))
        {
            await this.ExecuteAsync("postgres", $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)").ConfigureAwait(false);
        }
    }

    /// <summary>Starts each test without accounts and leftovers.</summary>
    /// <returns>A task.</returns>
    [SetUp]
    public async Task CleanAsync()
    {
        this._timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await this.EndPreparedAsync().ConfigureAwait(false);
        foreach (var database in this._realms.Select(realm => realm.Database).Append(this.SharedDatabase))
        {
            await this.ExecuteAsync(database, """TRUNCATE data."Account" CASCADE""").ConfigureAwait(false);
        }
    }

    /// <summary>Ends the time limit.</summary>
    [TearDown]
    public void EndTimeout() => this._timeout?.Dispose();

    /// <summary>
    /// All realms earn, spend and pay out grants for the same ten accounts at once. Some requests come twice, some want
    /// more than there is, and every realm runs its recovery meanwhile. Nothing is lost, doubled or left behind.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ManyRealmsEarnSpendAndGrantAtOnceAsync()
    {
        const int changesPerRealm = 60;
        var logins = Enumerable.Range(0, 10).Select(i => $"mixed{i:00}").ToArray();
        await this.AddAccountsAsync(logins).ConfigureAwait(false);
        var deadlocks = await this.CountDeadlocksAsync().ConfigureAwait(false);
        var random = new Random(20261229);
        var changes = this._realms.SelectMany(realm => Enumerable.Range(0, changesPerRealm).Select(i => new Change(
            realm,
            logins[random.Next(logins.Length)],
            Guid.NewGuid(),
            (i % 6) switch
            {
                0 => new CoinBalances(-random.Next(1, 20), -random.Next(1, 10), 0),
                1 => new CoinBalances(random.Next(1, 20), 0, -1),
                2 => new CoinBalances(0, random.Next(1, 20), random.Next(1, 5)),
                3 => new CoinBalances(-random.Next(1, 20), 0, 0),
                4 => new CoinBalances(-1_000_000, 5, 5), // more than there is: refused as a whole
                _ => default, // a grant
            },
            IsGrant: i % 6 == 5,
            Times: i % 10 == 0 ? 2 : 1))).ToList();

        // As the server does: one change of an account at a time in each realm; the realms know nothing of each other.
        var locks = changes.Select(change => (change.Realm.Name, change.Login)).Distinct().ToDictionary(key => key, _ => new SemaphoreSlim(1, 1));
        var outcomes = new ConcurrentBag<(Change Change, SharedCoinCommitOutcome Outcome)>();
        var paid = 0;

        async Task RunAsync(Change change)
        {
            var gate = locks[(change.Realm.Name, change.Login)];
            await gate.WaitAsync(this._timeout.Token).ConfigureAwait(false);
            try
            {
                if (change.IsGrant)
                {
                    await this.AddGrantAsync(change.Login, 7, $"grant:{change.Operation:N}").ConfigureAwait(false);
                    var result = await change.Realm.Store.ApplyPendingGrantsAsync(change.Login, Now, this._timeout.Token).ConfigureAwait(false);
                    Interlocked.Add(ref paid, result!.Value.AppliedCount);
                    return;
                }

                outcomes.Add((change, (await this.ChangeAsync(change.Realm, change.Login, change.Coins, change.Operation).ConfigureAwait(false)).Outcome));
            }
            finally
            {
                gate.Release();
            }
        }

        using var finished = new CancellationTokenSource();
        var recoveries = this._realms.Select(realm => Task.Run(async () =>
        {
            var count = 0;
            while (!finished.IsCancellationRequested)
            {
                var report = await this.RecoverAsync(realm).ConfigureAwait(false);
                Assert.That(report.RolledBack, Is.Empty, "no change died");
                count++;
                await Task.Delay(50).ConfigureAwait(false);
            }

            return count;
        })).ToList();
        var requests = changes.SelectMany(change => Enumerable.Repeat(change, change.IsGrant ? 1 : change.Times)).OrderBy(_ => random.Next()).ToList();
        var watch = Stopwatch.StartNew();
        try
        {
            await Task.WhenAll(requests.Select(change => Task.Run(() => RunAsync(change)))).ConfigureAwait(false);
        }
        finally
        {
            watch.Stop();
            await finished.CancelAsync().ConfigureAwait(false);
        }

        var recovered = (await Task.WhenAll(recoveries).ConfigureAwait(false)).Sum();
        TestContext.Out.WriteLine($"MEASURED {this._realms.Count} realms, {requests.Count} requests for {logins.Length} accounts in {watch.Elapsed.TotalSeconds:0.0} s, {recovered} recoveries: {string.Join(", ", outcomes.GroupBy(o => o.Outcome).Select(g => $"{g.Key} {g.Count()}"))}, grants paid {paid}");

        foreach (var (change, results) in outcomes.GroupBy(o => o.Change).Select(g => (g.Key, g.Select(o => o.Outcome).ToList())))
        {
            var expected = change.Coins.WCoinC == -1_000_000
                ? Enumerable.Repeat(SharedCoinCommitOutcome.Refused, change.Times)
                : new[] { SharedCoinCommitOutcome.Committed, SharedCoinCommitOutcome.AlreadyCommitted }.Take(change.Times);
            Assert.That(results, Is.EquivalentTo(expected), $"{change.Realm.Name}, {change.Login}, {change.Coins}");
        }

        Assert.That(paid, Is.EqualTo(changes.Count(change => change.IsGrant)), "each grant is paid once");
        Assert.That(await this.FindProblemsAsync().ConfigureAwait(false), Is.Empty);

        // And with the sums which the test itself knows, not only with the receipts.
        foreach (var login in logins)
        {
            var done = changes.Where(change => change.Login == login && change.Coins.WCoinC != -1_000_000).ToList();
            var expected = new CoinBalances(
                Start.WCoinC + done.Sum(change => change.Coins.WCoinC) + (7 * done.Count(change => change.IsGrant)),
                Start.WCoinP + done.Sum(change => change.Coins.WCoinP),
                Start.GoblinPoints + done.Sum(change => change.Coins.GoblinPoints));
            Assert.That(await this.BalanceAsync(login).ConfigureAwait(false), Is.EqualTo(expected), login);
        }

        Assert.That(await this.CountDeadlocksAsync().ConfigureAwait(false), Is.EqualTo(deadlocks), "deadlocks");
    }

    /// <summary>
    /// The same open grant is paid out by all realms, and the same daily coins are claimed by all programs, in the same
    /// moment (all wait for the same row): one pays.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARewardClaimedByAllRealmsAtOnceIsPaidOnceAsync()
    {
        await this.AddAccountsAsync(["reward", "daily"]).ConfigureAwait(false);
        await this.AddGrantAsync("reward", 50, "reward:1").ConfigureAwait(false);

        var grants = await this.AtOnceAsync("reward", realm => realm.Store.ApplyPendingGrantsAsync("reward", Now, this._timeout.Token).AsTask()).ConfigureAwait(false);
        Assert.That(grants.Select(result => result!.Value.AppliedCount), Is.EquivalentTo(new[] { 1, 0, 0, 0, 0, 0, 0 }));
        Assert.That(grants.Select(result => result!.Value.Balances.WCoinC), Is.All.EqualTo(Start.WCoinC + 50));

        var daily = await this.AtOnceAsync("daily", realm => realm.Store.EnqueueAndApplyKeyedDailyGrantAsync("daily", Day, CashShopCoinType.WCoinC, 30, Now, "VIP", null, "s9", this._timeout.Token).AsTask()).ConfigureAwait(false);
        Assert.That(daily.Count(result => result!.Value.WasInserted), Is.EqualTo(1));
        Assert.That(daily.Select(result => result!.Value.IsReferenceApplied), Is.All.True);
        Assert.That((await this.BalanceAsync("daily").ConfigureAwait(false)).WCoinC, Is.EqualTo(Start.WCoinC + 30));
        Assert.That(await this.FindProblemsAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The daily coins belong to a realm: each realm pays its own once a day, also when all are claimed at once and twice.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EachRealmPaysItsOwnDailyCoinsOnceAsync()
    {
        await this.AddAccountsAsync(["daily"]).ConfigureAwait(false);
        for (var round = 0; round < 2; round++)
        {
            var results = await this.AtOnceAsync("daily", realm => realm.Store.EnqueueAndApplyKeyedDailyGrantAsync("daily", Day, CashShopCoinType.WCoinC, 10, Now, "VIP", null, realm.Name, this._timeout.Token).AsTask()).ConfigureAwait(false);
            Assert.That(results.Select(result => result!.Value.WasInserted), Is.All.EqualTo(round == 0));
        }

        Assert.That((await this.BalanceAsync("daily").ConfigureAwait(false)).WCoinC, Is.EqualTo(Start.WCoinC + (10 * RealmNames.Length)));
        Assert.That(await this.FindProblemsAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>All realms want to spend the same coins in the same moment: only as many as the balance covers can.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheSameCoinsCannotBeSpentInSeveralRealmsAsync()
    {
        await this.AddAccountsAsync(["spender"]).ConfigureAwait(false);

        var results = await this.AtOnceAsync("spender", realm => this.ChangeAsync(realm, "spender", new CoinBalances(-300, 0, 0), Guid.NewGuid())).ConfigureAwait(false);

        Assert.That(results.Count(result => result.Outcome == SharedCoinCommitOutcome.Committed), Is.EqualTo(3));
        Assert.That(results.Count(result => result.Outcome == SharedCoinCommitOutcome.Refused), Is.EqualTo(4));
        Assert.That((await this.BalanceAsync("spender").ConfigureAwait(false)).WCoinC, Is.EqualTo(100));
        Assert.That(await this.FindProblemsAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// Every realm breaks off in the middle of a change: before its own save, after it, or with its database connection
    /// cut. Meanwhile no other realm gets at those coins. Then all realms recover at once, each its own change only:
    /// what a realm had saved is paid, everything else is given back, and the accounts are free again.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AllRealmsBreakOffInAChangeAndRecoverAtOnceAsync()
    {
        var logins = this._realms.Select((_, i) => $"broken{i}").ToArray();
        await this.AddAccountsAsync(logins).ConfigureAwait(false);
        await Task.WhenAll(this._realms.Select((realm, i) => Task.Run(() => this.BreakOffAsync(realm, logins[i], i % 3)))).ConfigureAwait(false);
        Assert.That(await this.CountPreparedAsync().ConfigureAwait(false), Is.EqualTo(this._realms.Count));
        Assert.That(await this.FindProblemsAsync().ConfigureAwait(false), Has.Some.Contains("prepared"), "the check sees the open changes");

        // Another realm waits for the row only for a while and changes nothing.
        await Task.WhenAll(this._realms.Select((_, i) => Task.Run(() =>
        {
            var other = this._realms[(i + 1) % this._realms.Count];
            var error = Assert.CatchAsync<PostgresException>(async () => await this.ChangeAsync(other, logins[i], new CoinBalances(-1, 0, 0), Guid.NewGuid()).ConfigureAwait(false));
            Assert.That(error!.SqlState, Is.EqualTo(PostgresErrorCodes.LockNotAvailable));
        }))).ConfigureAwait(false);

        // One realm alone leaves the changes of the others open.
        var first = await this.RecoverAsync(this._realms[0]).ConfigureAwait(false);
        Assert.That(first.RolledBack, Has.Count.EqualTo(1));
        Assert.That(await this.CountPreparedAsync().ConfigureAwait(false), Is.EqualTo(this._realms.Count - 1));

        var reports = await Task.WhenAll(this._realms.Skip(1).Concat(this._realms.Skip(1)).Select(realm => Task.Run(() => this.RecoverAsync(realm)))).ConfigureAwait(false);
        var saved = Enumerable.Range(0, this._realms.Count).Where(i => i % 3 == 1).ToList();
        Assert.That(reports.Sum(report => report.Committed.Count), Is.EqualTo(saved.Count));
        Assert.That(reports.Sum(report => report.RolledBack.Count), Is.EqualTo(this._realms.Count - 1 - saved.Count));
        Assert.That(reports.Sum(report => report.KeptPendingLocalUnreadable.Count), Is.Zero);
        for (var i = 0; i < logins.Length; i++)
        {
            Assert.That((await this.BalanceAsync(logins[i]).ConfigureAwait(false)).WCoinC, Is.EqualTo(saved.Contains(i) ? Start.WCoinC - 40 : Start.WCoinC), logins[i]);
            var after = await this.ChangeAsync(this._realms[(i + 1) % this._realms.Count], logins[i], new CoinBalances(-1, 0, 0), Guid.NewGuid()).ConfigureAwait(false);
            Assert.That(after.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed), "the account is free again");
        }

        Assert.That(await this.FindProblemsAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// The negative controls: the check which the other tests rely on finds a wrong balance, a grant which a careless
    /// "read, then pay" pays twice, an open prepared change and a transaction which was left open.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheCheckFindsWrongBalancesAndLeftoversAsync()
    {
        await this.AddAccountsAsync(["control"]).ConfigureAwait(false);
        Assert.That(await this.FindProblemsAsync().ConfigureAwait(false), Is.Empty);

        // A coin too many.
        await this.ExecuteAsync(this.SharedDatabase, """UPDATE data."Account" SET "WCoinC" = "WCoinC" + 1""").ConfigureAwait(false);
        Assert.That(await this.FindProblemsAsync().ConfigureAwait(false), Is.EqualTo(new[] { "control: 1001/500/200 instead of 1000/500/200" }));
        await this.ExecuteAsync(this.SharedDatabase, """UPDATE data."Account" SET "WCoinC" = "WCoinC" - 1""").ConfigureAwait(false);

        // Two claims which both look first and pay then.
        await this.AddGrantAsync("control", 50, "control:1").ConfigureAwait(false);
        var bothLooked = new Barrier(2);
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            var isOpen = await this.CountAsync(this.SharedDatabase, """SELECT count(*) FROM data."CashShopCoinGrant" WHERE "AppliedAt" IS NULL""").ConfigureAwait(false) == 1;
            Assert.That(bothLooked.SignalAndWait(TimeSpan.FromSeconds(30)), Is.True);
            if (isOpen)
            {
                await this.ExecuteAsync(this.SharedDatabase, """UPDATE data."Account" SET "WCoinC" = "WCoinC" + 50; UPDATE data."CashShopCoinGrant" SET "AppliedAt" = now();""").ConfigureAwait(false);
            }
        }))).ConfigureAwait(false);
        Assert.That(await this.FindProblemsAsync().ConfigureAwait(false), Is.EqualTo(new[] { "control: 1100/500/200 instead of 1050/500/200" }));
        await this.ExecuteAsync(this.SharedDatabase, """UPDATE data."Account" SET "WCoinC" = "WCoinC" - 50""").ConfigureAwait(false);

        // A prepared change nobody ends.
        await this.BreakOffAsync(this._realms[0], "control", 0).ConfigureAwait(false);
        Assert.That(await this.FindProblemsAsync().ConfigureAwait(false), Has.One.StartsWith("prepared: "));
        await this.EndPreparedAsync().ConfigureAwait(false);

        // A transaction which was left open.
        await using (var connection = new NpgsqlConnection(this.ConnectionString(this.SharedDatabase, "left-open", 0)))
        {
            await connection.OpenAsync().ConfigureAwait(false);
            await using var command = new NpgsqlCommand("BEGIN; SELECT pg_advisory_lock(4711);", connection);
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            Assert.That(await this.FindProblemsAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false), Is.EquivalentTo(new[] { "idle in transaction: left-open", "advisory lock: left-open" }));
        }

        Assert.That(await this.FindProblemsAsync().ConfigureAwait(false), Is.Empty);
    }

    private static string Text(CoinBalances coins) => $"{coins.WCoinC}/{coins.WCoinP}/{coins.GoblinPoints}";

    /// <summary>
    /// Runs an action of every realm for the same account, so that all of them really compete: they start while its row
    /// is locked, and it is only released when all wait for it.
    /// </summary>
    private async Task<IReadOnlyList<T>> AtOnceAsync<T>(string login, Func<Realm, Task<T>> action)
    {
        await using var connection = new NpgsqlConnection(this.ConnectionString(this.SharedDatabase, "barrier", 0));
        await connection.OpenAsync(this._timeout.Token).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(this._timeout.Token).ConfigureAwait(false);
        await using (var hold = new NpgsqlCommand("""SELECT 1 FROM data."Account" WHERE "LoginName" = @login FOR UPDATE""", connection, transaction))
        {
            hold.Parameters.AddWithValue("login", login);
            await hold.ExecuteNonQueryAsync(this._timeout.Token).ConfigureAwait(false);
        }

        var actions = this._realms.Select(realm => Task.Run(() => action(realm))).ToList();
        while (await this.CountAsync("postgres", $"SELECT count(*) FROM pg_stat_activity WHERE datname = '{this.SharedDatabase}' AND wait_event_type = 'Lock'").ConfigureAwait(false) < this._realms.Count)
        {
            Assert.That(actions.Where(a => a.IsCompleted), Is.Empty, "nothing gets past the lock");
            await Task.Delay(10, this._timeout.Token).ConfigureAwait(false);
        }

        await transaction.CommitAsync(this._timeout.Token).ConfigureAwait(false);
        return await Task.WhenAll(actions).ConfigureAwait(false);
    }

    /// <summary>Changes coins like a program of the realm does.</summary>
    private async Task<SharedCoinCommitResult> ChangeAsync(Realm realm, string login, CoinBalances coins, Guid operation, ICoordinatedSharedCoinStore? store = null, Func<Task>? beforeSave = null)
    {
        using var context = realm.Provider.CreateNewPlayerContext(this._configuration);
        var account = (await context.GetAccountByLoginNameAsync(login, this._timeout.Token).ConfigureAwait(false))!;
        return await SharedCoinCoordinator.ExecuteAsync(
            store ?? realm.Store,
            context,
            () => realm.Provider.CreateNewPlayerContext(this._configuration),
            account,
            operation,
            coins,
            "shared-coin-sync",
            "game",
            Text(coins),
            realm.Name,
            beforeLocalSave: async (_, _) => await (beforeSave?.Invoke() ?? Task.CompletedTask).ConfigureAwait(false),
            cancellationToken: this._timeout.Token).ConfigureAwait(false);
    }

    /// <summary>Starts to spend 40 coins and stops: before the realm's own save (0), after it (1), or before it with the connection cut (2).</summary>
    private async Task BreakOffAsync(Realm realm, string login, int kind)
    {
        var coins = new CoinBalances(-40, 0, 0);
        if (kind == 1)
        {
            var result = await this.ChangeAsync(realm, login, coins, Guid.NewGuid(), new StopsBeforeTheEndStore(realm.Store)).ConfigureAwait(false);
            Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.CanonicalCommitDeferred));
            return;
        }

        Assert.ThrowsAsync<IOException>(async () => await this.ChangeAsync(realm, login, coins, Guid.NewGuid(), beforeSave: async () =>
        {
            if (kind == 2)
            {
                Assert.That(await this.CountAsync("postgres", $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = '{this.SharedDatabase}' AND application_name = '{realm.Name}-shared'").ConfigureAwait(false), Is.Positive);
            }

            throw new IOException("the program stopped");
        }).ConfigureAwait(false));
    }

    private Task<SharedCoinRecoveryReport> RecoverAsync(Realm realm)
        => SharedCoinCoordinator.RecoverAsync(realm.Store, () => realm.Provider.CreateNewPlayerContext(this._configuration), realm.Name, cancellationToken: this._timeout.Token).AsTask();

    /// <summary>
    /// Compares every shared balance with what the databases say about it, and looks for what must not be left behind:
    /// prepared changes, open transactions and advisory locks.
    /// </summary>
    /// <param name="wait">How long connections may take to finish; a connection reports its end a moment after the program goes on.</param>
    /// <returns>The problems; empty if all is right.</returns>
    private async Task<IReadOnlyList<string>> FindProblemsAsync(TimeSpan? wait = null)
    {
        var problems = new List<string>();
        var expected = (await this.ReadAsync(this.SharedDatabase, """SELECT "LoginName", 0, 0, 0 FROM data."Account" """).ConfigureAwait(false)).ToDictionary(row => row.Login, _ => Start, StringComparer.Ordinal);
        void Add((string Login, CoinBalances Coins) row)
        {
            var sum = expected[row.Login];
            expected[row.Login] = new CoinBalances(sum.WCoinC + row.Coins.WCoinC, sum.WCoinP + row.Coins.WCoinP, sum.GoblinPoints + row.Coins.GoblinPoints);
        }

        foreach (var realm in this._realms)
        {
            // The account of the receipt and the login name it mentions belong together.
            (await this.ReadAsync(
                realm.Database,
                """
                SELECT a."LoginName", ("Detail"::jsonb #>> '{delta,c}')::int, ("Detail"::jsonb #>> '{delta,p}')::int, ("Detail"::jsonb #>> '{delta,g}')::int
                FROM data."AssetOperation" o JOIN data."Account" a ON a."Id" = o."AccountId" AND a."LoginName" = "Detail"::jsonb ->> 'loginName'
                """).ConfigureAwait(false)).ForEach(Add);
        }

        (await this.ReadAsync(
            this.SharedDatabase,
            """
            SELECT a."LoginName", CASE "CoinType" WHEN 0 THEN "Amount" ELSE 0 END, CASE "CoinType" WHEN 1 THEN "Amount" ELSE 0 END, CASE "CoinType" WHEN 2 THEN "Amount" ELSE 0 END
            FROM data."CashShopCoinGrant" g JOIN data."Account" a ON a."Id" = g."AccountId" WHERE g."AppliedAt" IS NOT NULL
            """).ConfigureAwait(false)).ForEach(Add);
        foreach (var (login, coins) in await this.ReadAsync(this.SharedDatabase, """SELECT "LoginName", "WCoinC", "WCoinP", "GoblinPoints" FROM data."Account" ORDER BY 1""").ConfigureAwait(false))
        {
            if (coins != expected[login])
            {
                problems.Add($"{login}: {Text(coins)} instead of {Text(expected[login])}");
            }
        }

        var watch = Stopwatch.StartNew();
        List<string> leftovers;
        do
        {
            leftovers = await this.ReadLeftoversAsync().ConfigureAwait(false);
        }
        while (leftovers.Any(leftover => !leftover.StartsWith("prepared", StringComparison.Ordinal)) && watch.Elapsed < (wait ?? TimeSpan.FromSeconds(5)));

        problems.AddRange(leftovers);
        return problems;
    }

    private async Task<List<string>> ReadLeftoversAsync()
    {
        await using var connection = new NpgsqlConnection(this._server.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT 'prepared: ' || gid FROM pg_prepared_xacts WHERE starts_with(database, @prefix)
            UNION ALL SELECT state || ': ' || application_name FROM pg_stat_activity WHERE starts_with(datname, @prefix) AND state LIKE 'idle in transaction%'
            UNION ALL SELECT 'advisory lock: ' || a.application_name FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid WHERE starts_with(a.datname, @prefix) AND l.locktype = 'advisory'
            """,
            connection);
        command.Parameters.AddWithValue("prefix", this._prefix);
        var result = new List<string>();
        await using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    private async Task<List<(string Login, CoinBalances Coins)>> ReadAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(this.ConnectionString(database, "check", 0));
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        var result = new List<(string Login, CoinBalances Coins)>();
        await using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            result.Add((reader.GetString(0), new CoinBalances(reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3))));
        }

        return result;
    }

    private async Task<CoinBalances> BalanceAsync(string login)
        => (await this._realms[^1].Store.FindAsync(login, this._timeout.Token).ConfigureAwait(false))!.Coins;

    private async Task AddAccountsAsync(IReadOnlyCollection<string> logins)
    {
        var providers = this._realms.Select(realm => realm.Provider).Append(new RealmContextProvider(this.ConnectionString(this.SharedDatabase, "setup", 2)));
        await Task.WhenAll(providers.Select(async provider =>
        {
            using var context = provider.CreateNewPlayerContext(this._configuration);
            foreach (var login in logins)
            {
                var account = context.CreateNew<Account>();
                account.LoginName = login;
                account.PasswordHash = "x";
                account.Vault = context.CreateNew<ItemStorage>();
                Start.ApplyTo(account);
            }

            Assert.That(await context.SaveChangesAsync(this._timeout.Token).ConfigureAwait(false), Is.True);
        })).ConfigureAwait(false);
    }

    private Task AddGrantAsync(string login, int amount, string reference)
        => this.ExecuteAsync(
            this.SharedDatabase,
            $"""
             INSERT INTO data."CashShopCoinGrant" ("Id", "AccountId", "Amount", "CoinType", "CreatedAt", "Reference")
             SELECT gen_random_uuid(), "Id", {amount}, 0, now(), '{reference}' FROM data."Account" WHERE "LoginName" = '{login}'
             """);

    private Task<long> CountPreparedAsync() => this.CountAsync("postgres", $"SELECT count(*) FROM pg_prepared_xacts WHERE starts_with(database, '{this._prefix}')");

    /// <summary>Counts the deadlocks which PostgreSQL has ended; connections report them at the latest when they close.</summary>
    private async Task<long> CountDeadlocksAsync()
    {
        NpgsqlConnection.ClearAllPools();
        while (await this.CountAsync("postgres", $"SELECT count(*) FROM pg_stat_activity WHERE starts_with(datname, '{this._prefix}')").ConfigureAwait(false) > 0)
        {
            await Task.Delay(20, this._timeout.Token).ConfigureAwait(false);
        }

        return await this.CountAsync("postgres", $"SELECT sum(deadlocks)::bigint FROM pg_stat_database WHERE starts_with(datname, '{this._prefix}')").ConfigureAwait(false);
    }

    private async Task EndPreparedAsync()
    {
        foreach (var leftover in (await this.ReadLeftoversAsync().ConfigureAwait(false)).Where(leftover => leftover.StartsWith("prepared: ", StringComparison.Ordinal)))
        {
            await this.ExecuteAsync(this.SharedDatabase, $"ROLLBACK PREPARED '{leftover["prepared: ".Length..]}'").ConfigureAwait(false);
        }
    }

    private string ConnectionString(string database, string? name, int poolSize)
    {
        var builder = new NpgsqlConnectionStringBuilder(this._server.ConnectionString) { Database = database, Pooling = poolSize > 0 };
        if (poolSize > 0)
        {
            builder.MaxPoolSize = poolSize;
        }

        if (name is not null)
        {
            builder.ApplicationName = name;
        }

        return ConnectionConfigurator.WithLockTimeout(DatabaseConnectionLimits.WithPoolWait(builder.ConnectionString));
    }

    private async Task ExecuteAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(this.ConnectionString(database, null, 0));
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<long> CountAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(this.ConnectionString(database, null, 0));
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync().ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    private sealed record Realm(string Name, string Database, RealmContextProvider Provider, PostgresSharedAccountStore Store);

    private sealed record Change(Realm Realm, string Login, Guid Operation, CoinBalances Coins, bool IsGrant, int Times);

    /// <summary>The store of a program which stops after its own save: the end of the shared change never runs.</summary>
    private sealed class StopsBeforeTheEndStore(PostgresSharedAccountStore inner) : ICoordinatedSharedCoinStore
    {
        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default) => inner.FindAsync(loginName, cancellationToken);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default) => inner.AddCoinsAsync(loginName, change, cancellationToken);

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default)
            => inner.BeginPreparedCoinChangeAsync(loginName, change, gid, operationLockKey, cancellationToken);

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default) => throw new IOException("the program stopped");

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default) => throw new IOException("the program stopped");

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default) => inner.ListPreparedTransactionsAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default) => inner.TryAcquireRecoveryLockAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default) => inner.TryLockOperationAsync(operationLockKey, cancellationToken);
    }

    /// <summary>The production contexts, with a fixed database instead of the process-wide setting: each realm is a program of its own.</summary>
    private sealed class RealmContextProvider(string connectionString) : IPersistenceContextProvider
    {
        private readonly CacheAwareRepositoryProvider _repositoryProvider = new(NullLoggerFactory.Instance, null);

        public IRepositoryProvider RepositoryProvider => this._repositoryProvider;

        public IContext CreateNewContext()
            => new EntityFrameworkContext(new EntityDataContext { ConnectionStringOverride = connectionString }, NullLoggerFactory.Instance, new NonCachingRepositoryProvider(NullLoggerFactory.Instance, null, null, this._repositoryProvider.ContextStack), true, null);

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => throw new NotSupportedException();

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
            => new PlayerContext(
                new AccountContext
                {
                    ConnectionStringOverride = connectionString,
                    CurrentGameConfiguration = gameConfiguration as HNMO.Persistence.EntityFramework.Model.GameConfiguration,
                },
                this._repositoryProvider,
                NullLogger<PlayerContext>.Instance);

        public IConfigurationContext CreateNewConfigurationContext() => throw new NotSupportedException();

        public IContext CreateNewTradeContext() => throw new NotSupportedException();

        public IFriendServerContext CreateNewFriendServerContext() => throw new NotSupportedException();

        public IGuildServerContext CreateNewGuildContext() => throw new NotSupportedException();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null) => throw new NotSupportedException();
    }
}
