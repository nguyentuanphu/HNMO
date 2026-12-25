// <copyright file="RealmWorldBuildPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Startup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// PostgreSQL tests of a first start which was interrupted, and of a Shared Host whose snapshot restore was interrupted.
/// Needs <c>HNMO_TEST_POSTGRES</c> (a connection string).
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class RealmWorldBuildPostgresTests
{
    private const string HistorySql = "CREATE TABLE public.\"__EFMigrationsHistory\" (\"MigrationId\" text);";
    private const string ConfigurationSql = "CREATE SCHEMA config; CREATE TABLE config.\"GameConfiguration\" (id int); CREATE TABLE config.\"PlugInConfiguration\" (id int); INSERT INTO config.\"GameConfiguration\" VALUES (1);";
    private const string PlugInSql = "INSERT INTO config.\"PlugInConfiguration\" VALUES (1);";
    private const string AccountSql = "CREATE SCHEMA data; CREATE TABLE data.\"Account\" (id int); INSERT INTO data.\"Account\" VALUES (1);";

    private string _baseConnectionString = string.Empty;
    private string _database = string.Empty;

    private string Connection => new NpgsqlConnectionStringBuilder(this._baseConnectionString) { Database = this._database, CommandTimeout = 120 }.ConnectionString;

    /// <summary>Reads the connection string.</summary>
    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        var connection = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connection) || connection.Trim() == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run these tests.");
        }

        this._baseConnectionString = connection!;
    }

    /// <summary>Every test has its own empty database.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._database = $"rwb_{Guid.NewGuid():N}"[..14];
        await this.ExecuteAsync($"CREATE DATABASE \"{this._database}\"", "postgres").ConfigureAwait(false);
    }

    /// <summary>Drops the database and its copies.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        if (this._database.Length == 0)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        var names = await this.ScalarAsync($"SELECT COALESCE(string_agg(datname, ','), '') FROM pg_database WHERE starts_with(datname, '{this._database}')", "postgres").ConfigureAwait(false);
        foreach (var name in ((string)names!).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            await this.ExecuteAsync($"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{name}'", "postgres").ConfigureAwait(false);
            await this.ExecuteAsync($"DROP DATABASE IF EXISTS \"{name}\"", "postgres").ConfigureAwait(false);
        }
    }

    /// <summary>The state is read from a real database.</summary>
    /// <param name="sql">The content.</param>
    /// <param name="isMarked">Whether the database is marked.</param>
    /// <param name="expected">The expected state.</param>
    /// <returns>The task.</returns>
    [TestCase("", false, RealmWorldState.Empty)]
    [TestCase("", true, RealmWorldState.Interrupted)]
    [TestCase(HistorySql, false, RealmWorldState.NotBuilt)]
    [TestCase(HistorySql + ConfigurationSql, true, RealmWorldState.Interrupted)]
    [TestCase(HistorySql + ConfigurationSql, false, RealmWorldState.Finished)]
    [TestCase(HistorySql + ConfigurationSql + PlugInSql, true, RealmWorldState.Finished)]
    [TestCase(HistorySql + ConfigurationSql + AccountSql, true, RealmWorldState.Unclear)]
    [TestCase(HistorySql + AccountSql, false, RealmWorldState.Unclear)]
    [TestCase("CREATE TABLE notes (id int);", false, RealmWorldState.Unclear)]
    public async Task TheStateIsReadAsync(string sql, bool isMarked, RealmWorldState expected)
    {
        if (sql.Length > 0)
        {
            await this.ExecuteAsync(sql).ConfigureAwait(false);
        }

        if (isMarked)
        {
            Assert.That(await RealmWorldBuild.MarkAsync(this.Connection).ConfigureAwait(false), Is.True);
        }

        Assert.That(await RealmWorldProbe.InspectAsync(this.Connection).ConfigureAwait(false), Is.EqualTo(expected));
        if (expected == RealmWorldState.Interrupted)
        {
            await RealmWorldBuild.DropInterruptedAsync(this.Connection).ConfigureAwait(false);
            Assert.That(await RealmWorldProbe.InspectAsync(this.Connection).ConfigureAwait(false), Is.EqualTo(RealmWorldState.Missing));
        }
        else
        {
            Assert.ThrowsAsync<InvalidOperationException>(() => RealmWorldBuild.DropInterruptedAsync(this.Connection));
            Assert.That(await RealmWorldProbe.InspectAsync(this.Connection).ConfigureAwait(false), Is.EqualTo(expected), "nothing is deleted");
        }
    }

    /// <summary>A database which can't be asked is an error, never an empty database.</summary>
    [Test]
    public void AnUnreadableDatabaseIsAnError()
    {
        var closed = new NpgsqlConnectionStringBuilder(this.Connection) { Host = "127.0.0.1", Port = 1, Timeout = 3 }.ConnectionString;
        Assert.That(async () => await RealmWorldProbe.InspectAsync(closed).ConfigureAwait(false), Throws.InstanceOf<NpgsqlException>());
    }

    /// <summary>Only the mark is removed, not another comment.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnotherCommentStaysAsync()
    {
        await this.ExecuteAsync($"COMMENT ON DATABASE \"{this._database}\" IS 'of the host'", "postgres").ConfigureAwait(false);
        await RealmWorldBuild.ClearMarkAsync(this.Connection).ConfigureAwait(false);
        Assert.That(await this.CommentAsync().ConfigureAwait(false), Is.EqualTo("of the host"));
    }

    /// <summary>After an interrupted first start, the next one builds the whole world, without the flag; the start after it changes nothing.</summary>
    /// <param name="versionId">The world which is built.</param>
    /// <returns>The task.</returns>
    [TestCase("season6")]
    [TestCase("0.97d")]
    public async Task AnInterruptedFirstStartIsBuiltAgainAsync(string versionId)
    {
        await this.ExecuteAsync(HistorySql + ConfigurationSql + "CREATE TABLE half_world (id int);").ConfigureAwait(false);
        await RealmWorldBuild.MarkAsync(this.Connection).ConfigureAwait(false);

        await this.PrepareAsync(HnmoHostMode.Realm, initWorld: false, versionId).ConfigureAwait(false);

        var oid = await this.OidAsync().ConfigureAwait(false);
        Assert.That(await RealmWorldProbe.InspectAsync(this.Connection).ConfigureAwait(false), Is.EqualTo(RealmWorldState.Finished));
        Assert.That(await this.CommentAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(await this.ScalarAsync("SELECT to_regclass('public.half_world') IS NULL").ConfigureAwait(false), Is.True);
        Assert.That(await this.ScalarAsync("SELECT count(*) FROM config.\"GameConfiguration\"").ConfigureAwait(false), Is.EqualTo(1L));

        // The program ended before it could remove the mark, and the launcher passes the flag: the world stays.
        await RealmWorldBuild.MarkAsync(this.Connection).ConfigureAwait(false);
        await this.PrepareAsync(HnmoHostMode.Realm, initWorld: true, versionId).ConfigureAwait(false);
        Assert.That(await this.OidAsync().ConfigureAwait(false), Is.EqualTo(oid));
        Assert.That(await this.CommentAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(await this.ScalarAsync("SELECT count(*) FROM config.\"GameConfiguration\"").ConfigureAwait(false), Is.EqualTo(1L));
    }

    /// <summary>Players are never deleted, neither with the mark nor with the flag.</summary>
    /// <param name="isMarked">Whether the database is marked.</param>
    /// <param name="initWorld">Whether the flag is passed.</param>
    /// <returns>The task.</returns>
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    public async Task PlayersAreKeptAsync(bool isMarked, bool initWorld)
    {
        await this.ExecuteAsync(HistorySql + AccountSql).ConfigureAwait(false);
        if (isMarked)
        {
            await RealmWorldBuild.MarkAsync(this.Connection).ConfigureAwait(false);
        }

        Assert.ThrowsAsync<StartupCancelledException>(() => this.PrepareAsync(HnmoHostMode.Realm, initWorld, HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization.Id));
        Assert.That(await this.ScalarAsync("SELECT count(*) FROM data.\"Account\"").ConfigureAwait(false), Is.EqualTo(1L));
    }

    /// <summary>An empty database without mark and flag is still refused.</summary>
    [Test]
    public void AnEmptyDatabaseIsRefusedWithoutTheFlag()
        => Assert.ThrowsAsync<StartupCancelledException>(() => this.PrepareAsync(HnmoHostMode.Realm, initWorld: false, HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization.Id));

    /// <summary>
    /// The power went off between the two renames of a restore: the Shared Host puts the data back before its migrations,
    /// also when an empty database has the name already.
    /// </summary>
    /// <param name="isCreatedEmpty">Whether an empty database was created meanwhile.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TheSharedHostRecoversAnInterruptedRestoreAsync(bool isCreatedEmpty)
    {
        await using (var context = new EntityDataContext { ConnectionStringOverride = this.Connection })
        {
            await context.Database.MigrateAsync().ConfigureAwait(false);
        }

        await this.ExecuteAsync("CREATE TABLE coins_of_players (id int);").ConfigureAwait(false);
        NpgsqlConnection.ClearAllPools();
        var (_, copy) = PostgresBootstrap.CreateSnapshotCopyNames(this._database);
        await this.ExecuteAsync($"ALTER DATABASE \"{this._database}\" RENAME TO \"{copy}\"", "postgres").ConfigureAwait(false);
        if (isCreatedEmpty)
        {
            await this.ExecuteAsync($"CREATE DATABASE \"{this._database}\"", "postgres").ConfigureAwait(false);
        }

        await this.PrepareAsync(HnmoHostMode.Shared, initWorld: false, HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization.Id).ConfigureAwait(false);

        Assert.That(await this.ScalarAsync("SELECT to_regclass('public.coins_of_players') IS NOT NULL").ConfigureAwait(false), Is.True);
    }

    private async Task PrepareAsync(HnmoHostMode mode, bool initWorld, string versionId)
    {
        var previousMode = Program.HostMode;
        var previousFolder = Directory.GetCurrentDirectory();
        var folder = Directory.CreateTempSubdirectory("hnmo-world-build-");
        IDisposable? log = null;
        PostgresBootstrap.ResetCacheForTests();
        using var connection = ConnectionConfigurator.UseTemporarily(new SingleDatabaseSettingProvider(this.Connection));
        try
        {
            var appSettings = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            if (File.Exists(appSettings))
            {
                File.Copy(appSettings, Path.Combine(folder.FullName, "appsettings.json"));
            }

            Directory.SetCurrentDirectory(folder.FullName);
            Program.HostMode = mode;
            using var program = new Program();
            log = typeof(Program).GetField("_logger", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(program) as IDisposable;
            var method = typeof(Program).GetMethod("PrepareRepositoryProviderAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(nameof(Program), "PrepareRepositoryProviderAsync");
            await ((Task<IMigratableDatabaseContextProvider>)method.Invoke(program, [false, initWorld, versionId, NullLoggerFactory.Instance, null])!).ConfigureAwait(false);
        }
        finally
        {
            Program.HostMode = previousMode;
            SecondaryPostgresStartupTests.ResetStaticPersistenceRegistries();
            SharedPlugInSettingsRegistry.Configure(null);
            Directory.SetCurrentDirectory(previousFolder);
            NpgsqlConnection.ClearAllPools();

            // The program keeps its log file open until it ends, and the file is in this folder.
            log?.Dispose();
            folder.Delete(recursive: true);
        }
    }

    private async Task<string> CommentAsync()
        => (string)(await this.ScalarAsync($"SELECT COALESCE(shobj_description(oid, 'pg_database'), '') FROM pg_database WHERE datname = '{this._database}'", "postgres").ConfigureAwait(false))!;

    private async Task<long> OidAsync()
        => (long)(await this.ScalarAsync($"SELECT oid::bigint FROM pg_database WHERE datname = '{this._database}'", "postgres").ConfigureAwait(false))!;

    private Task ExecuteAsync(string sql, string? database = null) => this.ScalarAsync(sql, database);

    private async Task<object?> ScalarAsync(string sql, string? database = null)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(this.Connection) { Database = database ?? this._database, Pooling = false }.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private sealed class SingleDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
