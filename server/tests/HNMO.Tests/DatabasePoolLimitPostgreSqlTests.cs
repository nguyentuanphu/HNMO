// <copyright file="DatabasePoolLimitPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using Npgsql;

/// <summary>
/// Many database operations at once, from the three server programs of one HNMO folder (Season 6.3, Season 9, the
/// Arena), against a PostgreSQL which allows as many connections as the launcher starts it with: with the pool sizes of
/// <see cref="DatabaseConnectionLimits"/>, none is refused with <c>53300 too many clients</c>; with the earlier defaults
/// (Npgsql's pool of 100 per connection string, PostgreSQL's 100 connections) they are.
/// The limit of the server is played by the connection limit of a role made for the test (so the test doesn't depend on
/// the <c>max_connections</c> of the server it runs on): PostgreSQL refuses a connection over it with the same 53300.
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a user which may create
/// roles and databases, to run it. The role and the database have unique names and are dropped afterwards.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class DatabasePoolLimitPostgreSqlTests
{
    /// <summary>PostgreSQL's default <c>max_connections</c>, which the launcher used before.</summary>
    private const int EarlierServerConnections = 100;

    /// <summary>Npgsql's default pool size, which every connection string had before.</summary>
    private const int EarlierPoolSize = 100;

    private const string TestPassword = "pool-limit-test";

    /// <summary>How long one operation holds its connection, in ms: long enough that they all overlap.</summary>
    private const int OperationMilliseconds = 400;

    private static readonly string[] Programs = ["s6", "s9", "arena"];

    private readonly string _suffix = Guid.NewGuid().ToString("N")[..12];
    private NpgsqlConnectionStringBuilder _server = null!;

    private string RoleName => "hnmo_pool_" + this._suffix;

    private string DatabaseName => "hnmo_pool_" + this._suffix;

    /// <summary>Creates the database of the test.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the connection limits.");
        }

        this._server = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false };
        await this.ExecuteAsync($"CREATE DATABASE \"{this.DatabaseName}\"").ConfigureAwait(false);
    }

    /// <summary>Drops the role and the database.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        if (this._server is null)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await this.ExecuteAsync($"DROP DATABASE IF EXISTS \"{this.DatabaseName}\" WITH (FORCE)").ConfigureAwait(false);
        await this.ExecuteAsync($"DROP ROLE IF EXISTS \"{this.RoleName}\"").ConfigureAwait(false);
    }

    /// <summary>Starts every test with the role of that test's limit and empty pools.</summary>
    /// <returns>A task.</returns>
    [SetUp]
    public async Task ResetAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await this.ExecuteAsync($"DROP ROLE IF EXISTS \"{this.RoleName}\"").ConfigureAwait(false);
    }

    /// <summary>
    /// 470 operations at once (150 per program, plus 10 of the admin panel in each of the Season 9 and Arena programs)
    /// with the shipped pool sizes, against the shipped server limit: none is refused, and the connections open at once
    /// stay at most the sum of the pools (235), more than the earlier 100.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ManyOperationsAtOnceAreNotRefusedWithTheShippedLimitsAsync()
    {
        await this.CreateRoleAsync(DatabaseConnectionLimits.ServerMaxConnections - DatabaseConnectionLimits.ReservedConnections).ConfigureAwait(false);

        var (refused, failed, peak, done) = await this.RunAsync(shipped: true).ConfigureAwait(false);
        TestContext.Out.WriteLine($"done {done}, refused {refused.Count}, other failures {failed.Count}, most connections at once {peak}");

        Assert.Multiple(() =>
        {
            Assert.That(refused, Is.Empty, "no operation is refused with 53300");
            Assert.That(failed, Is.Empty, "no connection fails");
            Assert.That(done, Is.EqualTo(470));
            var standardPrimary = DatabaseConnectionLimits.StandardMainPoolSize
                + DatabaseConnectionLimits.StandardAccountPoolSize
                + (3 * DatabaseConnectionLimits.StandardSmallPoolSize)
                + DatabaseConnectionLimits.StandardSharedDatabasePoolSize;
            var expectedThreeProgramLimit = (standardPrimary * Programs.Length)
                + ((Programs.Length - 1) * DatabaseConnectionLimits.StandardAdminCrossDatabasePoolSize);
            Assert.That(peak, Is.LessThanOrEqualTo(expectedThreeProgramLimit));
            Assert.That(peak, Is.GreaterThan(EarlierServerConnections), "the operations really ran at once");
        });
    }

    /// <summary>
    /// The negative control: the same operations with the earlier defaults (no pool size, PostgreSQL's 100 connections)
    /// are refused with 53300.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheSameOperationsAreRefusedWithTheEarlierDefaultsAsync()
    {
        await this.CreateRoleAsync(EarlierServerConnections - DatabaseConnectionLimits.ReservedConnections).ConfigureAwait(false);

        var (refused, failed, peak, done) = await this.RunAsync(shipped: false).ConfigureAwait(false);
        TestContext.Out.WriteLine($"done {done}, refused {refused.Count}, other failures {failed.Count}, most connections at once {peak}");

        Assert.That(refused, Is.Not.Empty, "operations over the earlier limit are refused");
        Assert.That(refused.Select(e => e.SqlState).Distinct(), Is.EqualTo(new[] { PostgresErrorCodes.TooManyConnections }));
    }

    /// <summary>
    /// A shutdown saves every player at once through the account pool (20 connections): 300 saves of 1.2 seconds each
    /// take 18 seconds in turn, longer than Npgsql's default wait of 15 seconds for a pool connection. With the shipped
    /// wait (60 seconds, <see cref="DatabaseConnectionLimits.PoolWaitSeconds"/>) every save completes.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ThreeHundredSavesAtOnceAllCompleteThroughTheAccountPoolAsync()
    {
        await this.CreateRoleAsync(DatabaseConnectionLimits.ServerMaxConnections - DatabaseConnectionLimits.ReservedConnections).ConfigureAwait(false);
        var connectionString = ConnectionConfigurator.Effective(typeof(AccountContext), this.ConnectionString("s6", typeof(AccountContext), "account", shipped: false));
        Assert.That(new NpgsqlConnectionStringBuilder(connectionString).Timeout, Is.EqualTo(DatabaseConnectionLimits.PoolWaitSeconds));

        var (done, failed) = await this.SaveAllAsync(connectionString).ConfigureAwait(false);
        TestContext.Out.WriteLine($"saved {done}, failed {failed.Count}");

        Assert.That(failed, Is.Empty);
        Assert.That(done, Is.EqualTo(SavesAtOnce));
    }

    /// <summary>The negative control: the same saves with Npgsql's default wait of 15 seconds; the last ones fail.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WithNpgsqlsDefaultWaitTheLastSavesFailAsync()
    {
        await this.CreateRoleAsync(DatabaseConnectionLimits.ServerMaxConnections - DatabaseConnectionLimits.ReservedConnections).ConfigureAwait(false);
        var builder = new NpgsqlConnectionStringBuilder(ConnectionConfigurator.Effective(typeof(AccountContext), this.ConnectionString("s6", typeof(AccountContext), "account", shipped: false)));
        builder.Remove("Timeout");
        Assert.That(builder.Timeout, Is.EqualTo(15), "Npgsql's default");

        var (done, failed) = await this.SaveAllAsync(builder.ConnectionString).ConfigureAwait(false);
        TestContext.Out.WriteLine($"saved {done}, failed {failed.Count}");

        Assert.That(failed, Is.Not.Empty);
        Assert.That(failed.First().Message, Does.Contain("pool"));
    }

    /// <summary>
    /// Without the launcher's value (a host's own PostgreSQL), the server reads <c>max_connections</c> itself at its
    /// start, also while its own database doesn't exist yet (through <c>postgres</c>); when it can't (nothing listens),
    /// it keeps the pools for 300 and warns.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheServerReadsTheLimitItselfWithoutTheLaunchersValueAsync()
    {
        var before = Environment.GetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName);
        try
        {
            Environment.SetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName, null);
            DatabaseConnectionLimits.DetectedServerConnections = null;
            var shown = await this.ShowMaxConnectionsAsync().ConfigureAwait(false);
            var notYetCreated = new NpgsqlConnectionStringBuilder(this._server.ConnectionString) { Database = "hnmo_not_created_" + this._suffix };

            var read = await ConnectionConfigurator.DetectServerConnectionsAsync(notYetCreated.ConnectionString, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance).ConfigureAwait(false);

            Assert.That(read, Is.EqualTo(shown));
            Assert.That(DatabaseConnectionLimits.ServerConnections, Is.EqualTo(shown));

            DatabaseConnectionLimits.DetectedServerConnections = null;
            var logger = new CountingLogger();
            var nothingListens = new NpgsqlConnectionStringBuilder(this._server.ConnectionString) { Port = 1 };
            Assert.That(await ConnectionConfigurator.DetectServerConnectionsAsync(nothingListens.ConnectionString, logger).ConfigureAwait(false), Is.Null);
            Assert.That(DatabaseConnectionLimits.ServerConnections, Is.EqualTo(DatabaseConnectionLimits.ServerMaxConnections));
            Assert.That(logger.Warnings, Is.EqualTo(1));
        }
        finally
        {
            DatabaseConnectionLimits.DetectedServerConnections = null;
            Environment.SetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName, before);
        }
    }

    private const int SavesAtOnce = 300;

    private async Task<int> ShowMaxConnectionsAsync()
    {
        await using var connection = new NpgsqlConnection(this._server.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SHOW max_connections";
        return int.Parse(Convert.ToString(await command.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture)!, System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class CountingLogger : Microsoft.Extensions.Logging.ILogger
    {
        public int Warnings { get; private set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == Microsoft.Extensions.Logging.LogLevel.Warning)
            {
                this.Warnings++;
            }
        }
    }

    private async Task<(int Done, IReadOnlyCollection<NpgsqlException> Failed)> SaveAllAsync(string connectionString)
    {
        var failed = new ConcurrentBag<NpgsqlException>();
        var done = 0;
        var saves = Enumerable.Range(0, SavesAtOnce).Select(_ => Task.Run(async () =>
        {
            try
            {
                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync().ConfigureAwait(false);
                await using var transaction = await connection.BeginTransactionAsync().ConfigureAwait(false);
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "SELECT pg_sleep(1.2)";
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
                await transaction.CommitAsync().ConfigureAwait(false);
                Interlocked.Increment(ref done);
            }
            catch (NpgsqlException ex)
            {
                failed.Add(ex);
            }
        })).ToList();
        await Task.WhenAll(saves).ConfigureAwait(false);
        NpgsqlConnection.ClearAllPools();
        return (done, failed.ToArray());
    }

    private async Task<(IReadOnlyCollection<PostgresException> Refused, IReadOnlyCollection<NpgsqlException> Failed, int Peak, int Done)> RunAsync(bool shipped)
    {
        // Operations per pool of one program: the game data and the account pools are the busy ones.
        var work = new (Type Context, string Kind, int Operations)[]
        {
            (typeof(EntityDataContext), "main", 60),
            (typeof(AccountContext), "account", 40),
            (typeof(ConfigurationContext), "config", 10),
            (typeof(FriendContext), "friend", 10),
            (typeof(GuildContext), "guild", 10),
            (typeof(EntityDataContext), "shared", 20),
        };

        var refused = new ConcurrentBag<PostgresException>();
        var failed = new ConcurrentBag<NpgsqlException>();
        var done = 0;
        var tasks = new List<Task>();
        foreach (var program in Programs)
        {
            // Season 9 and the Arena: the admin panel's users are in the Season 6.3 database, a pool of its own.
            var programWork = program == "s6" ? work : [.. work, (typeof(HNMO.Persistence.EntityFramework.AdminAuth.AdminPanelContext), "admin", 10)];
            foreach (var (context, kind, operations) in programWork)
            {
                var connectionString = this.ConnectionString(program, context, kind, shipped);
                for (var i = 0; i < operations; i++)
                {
                    tasks.Add(Task.Run(async () =>
                    {
                        try
                        {
                            await using var connection = new NpgsqlConnection(connectionString);
                            await connection.OpenAsync().ConfigureAwait(false);
                            await using var command = connection.CreateCommand();
                            command.CommandText = FormattableString.Invariant($"SELECT pg_sleep({OperationMilliseconds / 1000.0})");
                            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
                            Interlocked.Increment(ref done);
                        }
                        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.TooManyConnections)
                        {
                            refused.Add(ex);
                        }
                        catch (NpgsqlException ex) when (ex is not PostgresException)
                        {
                            // Hundreds of connections opened in the same moment (only with the earlier defaults): the
                            // server's socket can turn some away before PostgreSQL sees them.
                            failed.Add(ex);
                        }
                    }));
                }
            }
        }

        var peak = 0;
        using var stop = new CancellationTokenSource();
        var watch = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    peak = Math.Max(peak, await this.CountConnectionsAsync().ConfigureAwait(false));
                }
                catch (NpgsqlException)
                {
                    // The count's own connection turned away in the rush of the earlier defaults: count again.
                }
                await Task.Delay(50).ConfigureAwait(false);
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        await watch.ConfigureAwait(false);
        NpgsqlConnection.ClearAllPools();
        return (refused.ToArray(), failed.ToArray(), peak, done);
    }

    /// <summary>
    /// The connection string a program uses for a pool: as built by the server (<see cref="ConnectionConfigurator.Effective"/>;
    /// the shared database's pool as <c>Program.UseSharedAccounts</c> sets it), or with the earlier defaults. The
    /// application name keeps the pools of the programs and kinds apart, as their own users and databases do.
    /// </summary>
    private string ConnectionString(string program, Type context, string kind, bool shipped)
    {
        var configured = new NpgsqlConnectionStringBuilder
        {
            Host = this._server.Host,
            Port = this._server.Port,
            Username = this.RoleName,
            Password = TestPassword,
            Database = this.DatabaseName,
            ApplicationName = $"{program}-{kind}",
            CommandTimeout = 120,
        }.ConnectionString;

        if (!shipped)
        {
            var earlier = new NpgsqlConnectionStringBuilder(configured);
            Assert.That(earlier.MaxPoolSize, Is.EqualTo(EarlierPoolSize), "Npgsql's default pool");
            return configured;
        }

        // The pool size of the program's kind (this test process is not a Season 9 or Arena program itself).
        var sized = DatabaseConnectionLimits.WithPoolSize(configured, ConnectionConfigurator.ShippedPoolSizeFor(context, program != "s6"));
        var builder = new NpgsqlConnectionStringBuilder(ConnectionConfigurator.Effective(context, sized));
        if (kind == "shared")
        {
            builder.MaxPoolSize = DatabaseConnectionLimits.SharedDatabasePoolSize;
        }

        return builder.ConnectionString;
    }

    private async Task CreateRoleAsync(int connectionLimit)
    {
        await this.ExecuteAsync($"CREATE ROLE \"{this.RoleName}\" LOGIN PASSWORD '{TestPassword}' CONNECTION LIMIT {connectionLimit}").ConfigureAwait(false);
    }

    private async Task<int> CountConnectionsAsync()
    {
        await using var connection = new NpgsqlConnection(this._server.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM pg_stat_activity WHERE usename = @role";
        command.Parameters.AddWithValue("role", this.RoleName);
        return Convert.ToInt32(await command.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(this._server.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
