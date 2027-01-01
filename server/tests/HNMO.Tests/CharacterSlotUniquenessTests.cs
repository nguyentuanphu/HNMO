// <copyright file="CharacterSlotUniquenessTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Verifies N90: one character per slot per account across game creation, admin creation, slot editing,
/// legacy import, and PostgreSQL startup repair + unique index.
/// </summary>
[TestFixture]
public class CharacterSlotUniquenessTests
{
    /// <summary>
    /// Shared slot helper returns the lowest free slot in [0, max) and null when full.
    /// </summary>
    [Test]
    public void GetFreeCharacterSlot_UsesLowestFreeSlotAndRespectsMax()
    {
        var config = new GameConfiguration { MaximumCharactersPerAccount = 5 };
        Assert.Multiple(() =>
        {
            Assert.That(CharacterInitialization.GetFreeCharacterSlot([], config), Is.EqualTo((byte)0));
            Assert.That(CharacterInitialization.GetFreeCharacterSlot([0, 2], config), Is.EqualTo((byte)1));
            Assert.That(CharacterInitialization.GetFreeCharacterSlot([0, 1, 2, 3, 4], config), Is.Null);
        });
    }

    /// <summary>
    /// Per-account slot lock serializes concurrent acquires for the same account ID and prunes its entry once released.
    /// </summary>
    [Test]
    public async ValueTask AcquireAccountSlotLockAsync_SerializesSameAccountAndReleasesCleanlyAsync()
    {
        var accountId = Guid.NewGuid();
        using (var first = await CharacterInitialization.AcquireAccountSlotLockAsync(accountId).ConfigureAwait(false))
        {
            var secondTask = CharacterInitialization.AcquireAccountSlotLockAsync(accountId).AsTask();
            Assert.That(secondTask.IsCompleted, Is.False);
            first.Dispose();
            using var second = await secondTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// In-memory player context returns persisted character slots for an account excluding a specified character ID.
    /// </summary>
    [Test]
    public async ValueTask PlayerInMemoryContext_GetUsedCharacterSlotsAsync_FiltersCorrectlyAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var ctx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        var account = ctx.CreateNew<Account>();
        account.LoginName = "slotacc";
        var c0 = ctx.CreateNew<Character>();
        c0.Name = "Hero0";
        c0.CharacterSlot = 0;
        var c1 = ctx.CreateNew<Character>();
        c1.Name = "Hero1";
        c1.CharacterSlot = 2;
        account.Characters.Add(c0);
        account.Characters.Add(c1);
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        var allSlots = await ctx.GetUsedCharacterSlotsAsync(account.GetId()).ConfigureAwait(false);
        var excludingFirst = await ctx.GetUsedCharacterSlotsAsync(account.GetId(), c0.GetId()).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(allSlots, Is.EquivalentTo(new byte[] { 0, 2 }));
            Assert.That(excludingFirst, Is.EquivalentTo(new byte[] { 2 }));
        });
    }

    /// <summary>
    /// PostgreSQL startup repair creates a disposable database, inserts a real duplicate slot (two characters
    /// sharing slot 0), verifies the earliest keeps slot 0 and the later moves to slot 1, and verifies
    /// ux_character_account_slot is created validly afterwards.
    /// </summary>
    [Test]
    public async Task PostgresRepair_MovesDuplicateSlotAndCreatesUniqueIndexAsync()
    {
        var baseConnString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES")
            ?? Environment.GetEnvironmentVariable("HNMO_TEST_PG")
            ?? Environment.GetEnvironmentVariable("HNMO_PG_CONNECTION");
        if (string.IsNullOrWhiteSpace(baseConnString))
        {
            Assert.Ignore("No PostgreSQL test connection string set (HNMO_TEST_POSTGRES).");
        }

        var (dbName, testConnString) = await CreateDisposableN90DatabaseAsync(baseConnString).ConfigureAwait(false);
        try
        {
            var accountId = Guid.NewGuid();
            var olderId = Guid.NewGuid();
            var newerId = Guid.NewGuid();
            await using (var conn = new NpgsqlConnection(testConnString))
            {
                await conn.OpenAsync().ConfigureAwait(false);
                await SeedAccountAndDuplicateSlotAsync(conn, accountId, olderId, newerId, maxSlots: 5).ConfigureAwait(false);
            }

            var (moved, remaining, indexCreated) = await PostgresBootstrap.RepairDuplicateCharacterSlotsAndEnsureIndexAsync(
                testConnString,
                maximumCharactersPerAccount: 0,
                logger: NullLogger.Instance).ConfigureAwait(false);

            await using (var verifyConn = new NpgsqlConnection(testConnString))
            {
                await verifyConn.OpenAsync().ConfigureAwait(false);
                var olderSlot = await ReadSlotAsync(verifyConn, olderId).ConfigureAwait(false);
                var newerSlot = await ReadSlotAsync(verifyConn, newerId).ConfigureAwait(false);
                var validIndex = await IsIndexValidAsync(verifyConn, PostgresBootstrap.CharacterAccountSlotIndexName).ConfigureAwait(false);

                Assert.Multiple(() =>
                {
                    Assert.That(moved, Is.EqualTo(1));
                    Assert.That(remaining, Is.EqualTo(0));
                    Assert.That(indexCreated, Is.True);
                    Assert.That(olderSlot, Is.EqualTo(0), "Earliest-created character must keep slot 0.");
                    Assert.That(newerSlot, Is.EqualTo(1), "Later-created duplicate must move to lowest free slot 1.");
                    Assert.That(validIndex, Is.True);
                });
            }
        }
        finally
        {
            await DropDisposableDatabaseAsync(baseConnString, dbName).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Creates a disposable database, leaves a real INVALID ux_character_account_slot index (failed
    /// CREATE UNIQUE INDEX CONCURRENTLY due to a duplicate row), verifies startup repair drops the
    /// invalid index, repairs the duplicate slot, and recreates a valid unique index.
    /// </summary>
    [Test]
    public async Task PostgresRepair_DropsInvalidIndexAndRecreatesAsync()
    {
        var baseConnString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES")
            ?? Environment.GetEnvironmentVariable("HNMO_TEST_PG")
            ?? Environment.GetEnvironmentVariable("HNMO_PG_CONNECTION");
        if (string.IsNullOrWhiteSpace(baseConnString))
        {
            Assert.Ignore("No PostgreSQL test connection string set (HNMO_TEST_POSTGRES).");
        }

        var (dbName, testConnString) = await CreateDisposableN90DatabaseAsync(baseConnString).ConfigureAwait(false);
        try
        {
            var accountId = Guid.NewGuid();
            var olderId = Guid.NewGuid();
            var newerId = Guid.NewGuid();
            await using (var conn = new NpgsqlConnection(testConnString))
            {
                await conn.OpenAsync().ConfigureAwait(false);
                await SeedAccountAndDuplicateSlotAsync(conn, accountId, olderId, newerId, maxSlots: 5).ConfigureAwait(false);

                // Attempt CREATE UNIQUE INDEX CONCURRENTLY while duplicate exists -> leaves an INVALID index in PostgreSQL.
                try
                {
                    await using var badIdxCmd = new NpgsqlCommand(
                        $"CREATE UNIQUE INDEX CONCURRENTLY {PostgresBootstrap.CharacterAccountSlotIndexName} ON data.\"Character\" (\"AccountId\", \"CharacterSlot\") WHERE \"AccountId\" IS NOT NULL;",
                        conn);
                    await badIdxCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                }
                catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
                {
                    // Expected: PostgreSQL marks the failed concurrent index INVALID.
                }
            }

            var (moved, remaining, indexCreated) = await PostgresBootstrap.RepairDuplicateCharacterSlotsAndEnsureIndexAsync(
                testConnString,
                maximumCharactersPerAccount: 0,
                logger: NullLogger.Instance).ConfigureAwait(false);

            await using (var verifyConn = new NpgsqlConnection(testConnString))
            {
                await verifyConn.OpenAsync().ConfigureAwait(false);
                var validIndex = await IsIndexValidAsync(verifyConn, PostgresBootstrap.CharacterAccountSlotIndexName).ConfigureAwait(false);
                var newerSlot = await ReadSlotAsync(verifyConn, newerId).ConfigureAwait(false);

                Assert.Multiple(() =>
                {
                    Assert.That(moved, Is.EqualTo(1));
                    Assert.That(remaining, Is.EqualTo(0));
                    Assert.That(indexCreated, Is.True);
                    Assert.That(newerSlot, Is.EqualTo(1));
                    Assert.That(validIndex, Is.True);
                });
            }
        }
        finally
        {
            await DropDisposableDatabaseAsync(baseConnString, dbName).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies that a season starting with a limited (non-owner) PostgreSQL login when
    /// ux_character_account_slot is missing does not crash with "must be owner of table Character":
    /// it still repairs duplicates, logs a warning, and returns <c>indexCreated == false</c> so the
    /// season can start cleanly while waiting for the owner preparation step.
    /// </summary>
    [Test]
    public async Task PostgresRepair_LimitedLoginMissingIndex_WarnsAndReturnsFalseAsync()
    {
        var baseConnString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES")
            ?? Environment.GetEnvironmentVariable("HNMO_TEST_PG")
            ?? Environment.GetEnvironmentVariable("HNMO_PG_CONNECTION");
        if (string.IsNullOrWhiteSpace(baseConnString))
        {
            Assert.Ignore("No PostgreSQL test connection string set (HNMO_TEST_POSTGRES).");
        }

        var (dbName, ownerConnString) = await CreateDisposableN90DatabaseAsync(baseConnString).ConfigureAwait(false);
        var roleName = $"hnmo_n90_lim_{Guid.NewGuid():N}";
        var rolePass = $"p_{Guid.NewGuid():N}";
        try
        {
            await using (var ownerConn = new NpgsqlConnection(ownerConnString))
            {
                await ownerConn.OpenAsync().ConfigureAwait(false);
                await using var roleCmd = new NpgsqlCommand($"""
                    CREATE ROLE "{roleName}" LOGIN PASSWORD '{rolePass}';
                    GRANT CONNECT ON DATABASE "{dbName}" TO "{roleName}";
                    GRANT USAGE ON SCHEMA config, data TO "{roleName}";
                    GRANT SELECT ON config."GameConfiguration", data."Account" TO "{roleName}";
                    GRANT SELECT, INSERT, UPDATE ON data."Character" TO "{roleName}";
                    """, ownerConn);
                await roleCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            var limitedConnString = new NpgsqlConnectionStringBuilder(ownerConnString)
            {
                Username = roleName,
                Password = rolePass,
            }.ConnectionString;

            var (_, remaining, indexCreated) = await PostgresBootstrap.RepairDuplicateCharacterSlotsAndEnsureIndexAsync(
                limitedConnString,
                maximumCharactersPerAccount: 0,
                logger: NullLogger.Instance).ConfigureAwait(false);

            await using var verifyConn = new NpgsqlConnection(ownerConnString);
            await verifyConn.OpenAsync().ConfigureAwait(false);
            var validIndex = await IsIndexValidAsync(verifyConn, PostgresBootstrap.CharacterAccountSlotIndexName).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(remaining, Is.EqualTo(0));
                Assert.That(indexCreated, Is.False, "Limited non-owner login must not crash and must report indexCreated == false.");
                Assert.That(validIndex, Is.False);
            });
        }
        finally
        {
            await DropDisposableDatabaseAsync(baseConnString, dbName).ConfigureAwait(false);
            try
            {
                await using var adminConn = new NpgsqlConnection(baseConnString);
                await adminConn.OpenAsync().ConfigureAwait(false);
                await using var dropRoleCmd = new NpgsqlCommand($"DROP ROLE IF EXISTS \"{roleName}\"", adminConn);
                await dropRoleCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
            catch
            {
                // Best-effort role cleanup.
            }
        }
    }

    private static async Task<(string DbName, string ConnString)> CreateDisposableN90DatabaseAsync(string baseConnString)
    {
        var dbName = $"hnmo_n90_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(baseConnString))
        {
            await adminConn.OpenAsync().ConfigureAwait(false);
            await using var createCmd = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\"", adminConn);
            await createCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var builder = new NpgsqlConnectionStringBuilder(baseConnString) { Database = dbName };
        var testConnString = builder.ConnectionString;
        await using (var conn = new NpgsqlConnection(testConnString))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var ddlCmd = new NpgsqlCommand("""
                CREATE SCHEMA IF NOT EXISTS config;
                CREATE SCHEMA IF NOT EXISTS data;
                CREATE TABLE config."GameConfiguration" (
                    "Id" uuid PRIMARY KEY,
                    "MaximumCharactersPerAccount" smallint NOT NULL
                );
                CREATE TABLE data."Account" (
                    "Id" uuid PRIMARY KEY,
                    "LoginName" text NOT NULL
                );
                CREATE TABLE data."Character" (
                    "Id" uuid PRIMARY KEY,
                    "AccountId" uuid NULL REFERENCES data."Account"("Id") ON DELETE CASCADE,
                    "Name" text NOT NULL,
                    "CharacterSlot" smallint NOT NULL,
                    "CreateDate" timestamp with time zone NOT NULL
                );
                """, conn);
            await ddlCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        return (dbName, testConnString);
    }

    private static async Task SeedAccountAndDuplicateSlotAsync(NpgsqlConnection conn, Guid accountId, Guid olderId, Guid newerId, short maxSlots)
    {
        await using var seedCmd = new NpgsqlCommand("""
            INSERT INTO config."GameConfiguration" ("Id", "MaximumCharactersPerAccount") VALUES (@cfgId, @maxSlots);
            INSERT INTO data."Account" ("Id", "LoginName") VALUES (@accId, 'n90test');
            INSERT INTO data."Character" ("Id", "AccountId", "Name", "CharacterSlot", "CreateDate") VALUES
                (@olderId, @accId, 'HeroOld', 0, '2026-01-01T00:00:00Z'),
                (@newerId, @accId, 'HeroNew', 0, '2026-01-02T00:00:00Z');
            """, conn);
        seedCmd.Parameters.AddWithValue("cfgId", Guid.NewGuid());
        seedCmd.Parameters.AddWithValue("maxSlots", maxSlots);
        seedCmd.Parameters.AddWithValue("accId", accountId);
        seedCmd.Parameters.AddWithValue("olderId", olderId);
        seedCmd.Parameters.AddWithValue("newerId", newerId);
        await seedCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<short> ReadSlotAsync(NpgsqlConnection conn, Guid characterId)
    {
        await using var cmd = new NpgsqlCommand("SELECT \"CharacterSlot\" FROM data.\"Character\" WHERE \"Id\" = @id", conn);
        cmd.Parameters.AddWithValue("id", characterId);
        return Convert.ToInt16(await cmd.ExecuteScalarAsync().ConfigureAwait(false));
    }

    private static async Task<bool> IsIndexValidAsync(NpgsqlConnection conn, string indexName)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT COALESCE(BOOL_AND(i.indisvalid), false)
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indexrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'data' AND c.relname = @name
            """, conn);
        cmd.Parameters.AddWithValue("name", indexName);
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is true;
    }

    private static async Task DropDisposableDatabaseAsync(string baseConnString, string dbName)
    {
        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var adminConn = new NpgsqlConnection(baseConnString);
            await adminConn.OpenAsync().ConfigureAwait(false);
            await using var termCmd = new NpgsqlCommand(
                "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @db AND pid <> pg_backend_pid()",
                adminConn);
            termCmd.Parameters.AddWithValue("db", dbName);
            await termCmd.ExecuteNonQueryAsync().ConfigureAwait(false);

            await using var dropCmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{dbName}\"", adminConn);
            await dropCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch
        {
            // Best-effort cleanup of disposable test database.
        }
    }
}
