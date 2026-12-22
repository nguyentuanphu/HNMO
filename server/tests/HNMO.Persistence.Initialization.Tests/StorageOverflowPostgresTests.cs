// <copyright file="StorageOverflowPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// Real-PostgreSQL verification for <see cref="IPlayerContext.SaveChangesWithFeatureStatesAsync"/>:
/// entity changes and <see cref="StorageOverflowRecoveryStore"/> feature-state mutations (including
/// <see cref="HnmoFeatureRow.ExpiresAtUtc"/>) commit together in one transaction or roll back together.
/// Runs when <c>HNMO_TEST_POSTGRES=1</c> is set.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class StorageOverflowPostgresTests
{
    private const string Login = "overflowpgtest";

    private PersistenceContextProvider _provider = null!;

    private GameConfiguration _configuration = null!;

    /// <summary>Creates the database from migrations and Season 6 initial data.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var recreate = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using (await recreate.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
        }

        this._provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await new VersionSeasonSix.DataInitialization(this._provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);

        var source = new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), this._provider);
        this._configuration = (GameConfiguration)await source.GetOwnerAsync().ConfigureAwait(false);
    }

    /// <summary>Resets the test account and recovery feature rows before each test.</summary>
    /// <returns>A task.</returns>
    [SetUp]
    public async Task ResetAccountAsync()
    {
        using var context = this._provider.CreateNewPlayerContext(this._configuration);
        if (await context.GetAccountByLoginNameAsync(Login).ConfigureAwait(false) is { } old)
        {
            await context.DeleteAsync(old).ConfigureAwait(false);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var account = context.CreateNew<Account>();
        account.LoginName = Login;
        account.PasswordHash = "hash";
        account.EMail = "before";
        account.Vault = context.CreateNew<ItemStorage>();
        await context.SaveChangesAsync().ConfigureAwait(false);

        var connStr = PersistenceContextProvider.ResolveConnectionString()!;
        new PostgresHnmoPlayerStateRowBackend(connStr).EnsureSchema();
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("DELETE FROM hnmo.player_feature_state WHERE feature = @f", conn);
        cmd.Parameters.AddWithValue("@f", StorageOverflowRecoveryStore.FeatureKey);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies that <see cref="IPlayerContext.SaveChangesWithFeatureStatesAsync"/> commits tracked entity changes
    /// and the recovery feature row (including <see cref="HnmoFeatureRow.ExpiresAtUtc"/>) in one PostgreSQL transaction.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SaveChangesWithFeatureStatesAsync_CommitsEntityAndRecoveryRowWithExpiryInOneTransactionAsync()
    {
        var connStr = PersistenceContextProvider.ResolveConnectionString()!;
        var backend = new PostgresHnmoPlayerStateRowBackend(connStr);
        var snapshot = new StorageOverflowItemSnapshot(
            Guid.NewGuid(),
            Group: 14,
            Number: 13,
            Level: 0,
            Durability: 1,
            HasSkill: false,
            SocketCount: 0,
            Serial: Guid.NewGuid(),
            PetExperience: 0,
            PentagramElement: 0,
            PentagramErrtels: null,
            StorePrice: null,
            StorePriceCoinTypeValue: null,
            StorePriceItemGroup: null,
            StorePriceItemNumber: null,
            Options: [],
            ItemSetGroups: [],
            SourceStorage: "Inventory",
            OriginalSlot: 12,
            MovedAtUtc: DateTime.UtcNow);

        var (row, _) = StorageOverflowRecoveryStore.BuildAppendRow(backend, Login, "PgChar", "Inventory", [snapshot]);
        var expiresAtUtc = new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        row = row with { ExpiresAtUtc = expiresAtUtc };

        using (var context = this._provider.CreateNewPlayerContext(this._configuration))
        {
            var account = (await context.GetAccountByLoginNameAsync(Login).ConfigureAwait(false))!;
            account.EMail = "after";
            var committed = await context.SaveChangesWithFeatureStatesAsync([row], []).ConfigureAwait(false);
            Assert.That(committed, Is.True);
        }

        using (var verifyContext = this._provider.CreateNewPlayerContext(this._configuration))
        {
            var reloadedAccount = (await verifyContext.GetAccountByLoginNameAsync(Login).ConfigureAwait(false))!;
            Assert.That(reloadedAccount.EMail, Is.EqualTo("after"));
        }

        var loadedRows = backend.LoadAll(StorageOverflowRecoveryStore.FeatureKey);
        Assert.Multiple(() =>
        {
            Assert.That(loadedRows.Count, Is.EqualTo(1));
            Assert.That(loadedRows[0].ScopeId, Is.EqualTo(row.ScopeId));
            Assert.That(loadedRows[0].ExpiresAtUtc, Is.EqualTo(expiresAtUtc));
        });
    }

    /// <summary>
    /// Verifies that when the feature-state upsert fails inside the PostgreSQL transaction, the tracked entity
    /// update is rolled back together with the feature-state write.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SaveChangesWithFeatureStatesAsync_RollsBackEntityAndFeatureStateTogetherOnFailureAsync()
    {
        var connStr = PersistenceContextProvider.ResolveConnectionString()!;
        var backend = new PostgresHnmoPlayerStateRowBackend(connStr);
        var scopeId = StorageOverflowRecoveryStore.BuildScopeKey(Login, "PgCharFail", "Inventory");
        var badRow = new HnmoFeatureRow(StorageOverflowRecoveryStore.FeatureKey, scopeId, "{not-valid-json", DateTime.UtcNow);

        using (var context = this._provider.CreateNewPlayerContext(this._configuration))
        {
            var account = (await context.GetAccountByLoginNameAsync(Login).ConfigureAwait(false))!;
            account.EMail = "should_rollback";
            Assert.ThrowsAsync<PostgresException>(async () =>
                await context.SaveChangesWithFeatureStatesAsync([badRow], []).ConfigureAwait(false));
        }

        using (var verifyContext = this._provider.CreateNewPlayerContext(this._configuration))
        {
            var reloadedAccount = (await verifyContext.GetAccountByLoginNameAsync(Login).ConfigureAwait(false))!;
            Assert.That(reloadedAccount.EMail, Is.EqualTo("before"));
        }

        Assert.That(backend.LoadAll(StorageOverflowRecoveryStore.FeatureKey), Is.Empty);
    }
}
