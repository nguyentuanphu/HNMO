// <copyright file="ManyRealmsConnectionLimitPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Npgsql;

/// <summary>
/// How many server programs one PostgreSQL carries when every program uses its whole pools, each with a database of its own.
/// The pools come from the production code (<see cref="ConnectionConfigurator"/>, <see cref="DatabaseConnectionLimits"/>).
/// They are made for four programs (<see cref="DatabaseConnectionLimits.ProgramsPerServer"/>): the sizes don't shrink
/// further for a fifth one, so <b>these tests also document from which number on operations are refused</b>. Whoever makes
/// the pools depend on the number of programs has to change the numbers of
/// <see cref="FullPoolsOfManyProgramsAsync"/>.
/// <para>
/// The limit of the server is played by the connection limit of a role, so the result doesn't depend on the server's
/// <c>max_connections</c>, as long as that isn't lower than the played one. On a server with exactly the played value,
/// PostgreSQL's own limit counts, too.
/// </para>
/// Set <c>HNMO_TEST_POSTGRES</c> to the connection string of a disposable PostgreSQL server, with a superuser. The
/// databases and the role have unique names and are dropped afterwards.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class ManyRealmsConnectionLimitPostgreSqlTests
{
    private const int MostPrograms = 8;

    private const string TestPassword = "<test-value-1>";

    private const string NotTried = "not tried (played limit)";

    /// <summary>The saves of one program which come at once.</summary>
    private const int SavesPerProgram = 60;

    /// <summary>How long a save holds its connection.</summary>
    private const double SaveSeconds = 0.1;

    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(90);

    private readonly string _suffix = Guid.NewGuid().ToString("N")[..12];
    private readonly Dictionary<string, string?> _environment = new(StringComparer.Ordinal);
    private NpgsqlConnectionStringBuilder _server = null!;
    private int _serverLimit;

    private string RoleName => "hnmo_many_" + this._suffix;

    /// <summary>Creates a database for each program.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabasesAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL tests of the connections of many programs.");
        }

        this._server = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false };
        this._serverLimit = Convert.ToInt32(await this.ScalarAsync("SELECT current_setting('max_connections')::int").ConfigureAwait(false), CultureInfo.InvariantCulture);
        for (var i = 0; i < MostPrograms; i++)
        {
            await this.ScalarAsync($"CREATE DATABASE \"{this.DatabaseName(i)}\"").ConfigureAwait(false);
        }
    }

    /// <summary>Drops the databases and the role.</summary>
    /// <returns>A task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabasesAsync()
    {
        if (this._server is null)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        for (var i = 0; i < MostPrograms; i++)
        {
            await this.ScalarAsync($"DROP DATABASE IF EXISTS \"{this.DatabaseName(i)}\" WITH (FORCE)").ConfigureAwait(false);
        }

        await this.ScalarAsync($"DROP ROLE IF EXISTS \"{this.RoleName}\"").ConfigureAwait(false);
    }

    /// <summary>Remembers the variables which the launcher sets for a server program.</summary>
    [SetUp]
    public void RememberEnvironment()
    {
        foreach (var name in new[] { DatabaseConnectionLimits.MaxConnectionsVariableName, DatabaseConnectionLimits.ProgramCountVariableName, HnmoHostModeParser.EnvironmentVariableName })
        {
            this._environment[name] = Environment.GetEnvironmentVariable(name);
        }
    }

    /// <summary>Restores the variables and ends the connections of the test.</summary>
    /// <returns>A task.</returns>
    [TearDown]
    public async Task ResetAsync()
    {
        foreach (var (name, value) in this._environment)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        NpgsqlConnection.ClearAllPools();
        if (this._server is not null)
        {
            await this.EndRoleAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Every program opens every connection of its pools and holds them until all others have theirs. The numbers are the
    /// sums of the shipped pools, and as many connections as don't fit are refused with <c>53300 too many clients</c>.
    /// </summary>
    /// <param name="maxConnections">The <c>max_connections</c>: what the launcher starts PostgreSQL with, or falls back to.</param>
    /// <param name="programs">The number of programs with a game world.</param>
    /// <param name="sharedHost">Whether a Shared Host runs beside them; then no program is the primary one.</param>
    /// <param name="expectedConnections">The connections of all full pools.</param>
    /// <param name="expectedRefused">How many of them PostgreSQL refuses.</param>
    /// <returns>A task.</returns>
    [TestCase(300, 4, false, 216, 0)]
    [TestCase(300, 5, false, 271, 0)]
    [TestCase(300, 6, false, 326, 29)]
    [TestCase(300, 7, false, 381, 84)]
    [TestCase(300, 8, false, 436, 139)]
    [TestCase(300, 4, true, 247, 0)]
    [TestCase(300, 5, true, 302, 5)]
    [TestCase(300, 6, true, 357, 60)]
    [TestCase(200, 4, false, 126, 0)]
    [TestCase(200, 6, false, 190, 0)]
    [TestCase(200, 7, false, 222, 25)]
    [TestCase(200, 8, false, 254, 57)]
    [TestCase(200, 6, true, 210, 13)]
    [TestCase(150, 4, false, 98, 0)]
    [TestCase(150, 6, false, 148, 1)]
    [TestCase(150, 8, false, 198, 51)]
    [TestCase(150, 6, true, 164, 17)]
    public async Task FullPoolsOfManyProgramsAsync(int maxConnections, int programs, bool sharedHost, int expectedConnections, int expectedRefused)
    {
        await this.PlayServerAsync(maxConnections, programs).ConfigureAwait(false);
        var pools = this.ShippedPools(programs, sharedHost);
        var available = maxConnections - DatabaseConnectionLimits.ReservedConnections;

        // The production sum for one program agrees with the pools which its connection strings really have.
        var calculated = (sharedHost ? DatabaseConnectionLimits.SharedHostConnectionsFor(maxConnections) : 0)
            + Enumerable.Range(0, programs).Sum(i => DatabaseConnectionLimits.ProgramConnectionsFor(!sharedHost && i == 0, programs, maxConnections));
        Assert.That(pools.Sum(pool => pool.Size), Is.EqualTo(calculated).And.EqualTo(expectedConnections));

        var result = await this.FillAsync(pools, programs, this._serverLimit == maxConnections, expectedBackup: expectedConnections <= DatabaseConnectionLimits.ProgramsBudgetFor(maxConnections)).ConfigureAwait(false);
        this.Report("full pools", maxConnections, programs, sharedHost, expectedConnections, result);

        Assert.That(result.Failed, Is.Empty, "nothing but 53300 went wrong");
        Assert.That(result.Opened + result.Refused, Is.EqualTo(expectedConnections));
        if (this._serverLimit > maxConnections)
        {
            // Each new connection counts itself before PostgreSQL compares with the limit of the role, so two which come
            // at the same moment for the last place can both be refused: a few more, never fewer.
            Assert.That(result.Refused, Is.InRange(expectedRefused, expectedRefused == 0 ? 0 : expectedRefused + 3));
            Assert.That(result.Peak, Is.EqualTo(expectedConnections - result.Refused).And.AtMost(available));
        }
        else
        {
            // PostgreSQL's own limit also counts the connections which look at the test.
            Assert.That(result.Refused, Is.InRange(expectedRefused, expectedRefused == 0 ? 0 : expectedRefused + 3));
        }
    }

    /// <summary>
    /// The control for the refusals above: with the compact pools shared out over the real number of programs (four parts of
    /// the compact size, never below two), eight programs and a Shared Host fit into the budget, and nothing is refused.
    /// The saves wait longer for a connection of the smaller pools, but far less than the pool wait.
    /// </summary>
    /// <param name="programs">The number of programs.</param>
    /// <returns>A task.</returns>
    [TestCase(6)]
    [TestCase(8)]
    public async Task PoolsSharedOutOverAllProgramsAreNotRefusedAsync(int programs)
    {
        const int maxConnections = DatabaseConnectionLimits.ServerMaxConnections;
        await this.PlayServerAsync(maxConnections, programs).ConfigureAwait(false);
        var pools = this.ShippedPools(programs, sharedHost: true)
            .Select(pool => pool.Program < 0 ? pool : pool.WithSize(Math.Max(DatabaseConnectionLimits.MinimumScaledPoolSize, pool.Size * DatabaseConnectionLimits.ProgramsPerServer / programs)))
            .ToList();
        var total = pools.Sum(pool => pool.Size);
        Assert.That(total, Is.LessThanOrEqualTo(DatabaseConnectionLimits.ProgramsBudgetFor(maxConnections)));

        var result = await this.FillAsync(pools, programs, this._serverLimit == maxConnections, expectedBackup: true).ConfigureAwait(false);
        this.Report("full pools, shared out", maxConnections, programs, true, total, result);
        Assert.That(result.Failed, Is.Empty);
        Assert.That(result.Refused, Is.Zero);
        Assert.That(result.Peak, Is.EqualTo(total));

        NpgsqlConnection.ClearAllPools();
        var saves = await this.SaveAsync(pools).ConfigureAwait(false);
        this.Report("saves, shared out", maxConnections, programs, true, saves);
        Assert.That(saves.Refused + saves.Failed.Count, Is.Zero);
        Assert.That(saves.LongestWait, Is.LessThan(TimeSpan.FromSeconds(DatabaseConnectionLimits.PoolWaitSeconds)));
    }

    /// <summary>
    /// A shutdown while the other pools are busy: every program saves its players at once through its account pool. With
    /// four or five programs every save waits for its turn and is done. With six, saves are refused.
    /// </summary>
    /// <param name="programs">The number of programs.</param>
    /// <param name="isRefused">Whether saves are refused.</param>
    /// <returns>A task.</returns>
    [TestCase(4, false)]
    [TestCase(5, false)]
    [TestCase(6, true)]
    [TestCase(8, true)]
    public async Task SavesOfAllProgramsWhileTheOtherPoolsAreBusyAsync(int programs, bool isRefused)
    {
        const int maxConnections = DatabaseConnectionLimits.ServerMaxConnections;
        await this.PlayServerAsync(maxConnections, programs).ConfigureAwait(false);
        var pools = this.ShippedPools(programs, sharedHost: false);

        var saves = await this.SaveAsync(pools).ConfigureAwait(false);
        this.Report("saves", maxConnections, programs, false, saves);

        Assert.That(saves.Failed, Is.Empty);
        Assert.That(saves.Opened + saves.Refused, Is.EqualTo(programs * SavesPerProgram));
        Assert.That(saves.Refused, isRefused ? Is.Positive : Is.Zero);
        Assert.That(saves.LongestWait, Is.LessThan(TimeSpan.FromSeconds(DatabaseConnectionLimits.PoolWaitSeconds)));
    }

    private string DatabaseName(int program) => string.Create(CultureInfo.InvariantCulture, $"hnmo_many_{this._suffix}_{program}");

    private async Task PlayServerAsync(int maxConnections, int programs)
    {
        if (this._serverLimit < maxConnections)
        {
            Assert.Ignore($"The server allows {this._serverLimit} connections, the test needs {maxConnections}.");
        }

        Environment.SetEnvironmentVariable(DatabaseConnectionLimits.MaxConnectionsVariableName, maxConnections.ToString(CultureInfo.InvariantCulture));
        Environment.SetEnvironmentVariable(DatabaseConnectionLimits.ProgramCountVariableName, programs.ToString(CultureInfo.InvariantCulture));
        await this.EndRoleAsync().ConfigureAwait(false);
        await this.ScalarAsync($"DROP ROLE IF EXISTS \"{this.RoleName}\"").ConfigureAwait(false);
        await this.ScalarAsync($"CREATE ROLE \"{this.RoleName}\" LOGIN PASSWORD '{TestPassword}' CONNECTION LIMIT {maxConnections - DatabaseConnectionLimits.ReservedConnections}").ConfigureAwait(false);
    }

    /// <summary>The pools of all programs, with the connection strings the server builds for them.</summary>
    private List<Pool> ShippedPools(int programs, bool sharedHost)
    {
        var result = new List<Pool>();
        if (sharedHost)
        {
            var mode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "shared");
            Assert.That(DatabaseConnectionLimits.IsSharedHostProgram, Is.True);
            AddProgram(-1, isSecondary: false);
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, mode);
        }

        for (var i = 0; i < programs; i++)
        {
            AddProgram(i, isSecondary: sharedHost || i > 0);
        }

        return result;

        void AddProgram(int program, bool isSecondary)
        {
            Add("main", typeof(EntityDataContext));
            Add("account", typeof(AccountContext));
            Add("config", typeof(ConfigurationContext));
            Add("friend", typeof(FriendContext));
            Add("guild", typeof(GuildContext));
            Add("shared", null);
            if (isSecondary)
            {
                Add("admin", typeof(AdminPanelContext));
            }

            void Add(string kind, Type? context)
            {
                var configured = new NpgsqlConnectionStringBuilder
                {
                    Host = this._server.Host,
                    Port = this._server.Port,
                    Username = this.RoleName,
                    Password = TestPassword,
                    Database = this.DatabaseName(kind is "shared" or "admin" ? 0 : Math.Max(0, program)),
                    ApplicationName = $"{program}-{kind}",
                }.ConnectionString;

                // This process isn't a secondary program, so the pool size of the kind is set as such a program has it.
                var effective = context is null
                    ? ConnectionConfigurator.SharedDatabaseConnectionString(configured, hostSetsPoolSize: false)
                    : ConnectionConfigurator.Effective(context, DatabaseConnectionLimits.WithPoolSize(configured, DatabaseConnectionLimits.PoolSize(ConnectionConfigurator.ShippedPoolSizeFor(context, isSecondary))));
                var builder = new NpgsqlConnectionStringBuilder(effective);
                Assert.That(builder.Timeout, Is.EqualTo(DatabaseConnectionLimits.PoolWaitSeconds));
                Assert.That(builder.Database, Does.StartWith("hnmo_many_"));
                result.Add(new Pool(program, kind, effective, builder.MaxPoolSize));
            }
        }
    }

    /// <summary>Opens every connection of all pools and holds them all; then looks at what is left for others.</summary>
    private async Task<Result> FillAsync(IReadOnlyList<Pool> pools, int programs, bool isServerLimit, bool expectedBackup)
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var result = new Result();
        await using var held = await OpenAllAsync(pools, result, timeout.Token).ConfigureAwait(false);
        result.Peak = await this.CountConnectionsAsync().ConfigureAwait(false);

        // What is left for the backup and tools.
        var more = new List<NpgsqlConnection>();
        try
        {
            while (true)
            {
                var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(pools[0].ConnectionString) { Pooling = false }.ConnectionString);
                more.Add(connection);
                await connection.OpenAsync(timeout.Token).ConfigureAwait(false);
                result.Headroom++;
            }
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.TooManyConnections)
        {
            // The end of the headroom.
        }
        finally
        {
            foreach (var connection in more)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }

        // A backup keeps one connection per database open, and one more for the lock or the running pg_dump.
        // It isn't a login of the role, so only the server's own limit can refuse it.
        await this.WaitForConnectionsAsync(result.Peak, timeout.Token).ConfigureAwait(false);
        if (isServerLimit)
        {
            result.Backup = await this.BackUpAsync(programs, timeout.Token).ConfigureAwait(false);
        }

        if (expectedBackup)
        {
            Assert.That(result.Headroom, Is.GreaterThan(programs), "room for a backup");
            Assert.That(result.Backup, isServerLimit ? Does.StartWith("done") : Is.EqualTo(NotTried));
        }

        return result;
    }

    /// <summary>All pools but the account pools are full, and each program saves its players through its account pool.</summary>
    private async Task<Result> SaveAsync(IReadOnlyList<Pool> pools)
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var others = new Result();
        await using var held = await OpenAllAsync(pools.Where(pool => pool.Kind != "account").ToList(), others, timeout.Token).ConfigureAwait(false);
        var result = new Result();
        var waits = new ConcurrentBag<TimeSpan>();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saves = pools.Where(pool => pool.Kind == "account" && pool.Program >= 0).SelectMany(pool => Enumerable.Range(0, SavesPerProgram).Select(_ => Task.Run(async () =>
        {
            await start.Task.ConfigureAwait(false);
            var watch = Stopwatch.StartNew();
            await using var connection = new NpgsqlConnection(pool.ConnectionString);
            if (!await result.TryOpenAsync(connection, timeout.Token).ConfigureAwait(false))
            {
                return;
            }

            waits.Add(watch.Elapsed);
            await using var command = new NpgsqlCommand("SELECT pg_sleep(@seconds)", connection);
            command.Parameters.AddWithValue("seconds", SaveSeconds);
            await command.ExecuteNonQueryAsync(timeout.Token).ConfigureAwait(false);
        }))).ToList();
        start.SetResult();
        await Task.WhenAll(saves).ConfigureAwait(false);
        result.Waits = waits.Order().ToList();
        return result;
    }

    private static async Task<HeldConnections> OpenAllAsync(IReadOnlyList<Pool> pools, Result result, CancellationToken cancellationToken)
    {
        var held = new HeldConnections();

        // Not hundreds of new connections in the same moment: only PostgreSQL's limit is to refuse, not a full socket queue.
        using var opening = new SemaphoreSlim(24);
        await Task.WhenAll(pools.SelectMany(pool => Enumerable.Repeat(pool.ConnectionString, pool.Size)).Select(async connectionString =>
        {
            await opening.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var connection = new NpgsqlConnection(connectionString);
                held.Connections.Add(connection);
                await result.TryOpenAsync(connection, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                opening.Release();
            }
        })).ConfigureAwait(false);
        return held;
    }

    private async Task<string> BackUpAsync(int databases, CancellationToken cancellationToken)
    {
        var holders = new List<NpgsqlConnection>();
        try
        {
            string? snapshot = null;
            for (var i = 0; i < databases; i++)
            {
                var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(this._server.ConnectionString) { Database = this.DatabaseName(i) }.ConnectionString);
                holders.Add(connection);
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                await using var command = new NpgsqlCommand("BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY", connection);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                command.CommandText = "SELECT pg_export_snapshot()";
                snapshot = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }

            if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES_BIN") is not { Length: > 0 } programs)
            {
                await using var last = new NpgsqlConnection(this._server.ConnectionString);
                await last.OpenAsync(cancellationToken).ConfigureAwait(false);
                return "done (connections only)";
            }

            var start = new ProcessStartInfo(Path.Combine(programs, "pg_dump")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            start.Environment["PGPASSWORD"] = this._server.Password;
            foreach (var argument in new[] { "-h", this._server.Host!, "-p", this._server.Port.ToString(CultureInfo.InvariantCulture), "-U", this._server.Username!, "--snapshot", snapshot!, this.DatabaseName(databases - 1) })
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errors = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0 && (await output.ConfigureAwait(false)).Contains("PostgreSQL database dump complete", StringComparison.Ordinal)
                ? "done (pg_dump)"
                : $"pg_dump failed: {errors.Trim()}";
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.TooManyConnections)
        {
            return $"refused at connection {holders.Count} of {databases + 1}";
        }
        finally
        {
            foreach (var holder in holders)
            {
                await holder.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private string Describe(string what, int maxConnections, int programs, bool sharedHost)
        => $"{what}: max_connections {maxConnections} ({(this._serverLimit == maxConnections ? "the server's own" : "played")}), {programs} programs{(sharedHost ? " + Shared Host" : string.Empty)}: ";

    private void Report(string what, int maxConnections, int programs, bool sharedHost, int wanted, Result result)
        => TestContext.Out.WriteLine(
            this.Describe(what, maxConnections, programs, sharedHost)
            + $"{wanted} wanted, budget {DatabaseConnectionLimits.ProgramsBudgetFor(maxConnections)}, peak {result.Peak}, refused {result.Refused}, headroom {result.Headroom}, backup {result.Backup}");

    private void Report(string what, int maxConnections, int programs, bool sharedHost, Result result)
        => TestContext.Out.WriteLine(
            this.Describe(what, maxConnections, programs, sharedHost)
            + $"{result.Opened} of {programs * SavesPerProgram} saves done, refused {result.Refused}, wait p95 {result.Percentile95.TotalMilliseconds:0} ms, longest {result.LongestWait.TotalMilliseconds:0} ms");

    private async Task WaitForConnectionsAsync(int connections, CancellationToken cancellationToken)
    {
        while (await this.CountConnectionsAsync().ConfigureAwait(false) > connections)
        {
            await Task.Delay(20, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<int> CountConnectionsAsync()
        => Convert.ToInt32(await this.ScalarAsync($"SELECT count(*) FROM pg_stat_activity WHERE usename = '{this.RoleName}'").ConfigureAwait(false), CultureInfo.InvariantCulture);

    /// <summary>Waits until PostgreSQL has ended the earlier connections, so that they don't count for the next test.</summary>
    private async Task EndRoleAsync()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        await this.ScalarAsync($"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE usename = '{this.RoleName}'").ConfigureAwait(false);
        await this.WaitForConnectionsAsync(0, timeout.Token).ConfigureAwait(false);
    }

    private async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(this._server.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private sealed record Pool(int Program, string Kind, string ConnectionString, int Size)
    {
        public Pool WithSize(int size) => this with
        {
            Size = size,
            ConnectionString = new NpgsqlConnectionStringBuilder(this.ConnectionString) { MaxPoolSize = size }.ConnectionString,
        };
    }

    private sealed class Result
    {
        private int _opened;
        private int _refused;

        public int Opened => this._opened;

        public int Refused => this._refused;

        public ConcurrentBag<string> Failed { get; } = [];

        public int Peak { get; set; }

        public int Headroom { get; set; }

        public string Backup { get; set; } = NotTried;

        public IReadOnlyList<TimeSpan> Waits { get; set; } = [];

        public TimeSpan LongestWait => this.Waits.LastOrDefault();

        public TimeSpan Percentile95 => this.Waits.ElementAtOrDefault(this.Waits.Count * 95 / 100);

        public async Task<bool> TryOpenAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
        {
            try
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                Interlocked.Increment(ref this._opened);
                return true;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.TooManyConnections)
            {
                Interlocked.Increment(ref this._refused);
            }
            catch (NpgsqlException ex)
            {
                this.Failed.Add(ex.Message);
            }

            return false;
        }
    }

    private sealed class HeldConnections : IAsyncDisposable
    {
        public ConcurrentBag<NpgsqlConnection> Connections { get; } = [];

        public async ValueTask DisposeAsync()
        {
            foreach (var connection in this.Connections)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
