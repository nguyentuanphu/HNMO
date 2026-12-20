// <copyright file="DatabaseCheckFailSafeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Net.Sockets;
using System.Threading;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Nito.Disposables;
using Npgsql;

/// <summary>
/// Fast, deterministic tests verifying that realm databases (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>)
/// and the shared <c>hnmo</c> database are never dropped or re-seeded when a database check fails.
/// </summary>
[TestFixture]
public sealed class DatabaseCheckFailSafeTests
{
    private static readonly TimeSpan[] ExpectedBackoff =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
    ];

    /// <summary>All non-absence failures cause all check methods to throw <see cref="DatabaseCheckFailedException"/>.</summary>
    /// <param name="failureKind">The failure scenario to simulate.</param>
    /// <returns>A task.</returns>
    [TestCase("too-many-connections-53300")]
    [TestCase("auth-failed-28P01")]
    [TestCase("connection-failure-08006")]
    [TestCase("cannot-connect-now-57P03")]
    [TestCase("timeout")]
    [TestCase("npgsql-exception")]
    [TestCase("socket-exception")]
    [TestCase("unexpected-invalid-operation")]
    [TestCase("wrapped-53300")]
    [TestCase("aggregate-53300")]
    public async Task CheckFailuresNeverCollapseToFalseOrDropAsync(string failureKind)
    {
        var failure = CreateFailure(failureKind);
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromException<PersistenceContextProvider.DatabaseMigrationState>(failure),
            _ => Task.FromException<PersistenceContextProvider.DatabaseTableState>(failure),
            _ => Task.FromException<bool>(failure));

        Assert.ThrowsAsync<DatabaseCheckFailedException>(() => provider.DatabaseExistsAsync());
        Assert.ThrowsAsync<DatabaseCheckFailedException>(() => provider.ConfigurationExistsAsync());
        Assert.ThrowsAsync<DatabaseCheckFailedException>(() => provider.IsExistingDatabaseEmptyAsync());
        Assert.ThrowsAsync<DatabaseCheckFailedException>(() => provider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: false));

        var ex = Assert.CatchAsync<DatabaseCheckFailedException>(() => provider.DatabaseExistsAsync());
        Assert.That(ex, Is.Not.Null);
        Assert.That(ex!.Message, Does.Not.Contain("sample-check-marker"));
        Assert.That(ex.Message, Does.Not.Contain("Password="));
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>A migration check failure after tables are seen never assumes a half-built non-EF database.</summary>
    [Test]
    public void MigrationProbeFailureAfterTablesFoundThrowsInsteadOfDropping()
    {
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromException<PersistenceContextProvider.DatabaseMigrationState>(CreatePostgresException("53300")),
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.HasTables),
            _ => Task.FromResult(false));

        Assert.ThrowsAsync<DatabaseCheckFailedException>(() =>
            provider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: false));
    }

    /// <summary>SQLSTATE <c>3D000</c> is treated explicitly as an absent database, never as a half-built database.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task InvalidCatalogName3D000MeansAbsentAndDoesNotDropAsync()
    {
        var absent = CreatePostgresException("3D000");
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromException<PersistenceContextProvider.DatabaseMigrationState>(absent),
            _ => Task.FromException<PersistenceContextProvider.DatabaseTableState>(absent),
            _ => Task.FromException<bool>(absent));

        Assert.That(await provider.DatabaseExistsAsync().ConfigureAwait(false), Is.False);
        Assert.That(await provider.ConfigurationExistsAsync().ConfigureAwait(false), Is.False);
        Assert.That(await provider.IsExistingDatabaseEmptyAsync().ConfigureAwait(false), Is.False);
        Assert.That(await provider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: false).ConfigureAwait(false), Is.False);
    }

    /// <summary>SQLSTATE <c>42P01</c> means missing table, preserving both empty-DB keep and half-built-DB drop.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task UndefinedTable42P01DistinguishesEmptyFromHalfBuiltAsync()
    {
        var undefinedTable = CreatePostgresException("42P01");
        var emptyProvider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromException<PersistenceContextProvider.DatabaseMigrationState>(undefinedTable),
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.Empty),
            _ => Task.FromException<bool>(undefinedTable));

        Assert.That(await emptyProvider.DatabaseExistsAsync().ConfigureAwait(false), Is.False);
        Assert.That(await emptyProvider.ConfigurationExistsAsync().ConfigureAwait(false), Is.False);
        Assert.That(await emptyProvider.IsExistingDatabaseEmptyAsync().ConfigureAwait(false), Is.True);
        Assert.That(await emptyProvider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: false).ConfigureAwait(false), Is.False);

        var halfBuiltProvider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromException<PersistenceContextProvider.DatabaseMigrationState>(undefinedTable),
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.HasTables),
            _ => Task.FromException<bool>(undefinedTable));

        Assert.That(await halfBuiltProvider.DatabaseExistsAsync().ConfigureAwait(false), Is.False);
        Assert.That(await halfBuiltProvider.ConfigurationExistsAsync().ConfigureAwait(false), Is.False);
        Assert.That(await halfBuiltProvider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: false).ConfigureAwait(false), Is.True);
    }

    /// <summary>Caller cancellation propagates directly instead of being wrapped as a check failure.</summary>
    [Test]
    public void CallerCancellationPropagatesWithoutWrapping()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            ct => Task.FromCanceled<PersistenceContextProvider.DatabaseMigrationState>(ct),
            ct => Task.FromCanceled<PersistenceContextProvider.DatabaseTableState>(ct),
            ct => Task.FromCanceled<bool>(ct));

        Assert.ThrowsAsync<TaskCanceledException>(() => provider.DatabaseExistsAsync(cts.Token));
        Assert.ThrowsAsync<TaskCanceledException>(() => provider.ConfigurationExistsAsync(cts.Token));
        Assert.ThrowsAsync<TaskCanceledException>(() => provider.IsExistingDatabaseEmptyAsync(cts.Token));
    }

    /// <summary>
    /// Persistent check failures across all four realms and the shared <c>hnmo</c> database retry with bounded
    /// exponential backoff, never drop or seed, and abort startup with a paired EN/VI message containing no secrets.
    /// </summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="databaseName">The target database name.</param>
    /// <param name="failureKind">The failure scenario to simulate.</param>
    /// <returns>A task.</returns>
    [TestCase("s6", "hnmo", "too-many-connections-53300")]
    [TestCase("s9", "hnmo_s9", "timeout")]
    [TestCase("arena", "hnmo_arena", "connection-failure-08006")]
    [TestCase("classic", "hnmo_classic", "unexpected-invalid-operation")]
    [TestCase("s9", "hnmo", "too-many-connections-53300")]
    public async Task StartupRetriesAndAbortsWithoutDropOrSeedOnPersistentFailureAsync(string realm, string databaseName, string failureKind)
    {
        var failure = CreateFailure(failureKind);
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromException<PersistenceContextProvider.DatabaseMigrationState>(failure),
            _ => Task.FromException<PersistenceContextProvider.DatabaseTableState>(failure),
            _ => Task.FromException<bool>(failure));

        var delays = new List<TimeSpan>();
        var attempts = new List<(int Attempt, int MaxAttempts, TimeSpan? Delay)>();
        var reCreateCalls = 0;
        var seedCalls = 0;

        var ex = Assert.ThrowsAsync<StartupCancelledException>(() => Program.PrepareDatabaseInitializationAsync(
            provider.DatabaseExistsAsync,
            provider.ConfigurationExistsAsync,
            provider.ShouldDropDatabaseForInitializationAsync,
            _ =>
            {
                reCreateCalls++;
                return Task.FromResult<IDisposable>(new Disposable(() => { }));
            },
            () =>
            {
                seedCalls++;
                return Task.CompletedTask;
            },
            reinit: false,
            assumeExternallyProvisioned: false,
            realm,
            databaseName,
            onAttemptFailed: (attempt, max, delay, _) => attempts.Add((attempt, max, delay)),
            delayAsync: (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            }));

        Assert.That(reCreateCalls, Is.EqualTo(0));
        Assert.That(seedCalls, Is.EqualTo(0));
        Assert.That(attempts, Has.Count.EqualTo(Program.DatabaseCheckMaxAttempts));
        Assert.That(attempts[^1].Delay, Is.Null);
        Assert.That(delays, Is.EqualTo(ExpectedBackoff));
        Assert.That(ex, Is.Not.Null);
        Assert.That(ex!.Message, Does.Contain(realm));
        Assert.That(ex.Message, Does.Contain(databaseName));
        Assert.That(ex.Message, Does.Contain("without dropping or seeding"));
        Assert.That(ex.Message, Does.Contain("không xóa hay khởi tạo lại"));
        Assert.That(ex.Message, Does.Not.Contain("sample-check-marker"));
        Assert.That(ex.Message, Does.Not.Contain("Password="));
        if (failureKind == "too-many-connections-53300")
        {
            Assert.That(ex.Message, Does.Contain("SQLSTATE 53300"));
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>A check failure during <c>ConfigurationExistsAsync</c> after <c>DatabaseExistsAsync</c> succeeds never re-seeds or drops.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ConfigurationCheckFailureAfterDatabaseExistsNeverDropsOrSeedsAsync()
    {
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromResult(PersistenceContextProvider.DatabaseMigrationState.Migrated),
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.HasTables),
            _ => Task.FromException<bool>(new TimeoutException("query timed out")));

        var reCreateCalls = 0;
        var seedCalls = 0;
        var delays = new List<TimeSpan>();

        Assert.ThrowsAsync<StartupCancelledException>(() => Program.PrepareDatabaseInitializationAsync(
            provider.DatabaseExistsAsync,
            provider.ConfigurationExistsAsync,
            provider.ShouldDropDatabaseForInitializationAsync,
            _ =>
            {
                reCreateCalls++;
                return Task.FromResult<IDisposable>(new Disposable(() => { }));
            },
            () =>
            {
                seedCalls++;
                return Task.CompletedTask;
            },
            reinit: false,
            assumeExternallyProvisioned: false,
            "s6",
            "hnmo",
            delayAsync: (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            }));

        Assert.That(reCreateCalls, Is.EqualTo(0));
        Assert.That(seedCalls, Is.EqualTo(0));
        Assert.That(delays, Is.EqualTo(ExpectedBackoff));
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>A check failure during <c>ShouldDropDatabaseForInitializationAsync</c> after <c>DatabaseExistsAsync</c> returns <c>false</c> never drops or seeds.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ShouldDropCheckFailureAfterDatabaseAbsentNeverDropsOrSeedsAsync()
    {
        var tableCalls = 0;
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromException<PersistenceContextProvider.DatabaseMigrationState>(CreatePostgresException("3D000")),
            _ =>
            {
                tableCalls++;
                return Task.FromException<PersistenceContextProvider.DatabaseTableState>(CreatePostgresException("53300"));
            },
            _ => Task.FromResult(false));

        var reCreateCalls = 0;
        var seedCalls = 0;
        var delays = new List<TimeSpan>();

        Assert.ThrowsAsync<StartupCancelledException>(() => Program.PrepareDatabaseInitializationAsync(
            provider.DatabaseExistsAsync,
            provider.ConfigurationExistsAsync,
            provider.ShouldDropDatabaseForInitializationAsync,
            _ =>
            {
                reCreateCalls++;
                return Task.FromResult<IDisposable>(new Disposable(() => { }));
            },
            () =>
            {
                seedCalls++;
                return Task.CompletedTask;
            },
            reinit: false,
            assumeExternallyProvisioned: false,
            "s9",
            "hnmo_s9",
            delayAsync: (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            }));

        Assert.That(tableCalls, Is.EqualTo(Program.DatabaseCheckMaxAttempts));
        Assert.That(reCreateCalls, Is.EqualTo(0));
        Assert.That(seedCalls, Is.EqualTo(0));
        Assert.That(delays, Is.EqualTo(ExpectedBackoff));
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>A transient failure that clears on retry #2 succeeds cleanly without dropping or re-seeding.</summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="databaseName">The target database name.</param>
    /// <returns>A task.</returns>
    [TestCase("s6", "hnmo")]
    [TestCase("s9", "hnmo_s9")]
    [TestCase("arena", "hnmo_arena")]
    [TestCase("classic", "hnmo_classic")]
    [TestCase("s9", "hnmo")]
    public async Task TransientFailureRecoveringOnRetryTwoSucceedsWithoutDropOrSeedAsync(string realm, string databaseName)
    {
        var migrationCalls = 0;
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ =>
            {
                migrationCalls++;
                return migrationCalls == 1
                    ? Task.FromException<PersistenceContextProvider.DatabaseMigrationState>(CreatePostgresException("53300"))
                    : Task.FromResult(PersistenceContextProvider.DatabaseMigrationState.Migrated);
            },
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.HasTables),
            _ => Task.FromResult(true));

        var delays = new List<TimeSpan>();
        var reCreateCalls = 0;
        var seedCalls = 0;

        var decision = await Program.PrepareDatabaseInitializationAsync(
            provider.DatabaseExistsAsync,
            provider.ConfigurationExistsAsync,
            provider.ShouldDropDatabaseForInitializationAsync,
            _ =>
            {
                reCreateCalls++;
                return Task.FromResult<IDisposable>(new Disposable(() => { }));
            },
            () =>
            {
                seedCalls++;
                return Task.CompletedTask;
            },
            reinit: false,
            assumeExternallyProvisioned: false,
            realm,
            databaseName,
            delayAsync: (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            }).ConfigureAwait(false);

        Assert.That(migrationCalls, Is.EqualTo(2));
        Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(1) }));
        Assert.That(decision.DatabaseExists, Is.True);
        Assert.That(decision.ConfigurationExists, Is.True);
        Assert.That(decision.ShouldInitialize, Is.False);
        Assert.That(decision.DropDatabase, Is.False);
        Assert.That(reCreateCalls, Is.EqualTo(0));
        Assert.That(seedCalls, Is.EqualTo(0));
    }

    /// <summary>An empty database verified by a successful check is kept (no drop) and filled.</summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="databaseName">The target database name.</param>
    /// <returns>A task.</returns>
    [TestCase("s6", "hnmo")]
    [TestCase("s9", "hnmo_s9")]
    [TestCase("arena", "hnmo_arena")]
    [TestCase("classic", "hnmo_classic")]
    [TestCase("s9", "hnmo")]
    public async Task EmptyDatabaseIsKeptAndFilledAsync(string realm, string databaseName)
    {
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromResult(PersistenceContextProvider.DatabaseMigrationState.NoMigrations),
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.Empty),
            _ => Task.FromResult(false));

        bool? dropped = null;
        var seedCalls = 0;

        var decision = await Program.PrepareDatabaseInitializationAsync(
            provider.DatabaseExistsAsync,
            provider.ConfigurationExistsAsync,
            provider.ShouldDropDatabaseForInitializationAsync,
            drop =>
            {
                dropped = drop;
                return Task.FromResult<IDisposable>(new Disposable(() => { }));
            },
            () =>
            {
                seedCalls++;
                return Task.CompletedTask;
            },
            reinit: false,
            assumeExternallyProvisioned: false,
            realm,
            databaseName).ConfigureAwait(false);

        Assert.That(decision.ShouldInitialize, Is.True);
        Assert.That(decision.DropDatabase, Is.False);
        Assert.That(dropped, Is.False);
        Assert.That(seedCalls, Is.EqualTo(1));
    }

    /// <summary>A populated database verified by a successful check is kept without dropping or re-seeding.</summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="databaseName">The target database name.</param>
    /// <returns>A task.</returns>
    [TestCase("s6", "hnmo")]
    [TestCase("s9", "hnmo_s9")]
    [TestCase("arena", "hnmo_arena")]
    [TestCase("classic", "hnmo_classic")]
    [TestCase("s9", "hnmo")]
    public async Task PopulatedDatabaseIsKeptWithoutDropOrReseedAsync(string realm, string databaseName)
    {
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromResult(PersistenceContextProvider.DatabaseMigrationState.Migrated),
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.HasTables),
            _ => Task.FromResult(true));

        var reCreateCalls = 0;
        var seedCalls = 0;

        var decision = await Program.PrepareDatabaseInitializationAsync(
            provider.DatabaseExistsAsync,
            provider.ConfigurationExistsAsync,
            provider.ShouldDropDatabaseForInitializationAsync,
            _ =>
            {
                reCreateCalls++;
                return Task.FromResult<IDisposable>(new Disposable(() => { }));
            },
            () =>
            {
                seedCalls++;
                return Task.CompletedTask;
            },
            reinit: false,
            assumeExternallyProvisioned: false,
            realm,
            databaseName).ConfigureAwait(false);

        Assert.That(decision.ShouldInitialize, Is.False);
        Assert.That(decision.DropDatabase, Is.False);
        Assert.That(reCreateCalls, Is.EqualTo(0));
        Assert.That(seedCalls, Is.EqualTo(0));
    }

    /// <summary>A shared <c>hnmo</c> database migrated without game configuration is populated without dropping.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SharedDatabaseWithoutConfigurationIsPopulatedWithoutDropAsync()
    {
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromResult(PersistenceContextProvider.DatabaseMigrationState.Migrated),
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.HasTables),
            _ => Task.FromResult(false));

        bool? dropped = null;
        var seedCalls = 0;

        var decision = await Program.PrepareDatabaseInitializationAsync(
            provider.DatabaseExistsAsync,
            provider.ConfigurationExistsAsync,
            provider.ShouldDropDatabaseForInitializationAsync,
            drop =>
            {
                dropped = drop;
                return Task.FromResult<IDisposable>(new Disposable(() => { }));
            },
            () =>
            {
                seedCalls++;
                return Task.CompletedTask;
            },
            reinit: false,
            assumeExternallyProvisioned: false,
            "s6",
            "hnmo").ConfigureAwait(false);

        Assert.That(decision.DatabaseExists, Is.True);
        Assert.That(decision.ConfigurationExists, Is.False);
        Assert.That(decision.ShouldInitialize, Is.True);
        Assert.That(decision.DropDatabase, Is.False);
        Assert.That(dropped, Is.False);
        Assert.That(seedCalls, Is.EqualTo(1));
    }

    /// <summary>A proven half-built non-EF database still takes the drop-and-recreate path.</summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="databaseName">The target database name.</param>
    /// <returns>A task.</returns>
    [TestCase("s6", "hnmo")]
    [TestCase("s9", "hnmo_s9")]
    [TestCase("arena", "hnmo_arena")]
    [TestCase("classic", "hnmo_classic")]
    [TestCase("s9", "hnmo")]
    public async Task ProvenHalfBuiltNonEfDatabaseStillDropsAsync(string realm, string databaseName)
    {
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromResult(PersistenceContextProvider.DatabaseMigrationState.NoMigrations),
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.HasTables),
            _ => Task.FromResult(false));

        bool? dropped = null;
        var seedCalls = 0;

        var decision = await Program.PrepareDatabaseInitializationAsync(
            provider.DatabaseExistsAsync,
            provider.ConfigurationExistsAsync,
            provider.ShouldDropDatabaseForInitializationAsync,
            drop =>
            {
                dropped = drop;
                return Task.FromResult<IDisposable>(new Disposable(() => { }));
            },
            () =>
            {
                seedCalls++;
                return Task.CompletedTask;
            },
            reinit: false,
            assumeExternallyProvisioned: false,
            realm,
            databaseName).ConfigureAwait(false);

        Assert.That(decision.ShouldInitialize, Is.True);
        Assert.That(decision.DropDatabase, Is.True);
        Assert.That(dropped, Is.True);
        Assert.That(seedCalls, Is.EqualTo(1));
    }

    /// <summary>Explicit <c>-reinit</c> still drops and re-initializes across all realms and shared <c>hnmo</c>.</summary>
    /// <param name="realm">The realm key.</param>
    /// <param name="databaseName">The target database name.</param>
    /// <returns>A task.</returns>
    [TestCase("s6", "hnmo")]
    [TestCase("s9", "hnmo_s9")]
    [TestCase("arena", "hnmo_arena")]
    [TestCase("classic", "hnmo_classic")]
    [TestCase("s9", "hnmo")]
    public async Task ExplicitReinitStillDropsAsync(string realm, string databaseName)
    {
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromResult(PersistenceContextProvider.DatabaseMigrationState.Migrated),
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.HasTables),
            _ => Task.FromResult(true));

        bool? dropped = null;
        var seedCalls = 0;

        var decision = await Program.PrepareDatabaseInitializationAsync(
            provider.DatabaseExistsAsync,
            provider.ConfigurationExistsAsync,
            provider.ShouldDropDatabaseForInitializationAsync,
            drop =>
            {
                dropped = drop;
                return Task.FromResult<IDisposable>(new Disposable(() => { }));
            },
            () =>
            {
                seedCalls++;
                return Task.CompletedTask;
            },
            reinit: true,
            assumeExternallyProvisioned: false,
            realm,
            databaseName).ConfigureAwait(false);

        Assert.That(decision.ShouldInitialize, Is.True);
        Assert.That(decision.DropDatabase, Is.True);
        Assert.That(dropped, Is.True);
        Assert.That(seedCalls, Is.EqualTo(1));
    }

    /// <summary>The externally provisioned flag never drops even a half-built database.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ExternallyProvisionedNeverDropsAsync()
    {
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromResult(PersistenceContextProvider.DatabaseMigrationState.NoMigrations),
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.HasTables),
            _ => Task.FromResult(false));

        Assert.That(await provider.ShouldDropDatabaseForInitializationAsync(reinit: false, assumeExternallyProvisioned: true).ConfigureAwait(false), Is.False);
    }

    /// <summary><see cref="SetupService.IsInstalled"/> treats a check failure as not installed without throwing into Blazor pages.</summary>
    [Test]
    public void SetupServiceIsInstalledReturnsFalseOnCheckFailure()
    {
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            _ => Task.FromException<PersistenceContextProvider.DatabaseMigrationState>(CreatePostgresException("53300")),
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.HasTables),
            _ => Task.FromResult(false));
        var setupService = new SetupService(provider, new PlugInManager(null, NullLoggerFactory.Instance, null, null));

        Assert.That(setupService.IsInstalled, Is.False);
    }

    /// <summary><see cref="SetupService.IsInstalledWithTimeout"/> treats a timeout cancellation from its own token source as not installed.</summary>
    [Test]
    public void SetupServiceIsInstalledReturnsFalseOnTimeout()
    {
        CancellationToken observedToken = default;
        var provider = new PersistenceContextProvider(
            NullLoggerFactory.Instance,
            changeListener: null,
            async ct =>
            {
                observedToken = ct;
                await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
                return PersistenceContextProvider.DatabaseMigrationState.Migrated;
            },
            _ => Task.FromResult(PersistenceContextProvider.DatabaseTableState.HasTables),
            _ => Task.FromResult(false));
        var setupService = new SetupService(provider, new PlugInManager(null, NullLoggerFactory.Instance, null, null));

        Assert.That(setupService.IsInstalledWithTimeout(TimeSpan.FromMilliseconds(50)), Is.False);
        Assert.That(observedToken.IsCancellationRequested, Is.True);
    }

    /// <summary><see cref="SetupService.IsInstalled"/> lets an unrelated <see cref="OperationCanceledException"/> propagate.</summary>
    [Test]
    public void SetupServiceIsInstalledPropagatesUnrelatedCancellation()
    {
        var provider = new Mock<IMigratableDatabaseContextProvider>();
        provider
            .Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.FromException<bool>(new OperationCanceledException("Unrelated caller cancellation.")));
        var setupService = new SetupService(provider.Object, new PlugInManager(null, NullLoggerFactory.Instance, null, null));

        Assert.Throws<OperationCanceledException>(() => _ = setupService.IsInstalled);
    }

    /// <summary><see cref="Program.TryGetDatabaseName"/> extracts only the database name and ignores credentials or invalid strings.</summary>
    [Test]
    public void TryGetDatabaseNameReturnsOnlyDatabaseName()
    {
        Assert.That(Program.TryGetDatabaseName("Host=db.example;Database=hnmo_s9;Username=u;Password=sample-check-marker"), Is.EqualTo("hnmo_s9"));
        Assert.That(Program.TryGetDatabaseName(string.Empty), Is.Null);
        Assert.That(Program.TryGetDatabaseName("not-a-valid-connection-string"), Is.Null);
    }

    private static PostgresException CreatePostgresException(string sqlState)
        => new($"Simulated error {sqlState}; Password=sample-check-marker", "FATAL", "FATAL", sqlState);

    private static Exception CreateFailure(string failureKind)
        => failureKind switch
        {
            "too-many-connections-53300" => CreatePostgresException("53300"),
            "auth-failed-28P01" => CreatePostgresException("28P01"),
            "connection-failure-08006" => CreatePostgresException("08006"),
            "cannot-connect-now-57P03" => CreatePostgresException("57P03"),
            "timeout" => new TimeoutException("Timed out; Password=sample-check-marker"),
            "npgsql-exception" => new NpgsqlException("Connection failed; Password=sample-check-marker"),
            "socket-exception" => new SocketException((int)SocketError.ConnectionRefused),
            "unexpected-invalid-operation" => new InvalidOperationException("Unexpected failure; Password=sample-check-marker"),
            "wrapped-53300" => new InvalidOperationException("EF wrapper; Password=sample-check-marker", CreatePostgresException("53300")),
            "aggregate-53300" => new AggregateException(new InvalidOperationException("other"), CreatePostgresException("53300")),
            _ => throw new ArgumentOutOfRangeException(nameof(failureKind), failureKind, "Unknown failure kind."),
        };
}
