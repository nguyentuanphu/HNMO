// <copyright file="SharedSettingsFollowerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Resets;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// The settings which are saved on the Shared Host reach the running plug-ins of every season.
/// </summary>
[TestFixture]
public class SharedSettingsFollowerTests
{
    private static readonly DateTime Saved = new(2026, 12, 26, 3, 0, 0, DateTimeKind.Utc);

    /// <summary>A plug-in runs with the settings of the Shared Host, is switched off and on with them, and the row of the season stays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavedSettingsReachTheRunningPlugInAsync()
    {
        using var season = new Season("""{"Marker":"season"}""");
        var store = new InMemorySharedPlugInSettingsStore();
        Assert.That(await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false), Is.Zero);

        await SaveAsync(store, true, """{"Marker":"shared"}""", Saved).ConfigureAwait(false);
        Assert.That(await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(season.LastConfiguration, Does.Contain("shared"));
        Assert.That(await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false), Is.Zero, "nothing is new");

        await SaveAsync(store, false, """{"Marker":"shared"}""", Saved.AddMinutes(1)).ConfigureAwait(false);
        await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false);
        Assert.That(season.IsActive, Is.False);

        await SaveAsync(store, true, """{"Marker":"again"}""", Saved.AddMinutes(2)).ConfigureAwait(false);
        await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false);
        Assert.That((season.IsActive, season.LastConfiguration), Is.EqualTo((true, """{"Marker":"again"}""")));

        Assert.That((season.Row.IsActive, season.Row.CustomConfiguration), Is.EqualTo((true, """{"Marker":"season"}""")), "the row of the season");
    }

    /// <summary>What was only taken over from the former main season, and what isn't shared, changes nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlySavedSharedSettingsCountAsync()
    {
        using var season = new Season("""{"Marker":"season"}""");
        var store = new InMemorySharedPlugInSettingsStore();
        await SaveAsync(store, false, """{"Marker":"taken over"}""", DateTime.UnixEpoch).ConfigureAwait(false);
        await store.UpsertAsync(new SharedPlugInSettingRecord(typeof(ResetFeaturePlugIn).GUID, false, "{}", Saved)).ConfigureAwait(false);

        Assert.That(await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false), Is.Zero);
        Assert.That(season.IsActive, Is.True);
        Assert.That(season.LastConfiguration, Does.Contain("season"));
    }

    /// <summary>The licence can block a plug-in for a while; after it, the plug-in has the settings of the Shared Host again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SettingsStayAfterThePlugInWasBlockedAsync()
    {
        using var season = new Season("""{"Marker":"season"}""");
        var store = new InMemorySharedPlugInSettingsStore();
        await SaveAsync(store, true, """{"Marker":"shared"}""", Saved).ConfigureAwait(false);
        await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false);

        season.PlugIns.SetRuntimePolicyGate(_ => false);
        Assert.That(season.IsActive, Is.False);
        season.PlugIns.SetRuntimePolicyGate(_ => true);
        Assert.That((season.IsActive, season.LastConfiguration), Is.EqualTo((true, """{"Marker":"shared"}""")));
    }

    /// <summary>When the season's rows are read again (the database was set up), the settings of the Shared Host come back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SettingsComeBackAfterTheRowsWereReadAgainAsync()
    {
        using var season = new Season("""{"Marker":"season"}""");
        var store = new InMemorySharedPlugInSettingsStore();
        await SaveAsync(store, true, """{"Marker":"shared"}""", Saved).ConfigureAwait(false);
        await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false);

        season.PlugIns.ReadConfigurations([season.Row]);
        Assert.That(season.LastConfiguration, Does.Contain("season"));
        await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false);
        Assert.That(season.LastConfiguration, Does.Contain("shared"));
    }

    /// <summary>Settings which can't be read are reported once, keep the previous ones, and don't keep the others away.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnusableSettingsKeepThePreviousOnesAsync()
    {
        using var season = new Season("""{"Marker":"season"}""") { ThrowFor = "broken" };
        var store = new InMemorySharedPlugInSettingsStore();
        await SaveAsync(store, true, """{"Marker":"broken"}""", Saved).ConfigureAwait(false);
        await store.UpsertAsync(new SharedPlugInSettingRecord(typeof(GiftCodesPlugIn).GUID, true, "{}", Saved)).ConfigureAwait(false);

        Assert.That(await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false), Is.EqualTo(1), "the gift codes");
        Assert.That(season.PlugIns.GetConfiguration(typeof(VipPlugIn).GUID), Is.SameAs(season.Row));
        var attempts = season.Attempts;
        await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false);
        Assert.That(season.Attempts, Is.EqualTo(attempts), "not tried again until it's saved again");

        await SaveAsync(store, true, """{"Marker":"repaired"}""", Saved.AddMinutes(1)).ConfigureAwait(false);
        await season.Follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false);
        Assert.That(season.LastConfiguration, Does.Contain("repaired"));
    }

    /// <summary>
    /// With the real rows of a season: the settings of the Shared Host only reach the shared plug-ins. What the season has
    /// switched off (Classic: the features which are newer than it) stays off, and its rows aren't changed.
    /// </summary>
    /// <param name="isClassic">Whether the season is Classic; otherwise, it has the data of Season 6.3, as Season 9 and the Arena.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task OnlySharedPlugInsOfASeasonChangeAsync(bool isClassic)
    {
        var provider = new InMemoryPersistenceContextProvider();
        IDataInitializationPlugIn initialization = isClassic
            ? new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, NullLoggerFactory.Instance)
            : new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance);
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var rows = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single().PlugInConfigurations.ToList();
        var before = rows.ToDictionary(row => row.TypeId, row => (row.IsActive, row.CustomConfiguration));

        var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        plugIns.DiscoverAndRegisterPlugIns(typeof(VipPlugIn).Assembly);
        plugIns.ReadConfigurations(rows);
        var activeBefore = plugIns.KnownPlugInTypes.Where(plugIns.IsPlugInActive).ToHashSet();
        using var follower = new SharedSettingsFollower(plugIns, NullLogger<SharedSettingsFollower>.Instance);

        // Also rows which must not be there: they don't count.
        var store = new InMemorySharedPlugInSettingsStore();
        foreach (var type in plugIns.KnownPlugInTypes)
        {
            await store.UpsertAsync(new SharedPlugInSettingRecord(type.GUID, !plugIns.IsPlugInActive(type), null, Saved)).ConfigureAwait(false);
        }

        Assert.That(await follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false), Is.EqualTo(SharedPlugInSettingsCatalog.TypeIds.Count));
        activeBefore.SymmetricExceptWith(plugIns.KnownPlugInTypes.Where(plugIns.IsPlugInActive));
        Assert.That(activeBefore.Select(type => type.GUID), Is.EquivalentTo(SharedPlugInSettingsCatalog.TypeIds));
        Assert.That(rows.Where(row => before[row.TypeId] != (row.IsActive, row.CustomConfiguration)).Select(row => row.TypeId), Is.Empty);
    }

    /// <summary>Every shared plug-in takes its own default settings from the real table, as the panel saves them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EverySharedPlugInFollowsTheTableAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL test of the shared settings.");
        }

        var name = "hnmo_shared_settings_" + Guid.NewGuid().ToString("N");
        var own = new NpgsqlConnectionStringBuilder(connectionString) { Database = name, Pooling = false }.ConnectionString;
        var server = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false }.ConnectionString;
        await ExecuteAsync(server, $"CREATE DATABASE \"{name}\"").ConfigureAwait(false);
        try
        {
            await ExecuteAsync(own, "CREATE SCHEMA hnmo; CREATE TABLE hnmo.shared_plugin_setting (type_id uuid PRIMARY KEY, is_active boolean NOT NULL, custom_configuration text NULL, updated_utc timestamptz NOT NULL);").ConfigureAwait(false);
            var store = new PostgresSharedPlugInSettingsStore(own);
            var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
            plugIns.DiscoverAndRegisterPlugIns(typeof(VipPlugIn).Assembly);
            using var follower = new SharedSettingsFollower(plugIns, NullLogger<SharedSettingsFollower>.Instance);
            var types = plugIns.KnownPlugInTypes.Where(SharedPlugInSettingsCatalog.IsShared).ToList();
            Assert.That(types, Has.Count.EqualTo(SharedPlugInSettingsCatalog.TypeIds.Count));
            foreach (var type in types)
            {
                await store.UpsertAsync(new SharedPlugInSettingRecord(type.GUID, false, type.IsAssignableTo(typeof(ISupportDefaultCustomConfiguration)) ? "{}" : null, Saved)).ConfigureAwait(false);
            }

            Assert.That(await follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false), Is.EqualTo(types.Count));
            Assert.That(types.Where(plugIns.IsPlugInActive), Is.Empty, "all were switched off there");
            Assert.That(await follower.FollowAsync(store, CancellationToken.None).ConfigureAwait(false), Is.Zero);
            Assert.That(await store.GetLastChangeAsync().ConfigureAwait(false), Is.EqualTo(Saved));
            await ExecuteAsync(own, "DELETE FROM hnmo.shared_plugin_setting;").ConfigureAwait(false);
            Assert.That(await store.GetLastChangeAsync().ConfigureAwait(false), Is.Null);
        }
        finally
        {
            await ExecuteAsync(server, $"DROP DATABASE \"{name}\" WITH (FORCE)").ConfigureAwait(false);
        }
    }

    private static Task SaveAsync(ISharedPlugInSettingsStore store, bool isActive, string settings, DateTime time)
        => store.UpsertAsync(new SharedPlugInSettingRecord(typeof(VipPlugIn).GUID, isActive, settings, time));

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <summary>The plug-ins of the program of a season, with its own row for VIP.</summary>
    private sealed class Season : IDisposable
    {
        public Season(string settings)
        {
            this.PlugIns = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
            this.PlugIns.DiscoverAndRegisterPlugIns(typeof(VipPlugIn).Assembly);
            this.PlugIns.PlugInConfigurationChanged += (_, args) =>
            {
                if (args.PlugInType != typeof(VipPlugIn))
                {
                    return;
                }

                this.Attempts++;
                if (this.ThrowFor is { } text && args.Configuration.CustomConfiguration!.Contains(text, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Not readable.");
                }

                this.LastConfiguration = args.Configuration.CustomConfiguration;
            };
            this.Row = new PlugInConfiguration { TypeId = typeof(VipPlugIn).GUID, IsActive = true, CustomConfiguration = settings };
            this.PlugIns.ReadConfigurations([this.Row]);
            this.Follower = new SharedSettingsFollower(this.PlugIns, NullLogger<SharedSettingsFollower>.Instance);
        }

        public PlugInManager PlugIns { get; }

        public PlugInConfiguration Row { get; }

        public SharedSettingsFollower Follower { get; }

        public string? ThrowFor { get; init; }

        public int Attempts { get; private set; }

        public string? LastConfiguration { get; private set; }

        public bool IsActive => this.PlugIns.IsPlugInActive(typeof(VipPlugIn));

        public void Dispose() => this.Follower.Dispose();
    }
}
