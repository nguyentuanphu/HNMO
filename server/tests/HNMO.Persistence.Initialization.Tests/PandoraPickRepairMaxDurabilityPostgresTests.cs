// <copyright file="PandoraPickRepairMaxDurabilityPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Real-PostgreSQL verification for <see cref="PandoraPickRepairMaxDurabilityUpdatePlugInBase"/>:
/// seeds an existing PostgreSQL database with saved <c>MiningRepairMaxDurability = 120</c>, runs the update through
/// <see cref="DataUpdateService"/>, and reads back from a brand-new <see cref="PersistenceContextProvider"/> and SQL query
/// to confirm <c>255</c> is persisted while custom host-chosen values stay unchanged.
/// </summary>
/// <param name="isClassic">Whether to test Classic 0.97d; otherwise Season 6 / Season 9 / Arena.</param>
[TestFixture(false)]
[TestFixture(true)]
[NonParallelizable]
internal sealed class PandoraPickRepairMaxDurabilityPostgresTests(bool isClassic)
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string TestPassword = "hnmo-pandora-test";

    private string? _tempPgFolder;
    private string? _pgBin;
    private string? _baseConnectionString;

    /// <summary>Connects to <c>HNMO_TEST_POSTGRES</c> or launches an ephemeral cluster from <c>HNMO_TEST_POSTGRES_BIN</c>.</summary>
    [OneTimeSetUp]
    public void EnsurePostgresAvailable()
    {
        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        var configuredConn = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (!string.IsNullOrWhiteSpace(configuredConn))
        {
            this._baseConnectionString = configuredConn;
            return;
        }

        var bin = Environment.GetEnvironmentVariable(PostgresBinEnv);
        if (string.IsNullOrWhiteSpace(bin)
            || !File.Exists(Path.Combine(bin, OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl")))
        {
            Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run PostgreSQL update read-back tests.");
            return;
        }

        this._pgBin = bin;
        this._tempPgFolder = Path.Combine(Path.GetTempPath(), $"hnmo-pandora-pg-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(this._tempPgFolder, "data");
        Directory.CreateDirectory(this._tempPgFolder);

        var pwFile = Path.Combine(this._tempPgFolder, "pw.txt");
        File.WriteAllText(pwFile, TestPassword);
        RunPgTool(bin, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C");

        var port = AllocateFreePort();
        var logFile = Path.Combine(this._tempPgFolder, "postgres.log");
        var socketSetting = OperatingSystem.IsWindows() ? string.Empty : $" -c unix_socket_directories='{this._tempPgFolder}'";
        RunPgTool(bin, "pg_ctl", "start", "-D", dataDir, "-l", logFile, "-o", $"-p {port} -c listen_addresses=127.0.0.1{socketSetting}", "-w", "-t", "60");

        this._baseConnectionString = $"Host=127.0.0.1;Port={port};Username=postgres;Password={TestPassword};Database=postgres;Command Timeout=120;";
    }

    /// <summary>Stops any temporary PostgreSQL cluster created for the test run.</summary>
    [OneTimeTearDown]
    public void StopTempPostgres()
    {
        NpgsqlConnection.ClearAllPools();
        if (this._tempPgFolder is not null && this._pgBin is not null)
        {
            var dataDir = Path.Combine(this._tempPgFolder, "data");
            if (File.Exists(Path.Combine(dataDir, "postmaster.pid")))
            {
                RunPgTool(this._pgBin, "pg_ctl", "stop", "-D", dataDir, "-m", "fast", "-w", "-t", "30");
            }

            try
            {
                Directory.Delete(this._tempPgFolder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Verifies that running <see cref="DataUpdateService"/> against PostgreSQL raises a saved <c>120</c> to <c>255</c>
    /// and leaves a host-customized <c>180</c> unchanged, verified by reading back from a fresh provider and SQL query.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Saved120IsRaisedTo255AndCustom180StaysUntouchedInPostgreSqlAsync()
    {
        using var db = this.CreateIsolatedDatabase();
        var setupProvider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await setupProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        DataInitializationBase init = isClassic
            ? new Version097d.DataInitialization(setupProvider, NullLoggerFactory.Instance)
            : new VersionSeasonSix.DataInitialization(setupProvider, NullLoggerFactory.Instance);
        await init.CreateInitialDataAsync(1, false).ConfigureAwait(false);

        UpdatePlugInBase update = isClassic
            ? new PandoraPickRepairMaxDurabilityUpdatePlugIn097d()
            : new PandoraPickRepairMaxDurabilityUpdatePlugInSeason6();

        // 1. Seed existing server state with old default 120 + host settings, and remove update marker so update is pending.
        await WriteS6EventsConfigurationAsync(db.ConnectionString, update.Key, maxDurability: 120, chanceDenominator: 420_000).ConfigureAwait(false);

        var beforeRead = await ReadBackFromFreshProviderAsync().ConfigureAwait(false);
        Assert.That(beforeRead.MiningRepairMaxDurability, Is.EqualTo(120));

        // 2. Apply update through DataUpdateService on a fresh provider (as server startup does).
        var updateProvider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        var updateService = new DataUpdateService(updateProvider, new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        await updateService.ApplyUpdatesAsync([update], new Progress<(Guid, bool)>()).ConfigureAwait(false);
        Assert.That(updateService.BlockedUpdates, Is.Empty);

        // 3. Read back from PostgreSQL through a brand-new PersistenceContextProvider AND raw SQL.
        var afterUpgrade = await ReadBackFromFreshProviderAsync().ConfigureAwait(false);
        var rawJsonAfterUpgrade = await QuerySavedJsonAsync(db.ConnectionString).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(afterUpgrade.MiningRepairMaxDurability, Is.EqualTo(255));
            Assert.That(afterUpgrade.Enabled, Is.True);
            Assert.That(afterUpgrade.MiningEnabled, Is.True);
            Assert.That(afterUpgrade.MiningChanceDenominator, Is.EqualTo(420_000));
            Assert.That(JsonNode.Parse(rawJsonAfterUpgrade!)![nameof(S6EventsConfiguration.MiningRepairMaxDurability)]!.GetValue<int>(), Is.EqualTo(255));
        });

        // 4. Now simulate a host who chose a custom cap (180) and re-run the update: PostgreSQL keeps 180.
        await WriteS6EventsConfigurationAsync(db.ConnectionString, update.Key, maxDurability: 180, chanceDenominator: 420_000).ConfigureAwait(false);

        var customUpdateProvider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        var customUpdateService = new DataUpdateService(customUpdateProvider, new PlugInManager(null, NullLoggerFactory.Instance, null, null));
        await customUpdateService.ApplyUpdatesAsync([update], new Progress<(Guid, bool)>()).ConfigureAwait(false);
        Assert.That(customUpdateService.BlockedUpdates, Is.Empty);

        var afterCustomRun = await ReadBackFromFreshProviderAsync().ConfigureAwait(false);
        var rawJsonAfterCustom = await QuerySavedJsonAsync(db.ConnectionString).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(afterCustomRun.MiningRepairMaxDurability, Is.EqualTo(180));
            Assert.That(JsonNode.Parse(rawJsonAfterCustom!)![nameof(S6EventsConfiguration.MiningRepairMaxDurability)]!.GetValue<int>(), Is.EqualTo(180));
        });

        static async Task WriteS6EventsConfigurationAsync(string connectionString, Guid updateKey, int maxDurability, int chanceDenominator)
        {
            var writeProvider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            var source = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, writeProvider);
            var handler = new ByDataSourceReferenceHandler(source);
            using (var context = writeProvider.CreateNewContext())
            {
                var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
                var plugIn = config.PlugInConfigurations.Single(c => c.TypeId == typeof(S6EventsPlugIn).GUID);
                plugIn.SetConfiguration(
                    new S6EventsConfiguration
                    {
                        Enabled = true,
                        MiningEnabled = true,
                        MiningChanceDenominator = chanceDenominator,
                        MiningRepairMaxDurability = maxDurability,
                    },
                    handler);
                await context.SaveChangesAsync().ConfigureAwait(false);
            }

            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM config.\"ConfigurationUpdate\" WHERE \"Key\" = @key;";
            cmd.Parameters.AddWithValue("key", updateKey);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        static async Task<S6EventsConfiguration> ReadBackFromFreshProviderAsync()
        {
            var readProvider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
            var readSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, readProvider);
            var readHandler = new ByDataSourceReferenceHandler(readSource);
            using var context = readProvider.CreateNewContext();
            var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            var plugIn = config.PlugInConfigurations.Single(c => c.TypeId == typeof(S6EventsPlugIn).GUID);
            return plugIn.GetConfiguration<S6EventsConfiguration>(readHandler)!;
        }

        static async Task<string?> QuerySavedJsonAsync(string connectionString)
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT \"CustomConfiguration\" FROM config.\"PlugInConfiguration\" WHERE \"TypeId\" = @typeId LIMIT 1;";
            cmd.Parameters.AddWithValue("typeId", typeof(S6EventsPlugIn).GUID);
            return (string?)await cmd.ExecuteScalarAsync().ConfigureAwait(false);
        }
    }

    private IsolatedDatabaseScope CreateIsolatedDatabase()
    {
        var server = new NpgsqlConnectionStringBuilder(this._baseConnectionString!);
        var dbName = $"hnmo_p255_{Guid.NewGuid():N}"[..24];
        var dbConn = new NpgsqlConnectionStringBuilder(server.ConnectionString) { Database = dbName }.ConnectionString;
        var provider = ConnectionConfigurator.UseTemporarily(new SingleDatabaseProvider(dbConn));
        PostgresBootstrap.ResetCacheForTests();
        return new IsolatedDatabaseScope(this._baseConnectionString!, dbName, dbConn, provider);
    }

    private static int AllocateFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void RunPgTool(string bin, string tool, params string[] arguments)
    {
        var exe = Path.Combine(bin, OperatingSystem.IsWindows() ? tool + ".exe" : tool);
        using var process = Process.Start(new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        })!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            Assert.Fail($"{tool} failed ({process.ExitCode}): {stderr.Result}{stdout.Result}");
        }
    }

    private sealed class SingleDatabaseProvider(string connectionString) : IDatabaseConnectionSettingProvider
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

    private sealed class IsolatedDatabaseScope(string baseConnectionString, string dbName, string connectionString, IDisposable configScope) : IDisposable
    {
        public string ConnectionString { get; } = connectionString;

        public void Dispose()
        {
            try
            {
                configScope.Dispose();
                NpgsqlConnection.ClearAllPools();
                using var conn = new NpgsqlConnection(baseConnectionString);
                conn.Open();
                using var terminate = conn.CreateCommand();
                terminate.CommandText = "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @db AND pid <> pg_backend_pid();";
                terminate.Parameters.AddWithValue("db", dbName);
                terminate.ExecuteNonQuery();

                using var drop = conn.CreateCommand();
                drop.CommandText = $"DROP DATABASE IF EXISTS \"{dbName}\";";
                drop.ExecuteNonQuery();
            }
            catch
            {
            }
        }
    }
}
