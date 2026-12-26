// <copyright file="SharedSettingsTwoSeasonsPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// The settings of the Shared Host with the databases of two seasons and the shared one, all three in PostgreSQL.
/// Needs <c>HNMO_TEST_POSTGRES</c> (a connection string of a user which may create databases).
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class SharedSettingsTwoSeasonsPostgresTests
{
    /// <summary>The games ask every 15 seconds; the rest is for a slow computer.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(20);

    private readonly string _prefix = $"sst_{Guid.NewGuid():N}"[..12];

    private string _server = string.Empty;

    private bool _isCreated;

    /// <summary>Creates the three databases, two of them with the start data of a season.</summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabasesAsync()
    {
        var connection = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connection) || connection.Trim() == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run these tests.");
        }

        this._server = connection!;
        this._isCreated = true;
        foreach (var name in new[] { "shared", "s6", "classic" })
        {
            await ExecuteAsync(this.Connection(null), $"CREATE DATABASE \"{this._prefix}_{name}\"").ConfigureAwait(false);
        }

        await PostgresBootstrap.EnsureSharedSchemaAsync(this.Connection("shared")).ConfigureAwait(false);
        await this.CreateSeasonAsync("s6", provider => new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance)).ConfigureAwait(false);
        await this.CreateSeasonAsync("classic", provider => new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, NullLoggerFactory.Instance)).ConfigureAwait(false);
    }

    /// <summary>Drops the three databases.</summary>
    /// <returns>The task.</returns>
    [OneTimeTearDown]
    public async Task DropDatabasesAsync()
    {
        if (!this._isCreated)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        foreach (var name in new[] { "shared", "s6", "classic" })
        {
            await ExecuteAsync(this.Connection(null), $"DROP DATABASE IF EXISTS \"{this._prefix}_{name}\" WITH (FORCE)").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A setting which is saved on the Shared Host reaches the season which runs, then the one which starts later, and the
    /// next one reaches both. The other plug-ins and the rows of both seasons stay as they are.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavedSettingReachesBothSeasonsAsync()
    {
        var store = new PostgresSharedPlugInSettingsStore(this.Connection("shared"));
        using var registered = SharedPlugInSettingsRegistry.UseTemporarily(store);
        var rowsBefore = (await this.RowsAsync("s6").ConfigureAwait(false), await this.RowsAsync("classic").ConfigureAwait(false));
        using var six = await this.LoadSeasonAsync("s6").ConfigureAwait(false);
        using var classic = await this.LoadSeasonAsync("classic").ConfigureAwait(false);
        var (sixOthers, classicOthers) = (Others(six.PlugIns), Others(classic.PlugIns));
        Assert.That(classicOthers, Is.Not.EquivalentTo(sixOthers), "Classic has features which are switched off");
        var seasonSettings = Vip(classic.PlugIns);

        await six.Follower.StartAsync(CancellationToken.None).ConfigureAwait(false);
        await SaveAsync(store, "first").ConfigureAwait(false);
        Assert.That(await WaitForAsync(six.PlugIns, "first").ConfigureAwait(false), Is.LessThan(Longest));
        Assert.That(Vip(classic.PlugIns), Is.EqualTo(seasonSettings), "it doesn't run yet");

        await classic.Follower.StartAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(await WaitForAsync(classic.PlugIns, "first").ConfigureAwait(false), Is.LessThan(Longest));

        await SaveAsync(store, "second").ConfigureAwait(false);
        var times = await Task.WhenAll(WaitForAsync(six.PlugIns, "second"), WaitForAsync(classic.PlugIns, "second")).ConfigureAwait(false);
        Assert.That(times, Is.All.LessThan(Longest));

        await six.Follower.StopAsync(CancellationToken.None).ConfigureAwait(false);
        await classic.Follower.StopAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(Others(six.PlugIns), Is.EquivalentTo(sixOthers));
        Assert.That(Others(classic.PlugIns), Is.EquivalentTo(classicOthers));
        Assert.That((await this.RowsAsync("s6").ConfigureAwait(false), await this.RowsAsync("classic").ConfigureAwait(false)), Is.EqualTo(rowsBefore));
    }

    private static Task SaveAsync(ISharedPlugInSettingsStore store, string marker)
        => store.UpsertAsync(new SharedPlugInSettingRecord(typeof(VipPlugIn).GUID, true, $"{{\"Marker\":\"{marker}\"}}", DateTime.UtcNow));

    private static string? Vip(PlugInManager plugIns) => plugIns.GetConfiguration(typeof(VipPlugIn).GUID)?.CustomConfiguration;

    private static async Task<TimeSpan> WaitForAsync(PlugInManager plugIns, string marker)
    {
        var watch = Stopwatch.StartNew();
        while (Vip(plugIns)?.Contains(marker, StringComparison.Ordinal) != true && watch.Elapsed < Longest)
        {
            await Task.Delay(50).ConfigureAwait(false);
        }

        return watch.Elapsed;
    }

    private static string?[] Others(PlugInManager plugIns)
        => plugIns.KnownPlugInTypes.Where(type => type != typeof(VipPlugIn) && plugIns.IsPlugInActive(type)).Select(type => type.FullName).ToArray();

    private static Task ExecuteAsync(string connectionString, string sql) => ScalarAsync(connectionString, sql);

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private string Connection(string? name)
        => new NpgsqlConnectionStringBuilder(this._server) { Database = name is null ? "postgres" : $"{this._prefix}_{name}", CommandTimeout = 120, Pooling = name is not null }.ConnectionString;

    private async Task CreateSeasonAsync(string name, Func<IPersistenceContextProvider, IDataInitializationPlugIn> getInitialization)
    {
        using var connection = ConnectionConfigurator.UseTemporarily(new OneDatabase(this.Connection(name)));
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await getInitialization(provider).CreateInitialDataAsync(1, false).ConfigureAwait(false);
    }

    /// <summary>The plug-ins of the program of a season, with the rows of its database.</summary>
    private async Task<Season> LoadSeasonAsync(string name)
    {
        using var connection = ConnectionConfigurator.UseTemporarily(new OneDatabase(this.Connection(name)));
        using var context = new PersistenceContextProvider(NullLoggerFactory.Instance, null).CreateNewContext();
        var rows = (await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).ToList();
        Assert.That(rows, Is.Not.Empty);
        var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        plugIns.DiscoverAndRegisterPlugIns(typeof(VipPlugIn).Assembly);
        plugIns.ReadConfigurations(rows);
        return new Season(plugIns, new SharedSettingsFollower(plugIns, NullLogger<SharedSettingsFollower>.Instance));
    }

    private async Task<string> RowsAsync(string name)
        => (string)(await ScalarAsync(this.Connection(name), "SELECT md5(string_agg(p::text, '|' ORDER BY p.\"Id\")) FROM config.\"PlugInConfiguration\" p").ConfigureAwait(false))!;

    private sealed record Season(PlugInManager PlugIns, SharedSettingsFollower Follower) : IDisposable
    {
        public void Dispose() => this.Follower.Dispose();
    }

    private sealed class OneDatabase(string connectionString) : IDatabaseConnectionSettingProvider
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
