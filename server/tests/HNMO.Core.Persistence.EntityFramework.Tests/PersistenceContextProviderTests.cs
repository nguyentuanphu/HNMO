// <copyright file="PersistenceContextProviderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.AdminAuth;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Tables;
using HNMO.Persistence.Initialization.Tests;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Configuration = HNMO.DataModel.Configuration;

/// <summary>Tests creating and updating databases, and the contexts for them.</summary>
[TestFixture]
[NonParallelizable]
public class PersistenceContextProviderTests
{
    private const string HnmoTables = "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'hnmo'";
    private const string AdminTables = "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'admin'";

    private string _suffix = null!;
    private TestConnections _connections = null!;
    private PersistenceContextProvider _provider = null!;

    /// <summary>Chooses names for the database and the logins. Nothing is created yet.</summary>
    [SetUp]
    public void ChooseNames()
    {
        this._suffix = Guid.NewGuid().ToString("N")[..12];
        this._connections = new(TestDatabase.Create().ConnectionString, this._suffix);
        this._provider = new(NullLoggerFactory.Instance);
    }

    /// <summary>Deletes the databases and the logins.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task DeleteDatabasesAsync()
    {
        if (this._connections is null)
        {
            return;
        }

        foreach (var name in new[] { this._connections.SharedName + "_s9", this._connections.SharedName })
        {
            foreach (var copy in await this.GetCopyNamesAsync(name).ConfigureAwait(false))
            {
                await this.TerminateConnectionsAsync(copy).ConfigureAwait(false);
                await PostgresBootstrap.DeleteDatabaseAsync(this._connections.GetOwner(copy), CancellationToken.None).ConfigureAwait(false);
            }

            await this.TerminateConnectionsAsync(name).ConfigureAwait(false);
            await PostgresBootstrap.DeleteDatabaseAsync(this._connections.GetOwner(name), CancellationToken.None).ConfigureAwait(false);
        }

        foreach (var role in new[] { "account", "config", "guild", "friend" })
        {
            await this.ExecuteAsync("postgres", $"DROP ROLE IF EXISTS {role}_{this._suffix}").ConfigureAwait(false);
        }
    }

    /// <summary>A missing database is created with everything, and a second update changes nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DatabaseIsCreatedAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        Assert.That(await this.GetStateAsync().ConfigureAwait(false), Is.EqualTo((true, false, false, true)));
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(await this.GetStateAsync().ConfigureAwait(false), Is.EqualTo((true, true, true, true)), "Without a row, nobody has switched it off.");
        await this.ExecuteAsync(null, "INSERT INTO hnmo.item_trace_meta VALUES ('key', 'value')").ConfigureAwait(false);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(await this.GetTextAsync("SELECT value FROM hnmo.item_trace_meta").ConfigureAwait(false), Is.EqualTo("value"));
        Assert.That(await this.GetTextAsync(HnmoTables).ConfigureAwait(false), Is.EqualTo("6"));
        Assert.That(await this.GetTextAsync(AdminTables).ConfigureAwait(false), Is.EqualTo("9"));
        foreach (var name in new[] { PostgresBootstrap.AccountLoginLowerIndexName, PostgresBootstrap.CharacterNameLowerIndexName, PostgresBootstrap.GuildNameLowerIndexName })
        {
            Assert.That(await this.GetTextAsync($"SELECT indisunique FROM pg_index WHERE indexrelid::regclass::text LIKE '%{name}'").ConfigureAwait(false), Is.EqualTo("true"), name);
        }

        using (var context = this._provider.CreateNewContext())
        {
            context.CreateNew<Configuration.SystemConfiguration>().AutoUpdateSchema = true;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        Assert.That(await this._provider.ShouldDoAutoSchemaUpdateAsync().ConfigureAwait(false), Is.True);
        await this.ExecuteAsync(null, "UPDATE config.\"SystemConfiguration\" SET \"AutoUpdateSchema\" = false").ConfigureAwait(false);
        Assert.That(await this._provider.ShouldDoAutoSchemaUpdateAsync().ConfigureAwait(false), Is.False);
    }

    /// <summary>The first data can be written into a real database, and a new server finds it there.</summary>
    /// <param name="classic">Whether it's Classic.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task FirstDataIsStoredAsync(bool classic)
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var content = new TestContent();
        DataInitializationBase initialization = classic ? new ClassicForTests(this._provider, content) : new SeasonSixForTests(this._provider, content);
        await new SetupService(this._provider).CreateDatabaseAsync(() => initialization.CreateInitialDataAsync(2, true)).ConfigureAwait(false);

        using var context = new PersistenceContextProvider(NullLoggerFactory.Instance).CreateNewContext();
        var configuration = (await context.GetAsync<Configuration.GameConfiguration>().ConfigureAwait(false)).Single();
        var servers = (await context.GetAsync<Configuration.GameServerDefinition>().ConfigureAwait(false)).OrderBy(x => x.ServerID).ToList();
        var connect = (await context.GetAsync<Configuration.ConnectServerDefinition>().ConfigureAwait(false)).OrderBy(x => x.ServerId).ToList();
        var chat = (await context.GetAsync<Configuration.ChatServerDefinition>().ConfigureAwait(false)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(configuration.GetId(), Is.EqualTo(new Guid("00000001-0001-0000-0000-000000000000")));
            Assert.That(configuration.MaximumLevel, Is.EqualTo(classic ? 350 : 400));
            Assert.That(configuration.Maps.OrderBy(x => x.Number).Select(x => (x.Number, x.IsActive, x.SafezoneMap?.Number)), Is.EqualTo(new[] { (0, true, 0), (2, true, 0), (30, !classic, 0) }));
            Assert.That(configuration.Items, Has.Count.EqualTo(7));
            Assert.That(configuration.PlugInConfigurations, Has.Count.GreaterThan(100));
            Assert.That(servers.Select(x => x.GameConfiguration), Is.All.SameAs(configuration));
            Assert.That(servers.SelectMany(x => x.Endpoints).OrderBy(x => x.NetworkPort).Select(x => (x.NetworkPort, x.Client!.Season)), Is.EqualTo(new[] { (45901, classic ? 0 : 6), (45902, 106), (45903, classic ? 0 : 6), (45904, 106) }));
            Assert.That(servers.Select(x => x.ServerConfiguration!.Maps), Is.All.EquivalentTo(configuration.Maps));
            Assert.That(servers[0].ServerConfiguration!.MaximumPlayers, Is.EqualTo(1000));
            Assert.That(context.HasChanges, Is.False);
            Assert.That(connect.Select(x => (x.ClientListenerPort, x.Client!.Season)), Is.EqualTo(new[] { (44405, classic ? 0 : 6), (44406, 106) }));
            Assert.That(chat.Endpoints.Single().GetId(), Is.EqualTo(new Guid("00000009-0000-0000-0000-000000000000")));
            Assert.That(chat.Endpoints.Single().Client!.Season, Is.EqualTo(classic ? 106 : 6));
        });

        // The servers read their settings with a context which only reads. There, the clients are only mentioned, too.
        using var reading = new PersistenceContextProvider(NullLoggerFactory.Instance).CreateNewConfigurationContext();
        var clients = (await reading.GetAsync<Configuration.GameServerDefinition>().ConfigureAwait(false)).SelectMany(x => x.Endpoints).Select(x => x.Client!)
            .Concat((await reading.GetAsync<Configuration.ConnectServerDefinition>().ConfigureAwait(false)).Select(x => x.Client!))
            .Concat((await reading.GetAsync<Configuration.ChatServerDefinition>().ConfigureAwait(false)).SelectMany(x => x.Endpoints).Select(x => x.Client!)).ToList();
        Assert.That(clients.Select(x => (x.Season, x.Episode, x.Language, System.Text.Encoding.ASCII.GetString(x.Version!))).Distinct(), Is.EquivalentTo(new[] { classic ? ((byte)0, (byte)97, ClientLanguage.English, "09704") : (6, 3, ClientLanguage.English, "10404"), (106, 3, ClientLanguage.English, "20404") }));
        Assert.That(clients.Select(x => x.Serial), Is.All.EqualTo(TestContent.Serial));
        Assert.That(clients, Has.Count.EqualTo(7));
        Assert.That(await this.GetTextAsync("SELECT \"InitializationKey\" FROM config.\"ConfigurationUpdateState\"").ConfigureAwait(false), Is.EqualTo(initialization.Key));
        Assert.That(await this.GetTextAsync("SELECT count(*) FROM config.\"SystemConfiguration\" WHERE \"AutoStart\" AND \"AutoUpdateSchema\"").ConfigureAwait(false), Is.EqualTo("1"));
    }

    /// <summary>The real game of each realm is the same after it was stored and loaded again. The tables aren't in this repository.</summary>
    /// <param name="realm">The realm.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task RealGameIsStoredAsync(string realm)
    {
        if (Environment.GetEnvironmentVariable("HNMO_GAME_DATA") is not { Length: > 0 } folder)
        {
            Assert.Ignore("HNMO_GAME_DATA isn't set.");
            return;
        }

        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        var content = new TableGameContent(Read, _ => TestContent.Serial);
        DataInitializationBase initialization = realm == "classic" ? new ClassicForTests(this._provider, content) : new SeasonSixForTests(this._provider, content) { Realm = realm };
        await initialization.CreateInitialDataAsync(2, true).ConfigureAwait(false);

        IReadOnlyDictionary<string, byte[]> expected;
        IReadOnlyDictionary<string, byte[]> expectedAccounts;
        var reader = GameTableReader.Read(Read);
        using (var unsaved = this._provider.CreateNewContext())
        {
            var game = (Configuration.GameConfiguration)unsaved.CreateNewWithId(typeof(Configuration.GameConfiguration), SeedIds.Create<Configuration.GameConfiguration>(1));
            reader.AddTo(unsaved, game)();
            expected = GameTableWriter.Write(game);
            expectedAccounts = GameTableWriter.WriteAccounts(reader.ReadAccounts(x => Read(TableGameContent.AccountFolder + x)).AddAccountsTo(unsaved));
        }

        using var context = new PersistenceContextProvider(NullLoggerFactory.Instance).CreateNewContext();
        var stored = GameTableWriter.Write((await context.GetAsync<Configuration.GameConfiguration>().ConfigureAwait(false)).Single());
        Assert.That(expected.Keys.Where(x => !stored[x].AsSpan().SequenceEqual(expected[x])), Is.Empty);
        var accounts = GameTableWriter.WriteAccounts([.. await context.GetAsync<HNMO.DataModel.Entities.Account>().ConfigureAwait(false)]);
        Assert.That(expectedAccounts.Keys.Where(x => !accounts[x].AsSpan().SequenceEqual(expectedAccounts[x])), Is.Empty);

        byte[]? Read(string name) => System.IO.Path.Combine(folder, realm, name) is var path && System.IO.File.Exists(path) ? System.IO.File.ReadAllBytes(path) : null;
    }

    /// <summary>Updates are noted in the database, and the next start finds nothing to do.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdatesAreStoredAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var initialization = new SeasonSixForTests(this._provider, new TestContent());
        await new SetupService(this._provider).CreateDatabaseAsync(() => initialization.CreateInitialDataAsync(1, false)).ConfigureAwait(false);
        using var services = new ServiceCollection().BuildServiceProvider();
        var plugIns = new PlugInManager(null, NullLoggerFactory.Instance, services, null);
        plugIns.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(new AttributeUpdate());
        var service = new DataUpdateService(this._provider, plugIns);
        var updates = await service.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
        Assert.That(updates.Select(x => x.GetType()), Is.EqualTo(new[] { typeof(AttributeUpdate) }));
        await service.ApplyUpdatesAsync(updates, new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>()).ConfigureAwait(false);

        service = new(new PersistenceContextProvider(NullLoggerFactory.Instance), plugIns);
        Assert.That(await service.DetermineAvailableUpdatesAsync().ConfigureAwait(false), Is.Empty);
        Assert.That((await service.GetInstalledUpdatesAsync().ConfigureAwait(false))[typeof(AttributeUpdate).GUID].Version, Is.EqualTo(3));
        Assert.That(await this.GetTextAsync("SELECT concat(\"Name\", ' ', \"Description\", ' ', \"CreatedAt\" AT TIME ZONE 'UTC') FROM config.\"ConfigurationUpdate\" WHERE \"Version\" = 3").ConfigureAwait(false), Is.EqualTo("Attribute||vi=Thuộc tính Adds an attribute 2026-12-25 01:02:03"));
        Assert.That(await this.GetTextAsync($"SELECT concat(\"Designation\", ' ', \"MaximumValue\", ' ', \"GameConfigurationId\") FROM config.\"AttributeDefinition\" WHERE \"Id\" = '{AttributeUpdate.AttributeId}'").ConfigureAwait(false), Is.EqualTo("New 250.5 00000001-0001-0000-0000-000000000000"));
    }

    /// <summary>A configuration with a value in each column comes from the tables into the database and back without a change.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TablesOfTheGameAreStoredAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        var sample = (Configuration.GameConfiguration)SampleValues.CreateGraph(typeof(Model.GameConfiguration), [])[0];
        foreach (var buff in sample.Monsters.SelectMany(x => x.Buffs))
        {
            buff.MagicEffectDefinition = sample.MagicEffects.First();
        }

        var files = GameTableWriter.Write(sample);
        Assert.That(files.Where(x => x.Value.AsSpan().IndexOf("\"rows\": []"u8) >= 0).Select(x => x.Key), Is.Empty, "Each table has a row.");
        using (var context = this._provider.CreateNewContext())
        {
            var configuration = (Configuration.GameConfiguration)context.CreateNewWithId(typeof(Configuration.GameConfiguration), sample.GetId());
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True, "It's there before its content.");
            var content = new TableGameContent(files.GetValueOrDefault, _ => []);
            await content.AddToAsync(context, configuration, false).ConfigureAwait(false);
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
            content.ConnectSafezones(configuration);
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        using var other = new PersistenceContextProvider(NullLoggerFactory.Instance).CreateNewContext();
        var stored = GameTableWriter.Write((await other.GetAsync<Configuration.GameConfiguration>().ConfigureAwait(false)).Single());
        Assert.Multiple(() =>
        {
            foreach (var (name, file) in files)
            {
                Assert.That(System.Text.Encoding.UTF8.GetString(stored[name]), Is.EqualTo(System.Text.Encoding.UTF8.GetString(file)), name);
            }
        });
    }

    /// <summary>A database without tables exists, but isn't up to date and may be updated.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EmptyDatabaseAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await PostgresBootstrap.CreateDatabaseAsync(this._connections.GetOwner(), CancellationToken.None).ConfigureAwait(false);
        await PostgresBootstrap.CreateDatabaseAsync(this._connections.GetOwner(), CancellationToken.None).ConfigureAwait(false);
        Assert.That(await this.GetStateAsync().ConfigureAwait(false), Is.EqualTo((true, true, false, true)));
    }

    /// <summary>The missing updates of the game or of the administration are found.</summary>
    /// <param name="schema">The schema with the history.</param>
    /// <returns>The task.</returns>
    [TestCase("public")]
    [TestCase("admin")]
    public async Task BothHistoriesCountAsync(string schema)
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await this.ExecuteAsync(null, $"DELETE FROM {schema}.\"__EFMigrationsHistory\"").ConfigureAwait(false);
        Assert.That(await this._provider.IsDatabaseUpToDateAsync().ConfigureAwait(false), Is.False);
    }

    /// <summary>A database which something else has made stays as it is, also if only the shared one is unknown, or if it has another history.</summary>
    /// <param name="isShared">Whether the realm has its own database, and the shared one is unknown.</param>
    /// <param name="command">What is in the database.</param>
    /// <returns>The task.</returns>
    [TestCase(false, "CREATE SCHEMA data; CREATE TABLE data.\"Account\" (\"Id\" uuid)")]
    [TestCase(true, "CREATE TABLE something (id int)")]
    [TestCase(false, "CREATE SCHEMA admin; CREATE TABLE admin.\"AdminUser\" (id int)")]
    [TestCase(false, "CREATE TABLE something (id int); CREATE TABLE \"__EFMigrationsHistory\" (\"MigrationId\" varchar(150) PRIMARY KEY, \"ProductVersion\" varchar(32)); INSERT INTO \"__EFMigrationsHistory\" VALUES ('20200101000000_Other', '1')")]
    public async Task UnknownDatabaseAsync(bool isShared, string command)
    {
        const string Tables = "SELECT count(*) FROM pg_tables WHERE schemaname NOT IN ('pg_catalog', 'information_schema')";
        this._connections.RealmSuffix = isShared ? "_s9" : string.Empty;
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var shared = this._connections.SharedName;
        await PostgresBootstrap.CreateDatabaseAsync(this._connections.GetOwner(shared), CancellationToken.None).ConfigureAwait(false);
        await this.ExecuteAsync(shared, command).ConfigureAwait(false);
        var before = await this.GetTextAsync(Tables, shared).ConfigureAwait(false);
        Assert.That(() => this._provider.ApplyAllPendingUpdatesAsync(), Throws.TypeOf<UnknownDatabaseException>().With.Property("DatabaseName").EqualTo(shared));
        Assert.That(await this.GetTextAsync(Tables, shared).ConfigureAwait(false), Is.EqualTo(before));
        Assert.That(await this._provider.DatabaseExistsAsync().ConfigureAwait(false), Is.EqualTo(!isShared), "The own database isn't created either.");
    }

    /// <summary>The database of the realm is checked before the shared one is created.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnknownRealmDatabaseAsync()
    {
        this._connections.RealmSuffix = "_s9";
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var own = this._connections.SharedName + "_s9";
        await PostgresBootstrap.CreateDatabaseAsync(this._connections.GetOwner(own), CancellationToken.None).ConfigureAwait(false);
        await this.ExecuteAsync(own, "CREATE TABLE something (id int)").ConfigureAwait(false);
        Assert.That(() => this._provider.ApplyAllPendingUpdatesAsync(), Throws.TypeOf<UnknownDatabaseException>().With.Property("DatabaseName").EqualTo(own));
        Assert.That(await this.GetTextAsync($"SELECT count(*) FROM pg_database WHERE datname = '{this._connections.SharedName}'", "postgres").ConfigureAwait(false), Is.EqualTo("0"));
    }

    /// <summary>The tables of the bootstrap have the keys, indexes and rights of the catalogue.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TablesOfTheBootstrapAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        const string Keys = "SELECT string_agg(conrelid::regclass || ' ' || pg_get_constraintdef(oid), '|' ORDER BY conrelid::regclass::text) FROM pg_constraint WHERE connamespace = 'hnmo'::regnamespace AND contype = 'p'";
        Assert.That(
            await this.GetTextAsync(Keys).ConfigureAwait(false),
            Is.EqualTo("hnmo.chat_log PRIMARY KEY (id)|hnmo.item_origin PRIMARY KEY (serial)|hnmo.item_trace_event PRIMARY KEY (id)|hnmo.item_trace_meta PRIMARY KEY (key)|hnmo.player_feature_state PRIMARY KEY (feature, scope_id)"));
        var indexes = await this.GetTextAsync("SELECT string_agg(regexp_replace(indexdef, '^CREATE INDEX (\\S+) ON hnmo\\.(\\S+) USING ', '\\1 \\2 '), E'\\n' ORDER BY indexname) FROM pg_indexes WHERE schemaname = 'hnmo' AND indexname LIKE 'ix%'").ConfigureAwait(false);
        Assert.That(indexes!.Split('\n'), Is.EquivalentTo(new[]
        {
            "ix_hnmo_afs_feature_archived archived_feature_state btree (feature, archived_at_utc)",
            "ix_hnmo_chat_log_time_utc chat_log btree (time_utc)",
            "ix_hnmo_item_origin_admin item_origin btree (created_at_utc DESC) WHERE (admin_user IS NOT NULL)",
            "ix_hnmo_item_origin_admin_user item_origin btree (lower(admin_user)) WHERE (admin_user IS NOT NULL)",
            "ix_hnmo_item_origin_owner_account item_origin btree (lower(owner_account))",
            "ix_hnmo_item_origin_owner_character item_origin btree (lower(owner_character))",
            "ix_hnmo_item_trace_event_actor_account item_trace_event btree (lower(actor_account))",
            "ix_hnmo_item_trace_event_actor_character item_trace_event btree (lower(actor_character))",
            "ix_hnmo_item_trace_event_serial_time item_trace_event btree (serial, occurred_at_utc)",
            "ix_hnmo_item_trace_event_target_account item_trace_event btree (lower(target_account))",
            "ix_hnmo_item_trace_event_target_character item_trace_event btree (lower(target_character))",
            "ix_hnmo_pfs_activity_combat player_feature_state btree (((payload_json ->> 'kind'::text)), ((payload_json ->> 'pvpMode'::text)), updated_at_utc DESC, scope_id DESC) WHERE (feature = 'activityLog.entry'::text)",
            "ix_hnmo_pfs_activity_item_serials player_feature_state gin (string_to_array((payload_json ->> 'itemSerials'::text), ','::text)) WHERE (feature = 'activityLog.entry'::text)",
            "ix_hnmo_pfs_expires player_feature_state btree (expires_at_utc) WHERE (expires_at_utc IS NOT NULL)",
            "ix_hnmo_pfs_feature_recent player_feature_state btree (feature, updated_at_utc DESC, scope_id)",
            "ix_hnmo_pfs_safety_login player_feature_state btree (scope_id text_pattern_ops) WHERE (feature = 'accountSafety.login'::text)",
        }));
        const string Rights = "SELECT string_agg(table_name || ' ' || privilege_type, ',' ORDER BY privilege_type) FROM information_schema.role_table_grants WHERE table_schema = 'hnmo' AND grantee = ";
        Assert.That(
            await this.GetTextAsync($"{Rights}'account_{this._suffix}'").ConfigureAwait(false),
            Is.EqualTo("player_feature_state DELETE,player_feature_state INSERT,player_feature_state SELECT,player_feature_state UPDATE"));
        Assert.That(await this.GetTextAsync($"{Rights}'config_{this._suffix}'").ConfigureAwait(false), Is.Null);
    }

    /// <summary>An older table gets the version, and its rows keep what they have.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VersionIsAddedAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await this.ExecuteAsync(null, "ALTER TABLE hnmo.player_feature_state DROP COLUMN version; INSERT INTO hnmo.player_feature_state VALUES ('feature', 'scope', '{}', now(), NULL)").ConfigureAwait(false);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(await this.GetTextAsync("SELECT scope_id || version FROM hnmo.player_feature_state").ConfigureAwait(false), Is.EqualTo("scope0"));
    }

    /// <summary>A server which can't be reached, or which refuses the login, is an error and not a missing database.</summary>
    /// <param name="isRefused">If set to <c>true</c>, the server answers, but doesn't know the login.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ErrorIsNoAnswerAsync(bool isRefused)
    {
        var target = new NpgsqlConnectionStringBuilder(this._connections.GetOwner()) { Timeout = 5 };
        if (isRefused)
        {
            target.Username = "nobody_" + this._suffix;
        }
        else
        {
            target.Port = 1;
        }

        using var scope = ConnectionConfigurator.UseTemporarily(new TestConnections(target.ConnectionString, this._suffix));
        Assert.That(await this._provider.CanConnectToDatabaseAsync().ConfigureAwait(false), Is.False);
        foreach (var check in new Func<Task>[] { () => this._provider.DatabaseExistsAsync(), () => this._provider.IsDatabaseUpToDateAsync(), () => this._provider.ShouldDoAutoSchemaUpdateAsync() })
        {
            var error = Assert.ThrowsAsync<DatabaseCheckFailedException>(() => check())!;
            Assert.That(error.SqlState, isRefused ? Does.StartWith("28") : Is.Null);
            Assert.That(error.Message, Does.Not.Contain(this._suffix));
        }

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
        Assert.That(async () => await this._provider.WaitForUpdatedDatabaseAsync(cancellation.Token).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>(), "It tries again.");
    }

    /// <summary>Several programs can start at the same time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdatesAtTheSameTimeAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => new PersistenceContextProvider(NullLoggerFactory.Instance).ApplyAllPendingUpdatesAsync())).ConfigureAwait(false);
        Assert.That(await this._provider.IsDatabaseUpToDateAsync().ConfigureAwait(false), Is.True);
        var lockKey = PostgresBootstrap.GetLockKey(this._connections.GetOwner());
        Assert.That(await this.GetTextAsync($"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND database = (SELECT oid FROM pg_database WHERE datname = 'postgres') AND ((classid::bigint << 32) | objid::bigint) = {lockKey}").ConfigureAwait(false), Is.EqualTo("0"));
        Assert.That(await this.GetTextAsync($"SELECT pg_try_advisory_lock({lockKey}) AND pg_advisory_unlock({lockKey})", "postgres").ConfigureAwait(false), Is.EqualTo("true"));
    }

    /// <summary>The update waits for another program, also longer than for a usual lock.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdateWaitsForOthersAsync()
    {
        var owner = new NpgsqlConnectionStringBuilder(this._connections.GetOwner()) { Options = "-c lock_timeout=100" }.ConnectionString;
        using var scope = ConnectionConfigurator.UseTemporarily(new TestConnections(owner, this._suffix));
        await PostgresBootstrap.CreateDatabaseAsync(owner, CancellationToken.None).ConfigureAwait(false);
        Task update;
        await using (var other = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(owner) { Database = "postgres" }.ConnectionString))
        {
            await other.OpenAsync().ConfigureAwait(false);
            await using var command = new NpgsqlCommand($"SELECT pg_advisory_lock({PostgresBootstrap.GetLockKey(owner)})", other);
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            update = this._provider.ApplyAllPendingUpdatesAsync();
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            Assert.That(async () => await PostgresBootstrap.LockAsync(owner, cancellation.Token).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
            await Task.Delay(700).ConfigureAwait(false);
            Assert.That(update.IsCompleted, Is.False);
            Assert.That(await this._provider.IsDatabaseUpToDateAsync().ConfigureAwait(false), Is.False);
        }

        await update.ConfigureAwait(false);
        Assert.That(await this._provider.IsDatabaseUpToDateAsync().ConfigureAwait(false), Is.True);
        await using (await PostgresBootstrap.LockAsync(owner, CancellationToken.None).ConfigureAwait(false))
        {
            // It's free again.
        }
    }

    /// <summary>All programs need the same key.</summary>
    /// <param name="connectionString">The connection.</param>
    /// <param name="expected">The expected key.</param>
    [TestCase("Host=localhost;Database=hnmo;Username=postgres", 9170315437313399856)]
    [TestCase("Host=127.0.0.1;Port=5433;Database=hnmo_s9;Pooling=false", -7900763925532036603)]
    public void KeyOfTheLock(string connectionString, long expected) => Assert.That(PostgresBootstrap.GetLockKey(connectionString), Is.EqualTo(expected));

    /// <summary>Another realm also creates the shared database. The administration is only there.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherRealmCreatesTheSharedDatabaseAsync()
    {
        this._connections.RealmSuffix = "_s9";
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(await this.GetStateAsync().ConfigureAwait(false), Is.EqualTo((true, true, true, true)));
        var shared = this._connections.SharedName;
        Assert.That((await this.GetTextAsync(HnmoTables, shared).ConfigureAwait(false), await this.GetTextAsync(HnmoTables, shared + "_s9").ConfigureAwait(false)), Is.EqualTo(("6", "6")));
        Assert.That((await this.GetTextAsync(AdminTables, shared).ConfigureAwait(false), await this.GetTextAsync(AdminTables, shared + "_s9").ConfigureAwait(false)), Is.EqualTo(("9", "0")));
        await this.ExecuteAsync(shared, "INSERT INTO hnmo.item_trace_meta VALUES ('key', 'value')").ConfigureAwait(false);
        await this.ExecuteAsync(shared + "_s9", "INSERT INTO hnmo.item_trace_meta VALUES ('key', 'value')").ConfigureAwait(false);

        (await this._provider.ReCreateDatabaseAsync().ConfigureAwait(false)).Dispose();
        const string Rows = "SELECT count(*) FROM hnmo.item_trace_meta";
        Assert.That((await this.GetTextAsync(Rows, shared).ConfigureAwait(false), await this.GetTextAsync(Rows, shared + "_s9").ConfigureAwait(false)), Is.EqualTo(("1", "0")), "The accounts of the other realms stay.");
    }

    /// <summary>Who waits goes on when every handle is disposed and the database is up to date.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WaitingAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var first = this._provider.WaitForUpdatedDatabase();
        var second = this._provider.WaitForUpdatedDatabase();
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        var waiting = this._provider.WaitForUpdatedDatabaseAsync();
        first.Dispose();
        first.Dispose();
        await Task.Delay(300).ConfigureAwait(false);
        Assert.That(waiting.IsCompleted, Is.False);
        second.Dispose();
        await waiting.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        await PostgresBootstrap.DeleteDatabaseAsync(this._connections.GetOwner(), CancellationToken.None).ConfigureAwait(false);
        waiting = this._provider.WaitForUpdatedDatabaseAsync();
        await Task.Delay(300).ConfigureAwait(false);
        Assert.That(waiting.IsCompleted, Is.False);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await waiting.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    /// <summary>A new database has none of the former data, and nobody uses it before the first data is written.</summary>
    /// <param name="recreate">The flag.</param>
    /// <param name="expected">The expected number of configurations.</param>
    /// <returns>The task.</returns>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public async Task ReCreateAsync(bool recreate, int expected)
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await this.CreateConfigurationAsync().ConfigureAwait(false);
        await this._provider.ResetCacheAsync().ConfigureAwait(false);
        var former = ((CacheAwareRepositoryProvider)this._provider.RepositoryProvider).LoadedGameConfiguration;
        Assert.That(former, Is.Not.Null);

        // Another connection doesn't prevent it.
        await using var other = new NpgsqlConnection(this._connections.GetOwner());
        await other.OpenAsync().ConfigureAwait(false);
        var handle = await this._provider.ReCreateDatabaseAsync(recreate).ConfigureAwait(false);
        var waiting = this._provider.WaitForUpdatedDatabaseAsync();
        await Task.Delay(300).ConfigureAwait(false);
        Assert.That(waiting.IsCompleted, Is.False);
        handle.Dispose();
        await waiting.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(((CacheAwareRepositoryProvider)this._provider.RepositoryProvider).LoadedGameConfiguration, Is.Null);
        using var context = this._provider.CreateNewConfigurationContext();
        Assert.That((await context.GetAsync<Configuration.GameConfiguration>().ConfigureAwait(false)).Count(), Is.EqualTo(expected));
    }

    /// <summary>After an error, nobody waits for ever.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ErrorOfReCreateAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        using (ConnectionConfigurator.UseTemporarily(new TestConnections(new NpgsqlConnectionStringBuilder(this._connections.GetOwner()) { Port = 1 }.ConnectionString, this._suffix)))
        {
            Assert.That(async () => await this._provider.ReCreateDatabaseAsync().ConfigureAwait(false), Throws.InstanceOf<NpgsqlException>());
        }

        await this._provider.WaitForUpdatedDatabaseAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    /// <summary>Each context has the login and the cache of its purpose.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ContextsAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        var configuration = await this.CreateConfigurationAsync().ConfigureAwait(false);
        foreach (var (create, type, database) in new (Func<IContext> Create, Type Type, Type Database)[]
                 {
                     (this._provider.CreateNewContext, typeof(EntityFrameworkContext), typeof(EntityDataContext)),
                     (() => this._provider.CreateNewContext(configuration), typeof(EntityFrameworkContext), typeof(EntityDataContext)),
                     (this._provider.CreateNewConfigurationContext, typeof(GameConfigurationContext), typeof(ConfigurationContext)),
                     (this._provider.CreateNewTradeContext, typeof(CachingEntityFrameworkContext), typeof(TradeContext)),
                     (() => this._provider.CreateNewPlayerContext(configuration), typeof(PlayerContext), typeof(AccountContext)),
                     (this._provider.CreateNewFriendServerContext, typeof(FriendServerContext), typeof(FriendContext)),
                     (this._provider.CreateNewGuildContext, typeof(GuildServerContext), typeof(GuildContext)),
                     (() => this._provider.CreateNewTypedContext(typeof(Configuration.MonsterDefinition), true), typeof(CachingEntityFrameworkContext), typeof(TypedContext)),
                     (() => this._provider.CreateNewTypedContext(typeof(HNMO.Core.PlugIns.PlugInConfiguration), false), typeof(EntityFrameworkContext), typeof(PlugInConfigurationTypedContext)),
                 })
        {
            using var context = (EntityFrameworkContextBase)create();
            Assert.That((context.GetType(), context.Context.GetType()), Is.EqualTo((type, database)));
        }

        using var guilds = this._provider.CreateNewGuildContext();
        Assert.That(await guilds.GuildWithNameExistsAsync("Guild").ConfigureAwait(false), Is.False);
        using var players = this._provider.CreateNewPlayerContext(configuration);
        Assert.That(await players.AccountLoginNameExistsAsync("Person").ConfigureAwait(false), Is.False);
        Assert.That((await players.GetAsync<Configuration.GameConfiguration>().ConfigureAwait(false)).Single().GetId(), Is.EqualTo(configuration.GetId()), "It comes from the cache, because this login can't read it.");
    }

    /// <summary>A new object of the edited type belongs to the given configuration, and the change is told after the save.</summary>
    /// <param name="useCache">If the cache is used.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ChangesAreToldAsync(bool useCache)
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        var configuration = await this.CreateConfigurationAsync().ConfigureAwait(false);
        var publisher = new Publisher();
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, publisher);
        using var context = provider.CreateNewTypedContext(typeof(Configuration.MonsterDefinition), useCache, configuration);
        var monster = context.CreateNew<Configuration.MonsterDefinition>();
        monster.Number = 7;
        Assert.That(publisher.Ids, Is.Empty);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        Assert.That(publisher.Ids, Does.Contain(monster.GetId()));
        Assert.That(await this.GetTextAsync("SELECT \"GameConfigurationId\" FROM config.\"MonsterDefinition\" WHERE \"Number\" = 7").ConfigureAwait(false), Is.EqualTo(configuration.GetId().ToString()));
        Assert.That(((CacheAwareRepositoryProvider)provider.RepositoryProvider).LoadedGameConfiguration!.RawMonsters.Select(x => x.Number), Is.EqualTo(new[] { 7 }));
    }

    /// <summary>Stopping after each step of a restore swap preserves the old data until the <c>_rst_</c> copy gets the live name.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SwapInterruptionRecoveredAtEveryStepAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var target = this._connections.SharedName;

        // 1. Live refuses connections + _rst_ exists -> connections re-enabled, old data kept, _rst_ dropped.
        await this.SeedMarkedDatabaseAsync(target, "old").ConfigureAwait(false);
        var firstFilled = RestoreCopies.GetFilledName(target, Guid.NewGuid());
        await this.SeedMarkedDatabaseAsync(firstFilled, "new").ConfigureAwait(false);
        await this.ExecuteServerAsync($"ALTER DATABASE {Quote(target)} WITH ALLOW_CONNECTIONS false").ConfigureAwait(false);
        await this._provider.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        Assert.That(this._provider.Notices.Select(x => x.Kind), Does.Contain(InterruptedRestoreNoticeKind.ConnectionsEnabledAgain));
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(await this.GetMarkerAsync(target).ConfigureAwait(false), Is.EqualTo("old"));
        Assert.That(await this.DatabaseExistsInCatalogAsync(firstFilled).ConfigureAwait(false), Is.False);

        // 2. Live renamed to _old_ (missing live) + _rst_ exists -> _old_ renamed back to live, old data kept, _rst_ dropped.
        var stepTwoId = Guid.NewGuid();
        var secondOld = RestoreCopies.GetOldName(target, stepTwoId);
        var secondFilled = RestoreCopies.GetFilledName(target, stepTwoId);
        await this.SeedMarkedDatabaseAsync(secondFilled, "new").ConfigureAwait(false);
        await this.TerminateConnectionsAsync(target).ConfigureAwait(false);
        await this.ExecuteServerAsync($"ALTER DATABASE {Quote(target)} WITH ALLOW_CONNECTIONS false").ConfigureAwait(false);
        await this.ExecuteServerAsync($"ALTER DATABASE {Quote(target)} RENAME TO {Quote(secondOld)}").ConfigureAwait(false);
        await this._provider.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        Assert.That(this._provider.Notices.Select(x => (x.Kind, x.CopyName)), Does.Contain((InterruptedRestoreNoticeKind.OldDatabaseRecovered, secondOld)));
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(await this.GetMarkerAsync(target).ConfigureAwait(false), Is.EqualTo("old"));
        Assert.That(await this.DatabaseExistsInCatalogAsync(secondOld).ConfigureAwait(false), Is.False);
        Assert.That(await this.DatabaseExistsInCatalogAsync(secondFilled).ConfigureAwait(false), Is.False);

        // 2b. Empty database created at live while _old_ and _rst_ exist -> empty live moved aside, _old_ renamed back to live.
        var emptyStepId = Guid.NewGuid();
        var thirdOld = RestoreCopies.GetOldName(target, emptyStepId);
        var thirdFilled = RestoreCopies.GetFilledName(target, emptyStepId);
        await this.SeedMarkedDatabaseAsync(thirdFilled, "new").ConfigureAwait(false);
        await this.TerminateConnectionsAsync(target).ConfigureAwait(false);
        await this.ExecuteServerAsync($"ALTER DATABASE {Quote(target)} RENAME TO {Quote(thirdOld)}").ConfigureAwait(false);
        await this.ExecuteServerAsync($"CREATE DATABASE {Quote(target)}").ConfigureAwait(false);
        await this._provider.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(await this.GetMarkerAsync(target).ConfigureAwait(false), Is.EqualTo("old"));
        Assert.That(await this.GetCopyNamesAsync(target).ConfigureAwait(false), Is.Empty);

        // 3. _rst_ has been renamed to live -> restore counts, new data stays, _old_ is cleaned up.
        var doneId = Guid.NewGuid();
        var doneOld = RestoreCopies.GetOldName(target, doneId);
        var doneFilled = RestoreCopies.GetFilledName(target, doneId);
        await this.SeedMarkedDatabaseAsync(doneFilled, "new").ConfigureAwait(false);
        await this.TerminateConnectionsAsync(target).ConfigureAwait(false);
        await this.ExecuteServerAsync($"ALTER DATABASE {Quote(target)} RENAME TO {Quote(doneOld)}").ConfigureAwait(false);
        await this.ExecuteServerAsync($"ALTER DATABASE {Quote(doneFilled)} RENAME TO {Quote(target)}").ConfigureAwait(false);
        var postSwapProvider = new PersistenceContextProvider(NullLoggerFactory.Instance);
        await postSwapProvider.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        Assert.That(postSwapProvider.Notices.Select(x => x.Kind), Is.EqualTo(new[] { InterruptedRestoreNoticeKind.LeftoverCopy }));
        await postSwapProvider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(postSwapProvider.Notices, Is.Empty);
        Assert.That(await this.GetMarkerAsync(target).ConfigureAwait(false), Is.EqualTo("new"));
        Assert.That(await this.DatabaseExistsInCatalogAsync(doneOld).ConfigureAwait(false), Is.False);
    }

    /// <summary>An <c>_rst_</c> leftover with no <c>_old_</c> partner is cleaned up only when idle.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LeftoverFilledCopyIsDroppedOnlyWhenIdleAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var target = this._connections.SharedName;
        await this.SeedMarkedDatabaseAsync(target, "old").ConfigureAwait(false);
        var filled = RestoreCopies.GetFilledName(target, Guid.NewGuid());
        await this.SeedMarkedDatabaseAsync(filled, "new").ConfigureAwait(false);

        await using (var active = new NpgsqlConnection(this._connections.GetOwner(filled)))
        {
            await active.OpenAsync().ConfigureAwait(false);
            await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            Assert.That(await this.DatabaseExistsInCatalogAsync(filled).ConfigureAwait(false), Is.True);
        }

        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(await this.DatabaseExistsInCatalogAsync(filled).ConfigureAwait(false), Is.False);
        Assert.That(await this.GetMarkerAsync(target).ConfigureAwait(false), Is.EqualTo("old"));
    }

    /// <summary>When multiple <c>_old_</c> copies exist, recovery prefers a partnered one, otherwise marks the older copies with <c>hnmo:keep</c>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MultipleOldCopiesAndKeepCommentAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var target = this._connections.SharedName;
        var olderId = Guid.NewGuid();
        var newerId = Guid.NewGuid();
        var olderOld = RestoreCopies.GetOldName(target, olderId);
        var newerOld = RestoreCopies.GetOldName(target, newerId);

        await this.SeedMarkedDatabaseAsync(olderOld, "older").ConfigureAwait(false);
        await this.SeedMarkedDatabaseAsync(newerOld, "newer").ConfigureAwait(false);
        await this._provider.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);

        Assert.That(await this.GetMarkerAsync(target).ConfigureAwait(false), Is.EqualTo("newer"));
        Assert.That(await this.DatabaseExistsInCatalogAsync(olderOld).ConfigureAwait(false), Is.True);
        Assert.That(await this.GetTextAsync($"SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname = '{olderOld}'", "postgres").ConfigureAwait(false), Is.EqualTo(RestoreCopies.KeepComment));

        // Taking back a kept copy removes its hnmo:keep comment from the live database.
        await this.TerminateConnectionsAsync(target).ConfigureAwait(false);
        await PostgresBootstrap.DeleteDatabaseAsync(this._connections.GetOwner(target), CancellationToken.None).ConfigureAwait(false);
        await this._provider.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        Assert.That(await this.GetMarkerAsync(target).ConfigureAwait(false), Is.EqualTo("older"));
        Assert.That(await this.GetTextAsync($"SELECT coalesce(shobj_description(oid, 'pg_database'), '') FROM pg_database WHERE datname = '{target}'", "postgres").ConfigureAwait(false), Is.EqualTo(string.Empty));

        // When one of two _old_ copies has an _rst_ partner, that unfinished swap wins even if older.
        var partnerFilled = RestoreCopies.GetFilledName(target, Guid.NewGuid());
        var partnerOld = RestoreCopies.GetOldName(target, Guid.Parse(partnerFilled[^32..]));
        var strayNewerOld = RestoreCopies.GetOldName(target, Guid.NewGuid());
        await this.SeedMarkedDatabaseAsync(partnerOld, "from_partner").ConfigureAwait(false);
        await this.SeedMarkedDatabaseAsync(partnerFilled, "unfinished_new").ConfigureAwait(false);
        await this.SeedMarkedDatabaseAsync(strayNewerOld, "stray_newer").ConfigureAwait(false);
        await this.TerminateConnectionsAsync(target).ConfigureAwait(false);
        await PostgresBootstrap.DeleteDatabaseAsync(this._connections.GetOwner(target), CancellationToken.None).ConfigureAwait(false);

        await this._provider.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(await this.GetMarkerAsync(target).ConfigureAwait(false), Is.EqualTo("from_partner"));
        Assert.That(await this.DatabaseExistsInCatalogAsync(strayNewerOld).ConfigureAwait(false), Is.False);
    }

    /// <summary>Interrupted restores are recovered across both shared and realm databases, while a deliberate recreate skips recovery and marks <c>hnmo.one_time_job</c>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SharedAndRealmRecoveryAndMissedWelcomeCoinsMarkAsync()
    {
        this._connections.RealmSuffix = "_s9";
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var shared = this._connections.SharedName;
        var realm = shared + "_s9";

        var sharedOld = RestoreCopies.GetOldName(shared, Guid.NewGuid());
        var realmOld = RestoreCopies.GetOldName(realm, Guid.NewGuid());
        await this.SeedMarkedDatabaseAsync(sharedOld, "shared_old").ConfigureAwait(false);
        await this.SeedMarkedDatabaseAsync(realmOld, "realm_old").ConfigureAwait(false);

        await this._provider.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        Assert.That(await this.GetMarkerAsync(shared).ConfigureAwait(false), Is.EqualTo("shared_old"));
        Assert.That(await this.GetMarkerAsync(realm).ConfigureAwait(false), Is.EqualTo("realm_old"));

        // Deliberate recreate does not restore an _old_ copy of the realm database, leaves _old_ in place, and creates hnmo.one_time_job if missing.
        await this.TerminateConnectionsAsync(realm).ConfigureAwait(false);
        await this.ExecuteServerAsync($"ALTER DATABASE {Quote(realm)} RENAME TO {Quote(realmOld)}").ConfigureAwait(false);
        (await this._provider.ReCreateDatabaseAsync().ConfigureAwait(false)).Dispose();
        Assert.That(await this.DatabaseExistsInCatalogAsync(realmOld).ConfigureAwait(false), Is.True, "With recreate = true, the old realm copy stays where it is instead of becoming live.");
        Assert.That(await this.GetTextAsync("SELECT value FROM hnmo.item_trace_meta WHERE key = 'mark'", realm).ConfigureAwait(false), Is.Null);
        Assert.That(await this.GetTextAsync("SELECT changed_rows FROM hnmo.one_time_job WHERE name = 'missed-welcome-coins-2026-12'", shared).ConfigureAwait(false), Is.EqualTo("0"));

        // Existing mark row is preserved when recreating again; a normal startup update then cleans up the leftover _old_ copy.
        await this.ExecuteAsync(shared, "UPDATE hnmo.one_time_job SET changed_rows = 42 WHERE name = 'missed-welcome-coins-2026-12'").ConfigureAwait(false);
        (await this._provider.ReCreateDatabaseAsync().ConfigureAwait(false)).Dispose();
        Assert.That(await this.GetTextAsync("SELECT changed_rows FROM hnmo.one_time_job WHERE name = 'missed-welcome-coins-2026-12'", shared).ConfigureAwait(false), Is.EqualTo("42"));
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(await this.DatabaseExistsInCatalogAsync(realmOld).ConfigureAwait(false), Is.False);
    }

    /// <summary>A leftover <c>_old_</c> copy that fails to drop records a notice and clears it when dropped later.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedCleanupRecordsAndClearsNoticeAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var target = this._connections.SharedName;
        await this.SeedMarkedDatabaseAsync(target, "new").ConfigureAwait(false);
        var stuckOld = RestoreCopies.GetOldName(target, Guid.NewGuid());
        await this.SeedMarkedDatabaseAsync(stuckOld, "old").ConfigureAwait(false);

        await using (var blocker = new NpgsqlConnection(this._connections.GetOwner(stuckOld)))
        {
            await blocker.OpenAsync().ConfigureAwait(false);
            await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
            Assert.That(await this.DatabaseExistsInCatalogAsync(stuckOld).ConfigureAwait(false), Is.True);
            Assert.That(this._provider.Notices.Where(x => x.Kind == InterruptedRestoreNoticeKind.LeftoverCopy).Select(x => x.CopyName), Is.EqualTo(new[] { stuckOld }));
        }

        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(await this.DatabaseExistsInCatalogAsync(stuckOld).ConfigureAwait(false), Is.False);
        Assert.That(this._provider.Notices.Where(x => x.Kind == InterruptedRestoreNoticeKind.LeftoverCopy), Is.Empty);
    }

    /// <summary>Two starts with the same leftover copy produce the same one notice, logged once per start; removing the copy clears it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LeftoverNoticeSurvivesRestartAndDisappearsAfterRemovalAsync()
    {
        using var scope = ConnectionConfigurator.UseTemporarily(this._connections);
        var target = this._connections.SharedName;
        await this.SeedMarkedDatabaseAsync(target, "new").ConfigureAwait(false);
        var keptOld = RestoreCopies.GetOldName(target, Guid.NewGuid());
        await this.SeedMarkedDatabaseAsync(keptOld, "kept").ConfigureAwait(false);
        await this.ExecuteServerAsync($"COMMENT ON DATABASE {Quote(keptOld)} IS '{RestoreCopies.KeepComment}'").ConfigureAwait(false);

        var startOneLogs = new List<string>();
        var firstStart = new PersistenceContextProvider(new RecordingLoggerFactory(startOneLogs));
        await firstStart.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        await firstStart.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        await firstStart.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(firstStart.Notices.Where(x => x.Kind == InterruptedRestoreNoticeKind.LeftoverCopy).Select(x => x.CopyName), Is.EqualTo(new[] { keptOld }));
        Assert.That(startOneLogs.Count(x => x.Contains(keptOld, StringComparison.Ordinal)), Is.EqualTo(1));

        var startTwoLogs = new List<string>();
        var secondStart = new PersistenceContextProvider(new RecordingLoggerFactory(startTwoLogs));
        await secondStart.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        await secondStart.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        Assert.That(secondStart.Notices.Where(x => x.Kind == InterruptedRestoreNoticeKind.LeftoverCopy).Select(x => x.CopyName), Is.EqualTo(new[] { keptOld }));
        Assert.That(startTwoLogs.Count(x => x.Contains(keptOld, StringComparison.Ordinal)), Is.EqualTo(1));

        await PostgresBootstrap.DeleteDatabaseAsync(this._connections.GetOwner(keptOld), CancellationToken.None).ConfigureAwait(false);
        await secondStart.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        Assert.That(secondStart.Notices.Where(x => x.Kind == InterruptedRestoreNoticeKind.LeftoverCopy), Is.Empty);

        var thirdStartLogs = new List<string>();
        var thirdStart = new PersistenceContextProvider(new RecordingLoggerFactory(thirdStartLogs));
        await thirdStart.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
        Assert.That(thirdStart.Notices, Is.Empty);
        Assert.That(thirdStartLogs.Count(x => x.Contains(keptOld, StringComparison.Ordinal)), Is.Zero);
    }

    private static string Quote(string name) => $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private async Task SeedMarkedDatabaseAsync(string database, string mark)
    {
        await PostgresBootstrap.CreateDatabaseAsync(this._connections.GetOwner(database), CancellationToken.None).ConfigureAwait(false);
        var saved = this._connections.RealmSuffix;
        try
        {
            this._connections.RealmSuffix = database.StartsWith(this._connections.SharedName, StringComparison.Ordinal)
                ? database[this._connections.SharedName.Length..]
                : saved;
            await using var context = new EntityDataContext(ConnectionConfigurator.GetOptions(typeof(EntityDataContext)));
            context.Database.SetConnectionString(this._connections.GetOwner(database));
            await context.Database.MigrateAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connections.RealmSuffix = saved;
        }

        await PostgresBootstrap.EnsureBootstrappedAsync(this._connections.GetOwner(database), null, CancellationToken.None).ConfigureAwait(false);
        await this.ExecuteAsync(database, $"INSERT INTO hnmo.item_trace_meta (key, value) VALUES ('mark', '{mark}') ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value").ConfigureAwait(false);
        await this.TerminateConnectionsAsync(database).ConfigureAwait(false);
    }

    private Task<string?> GetMarkerAsync(string database) => this.GetTextAsync("SELECT value FROM hnmo.item_trace_meta WHERE key = 'mark'", database);

    private async Task<bool> DatabaseExistsInCatalogAsync(string database)
        => await this.GetTextAsync($"SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = '{database}')", "postgres").ConfigureAwait(false) == "true";

    private async Task<List<string>> GetCopyNamesAsync(string database)
    {
        var prefix = RestoreCopies.GetPrefix(database);
        var result = new List<string>();
        await using var connection = new NpgsqlConnection(this._connections.GetOwner("postgres"));
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT datname::text FROM pg_database WHERE starts_with(datname::text, $1) OR starts_with(datname::text, $2)", connection);
        command.Parameters.Add(new() { Value = prefix + "_old_" });
        command.Parameters.Add(new() { Value = prefix + "_rst_" });
        await using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    private async Task TerminateConnectionsAsync(string database)
    {
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(this._connections.GetOwner("postgres"));
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = $1 AND pid <> pg_backend_pid()", connection);
        command.Parameters.Add(new() { Value = database });
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private Task ExecuteServerAsync(string command) => this.ExecuteAsync("postgres", command);

    private async Task<(bool CanConnect, bool Exists, bool IsUpToDate, bool AutoUpdate)> GetStateAsync() => (
        await this._provider.CanConnectToDatabaseAsync().ConfigureAwait(false),
        await this._provider.DatabaseExistsAsync().ConfigureAwait(false),
        await this._provider.IsDatabaseUpToDateAsync().ConfigureAwait(false),
        await this._provider.ShouldDoAutoSchemaUpdateAsync().ConfigureAwait(false));

    private async Task<Configuration.GameConfiguration> CreateConfigurationAsync()
    {
        using var context = this._provider.CreateNewContext();
        var result = context.CreateNew<Configuration.GameConfiguration>();
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        return result;
    }

    private Task<string?> GetTextAsync(string query, string? database = null) => this.RunAsync(database, $"SELECT ({query})::text");

    private Task ExecuteAsync(string? database, string command) => this.RunAsync(database, command);

    private async Task<string?> RunAsync(string? database, string text)
    {
        await using var connection = new NpgsqlConnection(this._connections.GetOwner(database));
        await connection.OpenAsync().ConfigureAwait(false);
#pragma warning disable CA2100 // The text comes from the tests.
        await using var command = new NpgsqlCommand(text, connection);
#pragma warning restore CA2100
        return await command.ExecuteScalarAsync().ConfigureAwait(false) as string;
    }

    /// <summary>Remembers what was told.</summary>
    private sealed class Publisher : IConfigurationChangePublisher
    {
        public List<Guid> Ids { get; } = [];

        public Task ConfigurationChangedAsync(Type type, Guid id, object configuration) => this.AddAsync(id);

        public Task ConfigurationAddedAsync(Type type, Guid id, object configuration) => this.AddAsync(id);

        public Task ConfigurationRemovedAsync(Type type, Guid id) => this.AddAsync(id);

        private Task AddAsync(Guid id)
        {
            this.Ids.Add(id);
            return Task.CompletedTask;
        }
    }

    private sealed class SeasonSixForTests(IPersistenceContextProvider provider, IGameContent content) : SeasonSixDataInitialization(provider, content, NullLoggerFactory.Instance)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }

    private sealed class ClassicForTests(IPersistenceContextProvider provider, IGameContent content) : ClassicDataInitialization(provider, content, NullLoggerFactory.Instance)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }

    private sealed class RecordingLoggerFactory(List<string> warnings) : ILoggerFactory
    {
        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => new WarningLogger(warnings);

        public void Dispose()
        {
        }

        private sealed class WarningLogger(List<string> warnings) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel >= LogLevel.Warning)
                {
                    warnings.Add(formatter(state, exception));
                }
            }
        }
    }
}
