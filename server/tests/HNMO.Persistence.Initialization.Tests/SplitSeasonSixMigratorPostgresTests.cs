// <copyright file="SplitSeasonSixMigratorPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Persistence.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Real PostgreSQL integration tests for <see cref="SplitSeasonSixMigrator"/>,
/// gated by <c>HNMO_TEST_POSTGRES=1</c> (matching <see cref="PostgresBootstrapTests"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class SplitSeasonSixMigratorPostgresTests
{
    /// <summary>
    /// Verifies that an empty or S9-only source database (without <c>config."GameConfiguration"</c>)
    /// is skipped cleanly and never creates the target <c>hnmo_s6</c> database.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SkipsWhenSourceHasNoLegacyWorldAndNeverCreatesTargetAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        var (sourceConn, targetConn) = BuildIsolatedDatabasePair();
        try
        {
            await PostgresBootstrap.CreateDatabaseAsync(sourceConn, CancellationToken.None).ConfigureAwait(false);
            await using (var ef = new EntityDataContext { ConnectionStringOverride = sourceConn })
            {
                await ef.Database.MigrateAsync().ConfigureAwait(false);
            }

            await PostgresBootstrap.EnsureSharedSchemaAsync(sourceConn).ConfigureAwait(false);

            var result = await SplitSeasonSixMigrator.MigrateIfNeededAsync(
                new SplitSeasonSixMigrationOptions(
                    SourceConnectionString: sourceConn,
                    TargetConnectionString: targetConn,
                    SplitEnabled: true,
                    IsSeasonSixRealm: true)).ConfigureAwait(false);
            var targetExists = await DatabaseExistsAsync(targetConn).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(result.Outcome, Is.EqualTo(SplitMigrationOutcome.Skipped));
                Assert.That(result.SkipReason, Is.EqualTo(SplitSkipReason.NoLegacyWorld));
                Assert.That(targetExists, Is.False);
            });
        }
        finally
        {
            await DropDatabaseIfExistsAsync(targetConn).ConfigureAwait(false);
            await DropDatabaseIfExistsAsync(sourceConn).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Verifies full end-to-end split migration, filtering, verification ledger, idempotency,
    /// <c>in_progress</c>/<c>failed</c> fail-closed guards, and non-destructive rollback.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MigratesLegacyWorldVerifiesFiltersAndSupportsReversibleRollbackAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        var (sourceConn, targetConn) = BuildIsolatedDatabasePair();
        var tempSaveDir = Path.Combine(Path.GetTempPath(), "hnmo-split-pg-save-" + Guid.NewGuid().ToString("N"));
        try
        {
            await PostgresBootstrap.CreateDatabaseAsync(sourceConn, CancellationToken.None).ConfigureAwait(false);
            await using (var ef = new EntityDataContext { ConnectionStringOverride = sourceConn })
            {
                await ef.Database.MigrateAsync().ConfigureAwait(false);
            }

            await PostgresBootstrap.EnsureSharedSchemaAsync(sourceConn).ConfigureAwait(false);
            await SeedSampleLegacyRowsAsync(sourceConn).ConfigureAwait(false);

            Directory.CreateDirectory(tempSaveDir);
            File.WriteAllText(
                Path.Combine(tempSaveDir, "hnmo-state.json"),
                """{ "events": { "bc": true }, "s9Events": { "s9Only": true } }""");

            var firstRun = await SplitSeasonSixMigrator.MigrateIfNeededAsync(
                new SplitSeasonSixMigrationOptions(
                    SourceConnectionString: sourceConn,
                    TargetConnectionString: targetConn,
                    SplitEnabled: true,
                    IsSeasonSixRealm: true,
                    CopyChatLog: true,
                    SaveDirectory: tempSaveDir,
                    Logger: NullLogger.Instance)).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(firstRun.Outcome, Is.EqualTo(SplitMigrationOutcome.Migrated));
                Assert.That(firstRun.TablesCopied, Is.GreaterThan(0));
                Assert.That(firstRun.StateFileCopied, Is.True);
                Assert.That(File.Exists(Path.Combine(tempSaveDir, "hnmo-state.json")), Is.True);
                Assert.That(File.Exists(Path.Combine(tempSaveDir, "s6", "hnmo-state.json")), Is.True);
            });

            await using (var targetVerify = new NpgsqlConnection(targetConn))
            {
                await targetVerify.OpenAsync().ConfigureAwait(false);
                var sharedSettingsCount = await ScalarIntAsync(targetVerify, """SELECT COUNT(*) FROM hnmo.shared_plugin_setting;""").ConfigureAwait(false);
                var softDeleteCount = await ScalarIntAsync(targetVerify, """SELECT COUNT(*) FROM hnmo.player_feature_state WHERE feature = 'accounts.softDelete';""").ConfigureAwait(false);
                var activityCount = await ScalarIntAsync(targetVerify, """SELECT COUNT(*) FROM hnmo.player_feature_state WHERE feature = 'activityLog.entry';""").ConfigureAwait(false);
                var coinGrantCount = await ScalarIntAsync(targetVerify, """SELECT COUNT(*) FROM data."CashShopCoinGrant";""").ConfigureAwait(false);
                var openCoinGrantCount = await ScalarIntAsync(targetVerify, """SELECT COUNT(*) FROM data."CashShopCoinGrant" WHERE "AppliedAt" IS NULL;""").ConfigureAwait(false);
                var chatLogCount = await ScalarIntAsync(targetVerify, """SELECT COUNT(*) FROM hnmo.chat_log;""").ConfigureAwait(false);

                Assert.Multiple(() =>
                {
                    Assert.That(sharedSettingsCount, Is.Zero);
                    Assert.That(softDeleteCount, Is.Zero);
                    Assert.That(activityCount, Is.EqualTo(1));
                    Assert.That(coinGrantCount, Is.EqualTo(2), "Both daily VIP coins, so that neither can be claimed again; never the host's own grant.");
                    Assert.That(openCoinGrantCount, Is.Zero, "The shared database pays the open one.");
                    Assert.That(chatLogCount, Is.EqualTo(1));
                });

                // Confirm chat_log sequence was synced beyond the copied explicit id (42).
                await using var insertChat = targetVerify.CreateCommand();
                insertChat.CommandText = """
                    INSERT INTO hnmo.chat_log (time_utc, server_id, map_name, sender, account_id, kind, receiver, text)
                    VALUES (now(), 0, 'Lorencia', 'tester', gen_random_uuid(), 0, NULL, 'after-copy')
                    RETURNING id;
                    """;
                var nextId = Convert.ToInt64(await insertChat.ExecuteScalarAsync().ConfigureAwait(false));
                Assert.That(nextId, Is.GreaterThan(42));
            }

            // Second run skips cleanly with AlreadyCompleted.
            var secondRun = await SplitSeasonSixMigrator.MigrateIfNeededAsync(
                new SplitSeasonSixMigrationOptions(
                    SourceConnectionString: sourceConn,
                    TargetConnectionString: targetConn,
                    SplitEnabled: true,
                    IsSeasonSixRealm: true)).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(secondRun.Outcome, Is.EqualTo(SplitMigrationOutcome.Skipped));
                Assert.That(secondRun.SkipReason, Is.EqualTo(SplitSkipReason.AlreadyCompleted));
            });

            // Rollback marks rolled_back and preserves hnmo_s6 and hnmo data.
            var rollback = await SplitSeasonSixMigrator.RollbackAsync(sourceConn, targetConn, NullLogger.Instance).ConfigureAwait(false);
            var targetStillExists = await DatabaseExistsAsync(targetConn).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(rollback.RolledBack, Is.True);
                Assert.That(rollback.PreviousStatus, Is.EqualTo(SplitSeasonSixMigrator.StatusCompleted));
                Assert.That(rollback.TargetDatabasePreserved, Is.True);
                Assert.That(targetStillExists, Is.True);
            });

            // Re-running after rollback against the still-populated hnmo_s6 fails closed.
            Assert.ThrowsAsync<InvalidOperationException>(() =>
                SplitSeasonSixMigrator.MigrateIfNeededAsync(
                    new SplitSeasonSixMigrationOptions(
                        SourceConnectionString: sourceConn,
                        TargetConnectionString: targetConn,
                        SplitEnabled: true,
                        IsSeasonSixRealm: true)));

            // Force status to in_progress and failed to confirm fail-closed guards.
            await SetLedgerStatusAsync(sourceConn, SplitSeasonSixMigrator.StatusInProgress).ConfigureAwait(false);
            Assert.ThrowsAsync<InvalidOperationException>(() =>
                SplitSeasonSixMigrator.MigrateIfNeededAsync(
                    new SplitSeasonSixMigrationOptions(
                        SourceConnectionString: sourceConn,
                        TargetConnectionString: targetConn,
                        SplitEnabled: true,
                        IsSeasonSixRealm: true)));

            await SetLedgerStatusAsync(sourceConn, SplitSeasonSixMigrator.StatusFailed).ConfigureAwait(false);
            Assert.ThrowsAsync<InvalidOperationException>(() =>
                SplitSeasonSixMigrator.MigrateIfNeededAsync(
                    new SplitSeasonSixMigrationOptions(
                        SourceConnectionString: sourceConn,
                        TargetConnectionString: targetConn,
                        SplitEnabled: true,
                        IsSeasonSixRealm: true,
                        AllowRetryFailed: false)));
        }
        finally
        {
            if (Directory.Exists(tempSaveDir))
            {
                Directory.Delete(tempSaveDir, recursive: true);
            }

            await DropDatabaseIfExistsAsync(targetConn).ConfigureAwait(false);
            await DropDatabaseIfExistsAsync(sourceConn).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Simulates a 1.0.8 database that already created <c>hnmo.one_time_job</c> and <c>data."HnmoArenaAccount"</c>
    /// before bootstrap, then runs <see cref="PostgresBootstrap.EnsureSharedSchemaAsync(string, CancellationToken)"/> and splits Season 6.3.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Upgrades108DatabaseWithPreExistingSharedTablesAndMigratesSplitSeasonSixAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        var (sourceConn, targetConn) = BuildIsolatedDatabasePair();
        try
        {
            await PostgresBootstrap.CreateDatabaseAsync(sourceConn, CancellationToken.None).ConfigureAwait(false);
            await using (var ef = new EntityDataContext { ConnectionStringOverride = sourceConn })
            {
                await ef.Database.MigrateAsync().ConfigureAwait(false);
            }

            await using (var preConn = new NpgsqlConnection(sourceConn))
            {
                await preConn.OpenAsync().ConfigureAwait(false);
                await using var preCmd = preConn.CreateCommand();
                preCmd.CommandText = PostgresArenaShared.SchemaSql + Environment.NewLine + PostgresMissedWelcomeCoins.SchemaSql + """
                    INSERT INTO data."HnmoArenaAccount" ("Login", "Points") VALUES ('legacy1', 55);
                    INSERT INTO hnmo.one_time_job (name, done_utc) VALUES ('welcome.missed.coins', now());
                    """;
                await preCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            PostgresBootstrap.InvalidateSharedSchemaCache(sourceConn);
            await PostgresBootstrap.EnsureSharedSchemaAsync(sourceConn).ConfigureAwait(false);
            await SeedSampleLegacyRowsAsync(sourceConn).ConfigureAwait(false);

            await using (var auctionSeed = new NpgsqlConnection(sourceConn))
            {
                await auctionSeed.OpenAsync().ConfigureAwait(false);
                await using var cmd = auctionSeed.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO hnmo.item_auctions (id, seller_login, seller_character, item_json, currency, start_price, current_bid, bid_count, created_at_utc, ends_at_utc, status)
                    VALUES ('auc-1', 'legacy1', 'Hero', '{"serial":"11111111-1111-1111-1111-111111111111"}'::jsonb, 0, 100, 120, 1, now(), now() + interval '1 day', 0);
                    INSERT INTO hnmo.item_auction_bids (id, auction_id, bidder_login, bidder_character, amount, placed_at_utc)
                    VALUES ('bid-1', 'auc-1', 'buyer1', 'Buyer', 120, now());
                    """;
                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            var moved = await SplitSeasonSixMigrator.MigrateIfNeededAsync(
                new SplitSeasonSixMigrationOptions(
                    SourceConnectionString: sourceConn,
                    TargetConnectionString: targetConn,
                    SplitEnabled: true,
                    IsSeasonSixRealm: true,
                    Logger: NullLogger.Instance)).ConfigureAwait(false);

            Assert.That(moved.Outcome, Is.EqualTo(SplitMigrationOutcome.Migrated));

            await using var targetVerify = new NpgsqlConnection(targetConn);
            await targetVerify.OpenAsync().ConfigureAwait(false);
            Assert.Multiple(async () =>
            {
                Assert.That(await ScalarIntAsync(targetVerify, "SELECT COUNT(*) FROM hnmo.item_auctions;").ConfigureAwait(false), Is.EqualTo(1));
                Assert.That(await ScalarIntAsync(targetVerify, "SELECT COUNT(*) FROM hnmo.item_auction_bids;").ConfigureAwait(false), Is.EqualTo(1));
                Assert.That(await ScalarIntAsync(targetVerify, "SELECT COUNT(*) FROM hnmo.item_auction_deliveries;").ConfigureAwait(false), Is.Zero);
                Assert.That(await ScalarIntAsync(targetVerify, "SELECT COUNT(*) FROM hnmo.item_auction_payouts;").ConfigureAwait(false), Is.Zero);
            });
        }
        finally
        {
            await DropDatabaseIfExistsAsync(targetConn).ConfigureAwait(false);
            await DropDatabaseIfExistsAsync(sourceConn).ConfigureAwait(false);
        }
    }

    internal static (string SourceConn, string TargetConn) BuildIsolatedDatabasePair()
    {
        if (!ConnectionConfigurator.IsInitialized)
        {
            ConnectionConfigurator.Initialize(new ConfigFileDatabaseConnectionStringProvider());
        }

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var baseConn = PersistenceContextProvider.ResolveConnectionString()!;
        var sourceConn = new NpgsqlConnectionStringBuilder(baseConn) { Database = $"hnmo_split_src_{suffix}", Pooling = false }.ConnectionString;
        var targetConn = new NpgsqlConnectionStringBuilder(baseConn) { Database = $"hnmo_split_src_{suffix}_s6", Pooling = false }.ConnectionString;
        return (sourceConn, targetConn);
    }

    internal static async Task SeedSampleLegacyRowsAsync(string sourceConn)
    {
        await using var conn = new NpgsqlConnection(sourceConn);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO config."GameConfiguration" (
                "Id", "AncientDropLevelBonus", "AreaSkillHitsPlayer", "ClampMoneyOnPickup",
                "DamagePerOneItemDurability", "DamagePerOnePetDurability", "ExcellentDropLevelBonus",
                "ExperienceRate", "HitsPerOneItemDurability", "InfoRange", "LetterSendPrice",
                "MasterExperienceRate", "MaximumCharactersPerAccount", "MaximumInventoryMoney",
                "MaximumItemOptionLevelDrop", "MaximumLetters", "MaximumLevel", "MaximumMasterLevel",
                "MaximumPartySize", "MaximumPasswordLength", "MaximumVaultMoney",
                "MinimumMonsterLevelForMasterExperience", "PreventExperienceOverflow",
                "RecoveryInterval", "ShouldDropMoney")
            VALUES (
                '00000000-0000-0000-0000-000000000001', 0, false, false,
                0, 0, 0,
                1, 1, 12, 0,
                1, 5, 2000000000,
                3, 50, 400, 200,
                5, 20, 2000000000,
                95, false,
                3000, true);
            INSERT INTO data."Account" (
                "Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate",
                "State", "TimeZone", "VaultPassword", "IsVaultExtended", "ChatBanUntil",
                "IsTemplate", "IsBot", "IsNetworkObservationActive", "WCoinC", "WCoinP", "GoblinPoints")
            VALUES (
                '00000000-0000-0000-0000-000000000010', 'legacy1', 'hash', '', 'a@example.test', now(),
                0, 0, '', false, NULL,
                false, false, false, 120, 30, 50);
            INSERT INTO data."CashShopCoinGrant" ("Id", "AccountId", "Amount", "AppliedAt", "CoinType", "CreatedAt", "GrantedBy", "Reason", "Reference")
            VALUES
                ('00000000-0000-0000-0000-000000000101', '00000000-0000-0000-0000-000000000010', 10, NULL, 0, now(), 'VIP', 'daily', 'vipdaily:1'),
                ('00000000-0000-0000-0000-000000000102', '00000000-0000-0000-0000-000000000010', 10, now(), 0, now(), 'VIP', 'applied', 'vipdaily:2'),
                ('00000000-0000-0000-0000-000000000103', '00000000-0000-0000-0000-000000000010', 10, NULL, 0, now(), 'Admin', 'other', 'manual:1');
            INSERT INTO hnmo.shared_plugin_setting (type_id, is_active, custom_configuration, updated_utc)
            VALUES ('00000000-0000-0000-0000-000000000201', true, NULL, now());
            INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc, expires_at_utc)
            VALUES
                ('accounts.softDelete', 'legacy1', '{}'::jsonb, now(), NULL),
                ('activityLog.entry', 'evt1', '{}'::jsonb, now(), NULL);
            INSERT INTO hnmo.chat_log (id, time_utc, server_id, map_name, sender, account_id, kind, receiver, text)
            VALUES (42, now(), 0, 'Lorencia', 'legacy1', '00000000-0000-0000-0000-000000000010', 0, NULL, 'hello');
            """;
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    internal static async Task SetLedgerStatusAsync(string sourceConn, string status)
    {
        await using var conn = new NpgsqlConnection(sourceConn);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE hnmo.hnmo_split_migration SET status = @status, updated_at_utc = now() WHERE migration_id = @id;";
        cmd.Parameters.AddWithValue("status", status);
        cmd.Parameters.AddWithValue("id", SplitSeasonSixMigrator.MigrationId);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    internal static async Task<int> ScalarIntAsync(NpgsqlConnection conn, string sql)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false));
    }

    internal static async Task<bool> DatabaseExistsAsync(string connStr)
    {
        var builder = new NpgsqlConnectionStringBuilder(connStr);
        var targetName = builder.Database!;
        var (maintenance, _) = PostgresBootstrap.BuildCreateDatabaseCommand(connStr);
        await using var conn = new NpgsqlConnection(maintenance);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @name);";
        cmd.Parameters.AddWithValue("name", targetName);
        return await cmd.ExecuteScalarAsync().ConfigureAwait(false) is true;
    }

    internal static async Task DropDatabaseIfExistsAsync(string connStr)
    {
        NpgsqlConnection.ClearAllPools();
        var builder = new NpgsqlConnectionStringBuilder(connStr);
        var targetName = builder.Database!;
        var (maintenance, _) = PostgresBootstrap.BuildCreateDatabaseCommand(connStr);
        await using var conn = new NpgsqlConnection(maintenance);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"DROP DATABASE IF EXISTS \"{targetName.Replace("\"", "\"\"", StringComparison.Ordinal)}\" WITH (FORCE);";
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
