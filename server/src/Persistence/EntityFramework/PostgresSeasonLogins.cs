// <copyright file="PostgresSeasonLogins.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// Provisions, grants, and verifies per-season PostgreSQL logins (<c>hnmo_s6</c>, <c>hnmo_s9</c>, <c>hnmo_arena</c>,
/// <c>hnmo_classic</c>, <c>hnmo_shared</c>) using <c>SCRAM-SHA-256</c> verifiers and least-privilege grants, with
/// automatic fallback to the host login on external PostgreSQL servers lacking <c>CREATEROLE</c> or on grant/check failures.
/// </summary>
internal static class PostgresSeasonLogins
{
    private const long SeasonLoginsAdvisoryLockKey = 0x484E4D4F5F534C4CL;
    private static readonly SemaphoreSlim PrepareGate = new(1, 1);

    private static readonly string[] SharedRuntimeTablesReadWrite =
    [
        "hnmo.player_feature_state",
        "hnmo.archived_feature_state",
        "hnmo.chat_log",
        "hnmo.item_origin",
        "hnmo.item_trace_event",
        "hnmo.item_trace_meta",
        "data.\"GiftItemTag\"",
        "data.\"GmCommandLog\"",
        "hnmo.item_auctions",
        "hnmo.item_auction_bids",
        "hnmo.item_auction_deliveries",
        "hnmo.item_auction_payouts",
        "public.hnmo_login_ticket",
        "data.\"HnmoArenaAccount\"",
        "data.\"HnmoArenaSchedule\"",
        "data.\"HnmoArenaGuildXp\"",
        "data.\"HnmoArenaGuildMember\"",
        "data.\"HnmoOnlinePlayer\"",
        "data.\"HnmoLicensedLogin\"",
        "data.\"HnmoSeasonLogin\"",
        "data.\"HnmoCrossWhisper\"",
        "admin.\"AdminUser\"",
        "admin.\"ApiKey\"",
        "admin.\"AdminAuditEntry\"",
        "admin.\"Role\"",
        "admin.\"RoleGrant\"",
        "admin.\"UserRole\"",
        "admin.\"KeyRole\"",
        "admin.\"AdminUserExternalLogin\"",
    ];

    private static readonly string[] SharedRuntimeTablesInsertUpdate =
    [
        "data.\"Account\"",
        "data.\"CashShopCoinGrant\"",
        "hnmo.one_time_job",
    ];

    private static readonly string[] SharedRuntimeTablesReadOnly =
    [
        "hnmo.shared_plugin_setting",
        "hnmo.hnmo_split_migration",
        "hnmo.hnmo_split_migration_check",
        "admin.\"__EFMigrationsHistory\"",
        "public.\"__EFMigrationsHistory\"",
    ];

    private static readonly (string Table, string Column)[] SharedAccountVerifiedColumns =
    [
        ("data.\"Account\"", "WCoinC"),
        ("data.\"Account\"", "WCoinP"),
        ("data.\"Account\"", "GoblinPoints"),
        ("data.\"Account\"", "State"),
        ("data.\"Account\"", "PasswordHash"),
        ("data.\"Account\"", "LanguageIsoCode"),
        ("data.\"Account\"", "VaultPassword"),
    ];

    private static readonly string[] SeasonWorldSchemas =
    [
        "data",
        "config",
        "friend",
        "guild",
        "hnmo",
        "admin",
        "public",
    ];

    /// <summary>Outcome of preparing and verifying a runtime login for one launched process.</summary>
    /// <param name="UseScopedLogin">Whether the process should run under <paramref name="RoleName"/> and <paramref name="Password"/>.</param>
    /// <param name="RoleName">The scoped role name when <paramref name="UseScopedLogin"/> is true.</param>
    /// <param name="Password">The plaintext password stored in <c>save/keys/db-logins.dat</c> when <paramref name="UseScopedLogin"/> is true.</param>
    /// <param name="SkippedNoCreateRole">Whether the owner login lacked <c>CREATEROLE</c>/<c>SUPERUSER</c> (external PostgreSQL: keep today's logins without error).</param>
    /// <param name="FallbackReasonEn">Plain English reason if a fallback to today's logins occurred unexpectedly.</param>
    /// <param name="FallbackReasonVi">Plain Vietnamese reason if a fallback to today's logins occurred unexpectedly.</param>
    internal sealed record PrepareOutcome(
        bool UseScopedLogin,
        string? RoleName,
        string? Password,
        bool SkippedNoCreateRole,
        string? FallbackReasonEn = null,
        string? FallbackReasonVi = null);

    /// <summary>Checks whether the connected login holds <c>rolsuper</c> or <c>rolcreaterole</c>.</summary>
    /// <param name="ownerConnectionString">Owner PostgreSQL connection string.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when the login can create/manage roles.</returns>
    public static async Task<bool> CanCreateRolesAsync(string ownerConnectionString, CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(WithPoolingDisabled(ownerConnectionString));
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = current_user AND (rolsuper OR rolcreaterole));";
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>
    /// Ensures all five runtime roles exist with machine-bound stored passwords, applies database/schema/table/sequence/default
    /// grants across existing host databases, and verifies every required privilege by connecting as <paramref name="targetRole"/>.
    /// Never logs or embeds plaintext secrets in SQL.
    /// </summary>
    /// <param name="ownerConnectionString">Owner connection string targeting any reachable database on the PostgreSQL instance (e.g., <c>postgres</c> or shared DB).</param>
    /// <param name="sharedDatabase">Name of the shared database (typically <c>hnmo</c>).</param>
    /// <param name="saveDirectory">Host <c>save/</c> directory holding <c>keys/db-logins.dat</c>.</param>
    /// <param name="targetRole">The role to verify for the process being launched.</param>
    /// <param name="targetDatabase">The database the launched process uses as its own DB (may equal <paramref name="sharedDatabase"/> for unsplit <c>s6</c> or Shared Host).</param>
    /// <param name="splitSeasonSix">Whether Season 6.3 runs on its own split database (<c>_s6</c>).</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome specifying whether <paramref name="targetRole"/> can be used or why fallback applied.</returns>
    public static async Task<PrepareOutcome> PrepareAndVerifyForLaunchAsync(
        string ownerConnectionString,
        string sharedDatabase,
        string saveDirectory,
        string targetRole,
        string targetDatabase,
        bool splitSeasonSix,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerConnectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(sharedDatabase);
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRole);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDatabase);

        var gateAcquired = false;
        try
        {
            await PrepareGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            gateAcquired = true;

            await using var ownerConn = new NpgsqlConnection(WithPoolingDisabled(ownerConnectionString, databaseOverride: sharedDatabase));
            await ownerConn.OpenAsync(cancellationToken).ConfigureAwait(false);

            var lockAcquired = false;
            await using (var lockCmd = ownerConn.CreateCommand())
            {
                lockCmd.CommandText = "SELECT pg_advisory_lock(@key);";
                lockCmd.Parameters.AddWithValue("key", SeasonLoginsAdvisoryLockKey);
                await lockCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                lockAcquired = true;
            }

            var seasonLabel = SeasonDatabaseLogins.DisplaySeasonName(targetRole);
            try
            {
                string? ownerRole;
                await using (var capCmd = ownerConn.CreateCommand())
                {
                    capCmd.CommandText = "SELECT current_user::text FROM pg_roles WHERE rolname = current_user AND (rolsuper OR rolcreaterole);";
                    ownerRole = await capCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
                    if (string.IsNullOrWhiteSpace(ownerRole))
                    {
                        logger?.LogInformation("Database login '{User}' cannot create roles (external PostgreSQL without CREATEROLE); keeping existing database logins.", ownerConn.UserName ?? "current");
                        return new PrepareOutcome(
                            false,
                            null,
                            null,
                            SkippedNoCreateRole: true,
                            FallbackReasonEn: "The configured PostgreSQL user cannot create roles on this server, so all seasons are starting with the host login as before.",
                            FallbackReasonVi: "Tài khoản PostgreSQL hiện tại không có quyền tạo vai trò trên server này, nên các season đang khởi động bằng tài khoản server như trước đây.");
                    }
                }

                var passwords = await EnsureRolesWithStoredPasswordsAsync(ownerConn, saveDirectory, logger, cancellationToken).ConfigureAwait(false);
                if (passwords is null || !passwords.TryGetValue(targetRole, out var targetPassword))
                {
                    return new PrepareOutcome(
                        false,
                        null,
                        null,
                        SkippedNoCreateRole: false,
                        FallbackReasonEn: $"{seasonLabel}: could not save or read the protected per-season database logins file; running with the host login for this start.",
                        FallbackReasonVi: $"{seasonLabel}: không lưu hoặc đọc được tệp đăng nhập cơ sở dữ liệu theo season; tạm dùng tài khoản server ở lần khởi động này.");
                }

                var appliedDbs = await ExecuteWithConcurrentCatalogRetryAsync(
                    () => ApplyHostGrantsAsync(ownerConn, ownerConnectionString, ownerRole, sharedDatabase, saveDirectory, splitSeasonSix, cancellationToken, logger),
                    logger,
                    cancellationToken).ConfigureAwait(false);

                var verified = await VerifySeasonLoginAsync(
                    ownerConnectionString,
                    sharedDatabase,
                    targetDatabase,
                    targetRole,
                    targetPassword,
                    splitSeasonSix,
                    logger,
                    cancellationToken).ConfigureAwait(false);
                if (!verified)
                {
                    var currentDbs = await QueryExistingCandidateDatabasesAsync(
                        ownerConn,
                        sharedDatabase,
                        SeasonDatabaseLogins.FolderRoleSuffix(saveDirectory),
                        cancellationToken).ConfigureAwait(false);
                    if (!currentDbs.IsSubsetOf(appliedDbs))
                    {
                        await ExecuteWithConcurrentCatalogRetryAsync(
                            () => ApplyHostGrantsAsync(ownerConn, ownerConnectionString, ownerRole, sharedDatabase, saveDirectory, splitSeasonSix, cancellationToken, logger),
                            logger,
                            cancellationToken).ConfigureAwait(false);
                        verified = await VerifySeasonLoginAsync(
                            ownerConnectionString,
                            sharedDatabase,
                            targetDatabase,
                            targetRole,
                            targetPassword,
                            splitSeasonSix,
                            logger,
                            cancellationToken).ConfigureAwait(false);
                    }
                }

                if (!verified)
                {
                    return new PrepareOutcome(
                        false,
                        null,
                        null,
                        SkippedNoCreateRole: false,
                        FallbackReasonEn: $"{seasonLabel}: per-season database login verification failed for '{targetRole}'; fell back to the host login so the server can still start.",
                        FallbackReasonVi: $"{seasonLabel}: xác minh quyền đăng nhập cơ sở dữ liệu riêng cho '{targetRole}' thất bại; đã quay về tài khoản server để server vẫn khởi động được.");
                }

                return new PrepareOutcome(true, targetRole, targetPassword, SkippedNoCreateRole: false);
            }
            finally
            {
                if (lockAcquired)
                {
                    try
                    {
                        await using var unlockCmd = ownerConn.CreateCommand();
                        unlockCmd.CommandText = "SELECT pg_advisory_unlock(@key);";
                        unlockCmd.Parameters.AddWithValue("key", SeasonLoginsAdvisoryLockKey);
                        await unlockCmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or InvalidOperationException)
        {
            var seasonLabel = SeasonDatabaseLogins.DisplaySeasonName(targetRole);
            logger?.LogWarning(ex, "Preparing per-season database login '{Role}' fell back to the host login.", targetRole);
            return new PrepareOutcome(
                false,
                null,
                null,
                SkippedNoCreateRole: false,
                FallbackReasonEn: $"{seasonLabel}: per-season database login setup fell back to the host login ({ex.GetType().Name}); check the logs.",
                FallbackReasonVi: $"{seasonLabel}: thiết lập đăng nhập cơ sở dữ liệu riêng theo season tạm quay về tài khoản server ({ex.GetType().Name}); hãy xem nhật ký.");
        }
        finally
        {
            if (gateAcquired)
            {
                PrepareGate.Release();
            }
        }
    }

    private static async Task<Dictionary<string, string>?> EnsureRolesWithStoredPasswordsAsync(
        NpgsqlConnection ownerConn,
        string saveDirectory,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        var storeHadValidData = SeasonDatabaseLoginStore.TryLoad(saveDirectory, out var loaded);
        var passwords = loaded ?? new Dictionary<string, string>(StringComparer.Ordinal);
        if (!storeHadValidData)
        {
            passwords.Clear();
        }

        var folderRoles = SeasonDatabaseLogins.AllRolesFor(saveDirectory);
        var existingRoles = new HashSet<string>(StringComparer.Ordinal);
        await using (var queryCmd = ownerConn.CreateCommand())
        {
            queryCmd.CommandText = "SELECT rolname::text FROM pg_roles WHERE rolname = ANY(@roles);";
            queryCmd.Parameters.AddWithValue("roles", folderRoles.ToArray());
            await using var reader = await queryCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                existingRoles.Add(reader.GetString(0));
            }
        }

        var needsSave = !storeHadValidData;
        foreach (var role in folderRoles)
        {
            var mustRotate = !storeHadValidData || !passwords.ContainsKey(role) || !existingRoles.Contains(role);
            if (!mustRotate)
            {
                continue;
            }

            var pw = SeasonDatabaseLogins.GenerateRandomPassword();
            passwords[role] = pw;
            needsSave = true;

            var verifier = SeasonDatabaseLogins.BuildScramSha256Verifier(pw);
            var safeRole = QuoteIdentifier(role);
            var safeVerifier = verifier.Replace("'", "''", StringComparison.Ordinal);
            await using var roleCmd = ownerConn.CreateCommand();
            if (existingRoles.Contains(role))
            {
                roleCmd.CommandText = $"ALTER ROLE {safeRole} WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE INHERIT PASSWORD '{safeVerifier}';";
            }
            else
            {
                roleCmd.CommandText = $"CREATE ROLE {safeRole} WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE INHERIT PASSWORD '{safeVerifier}';";
            }

            await roleCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (needsSave)
        {
            if (!storeHadValidData)
            {
                logger?.LogInformation("Creating or rotating machine-bound per-season PostgreSQL logins in db-logins.dat.");
            }

            if (!SeasonDatabaseLoginStore.TrySave(saveDirectory, passwords))
            {
                return null;
            }
        }

        return passwords;
    }

    private static async Task<HashSet<string>> QueryExistingCandidateDatabasesAsync(
        NpgsqlConnection sharedConn,
        string sharedDatabase,
        string folderSuffix,
        CancellationToken cancellationToken)
    {
        var candidateDbs = BuildCandidateHostDatabases(sharedDatabase, folderSuffix);
        var existingDbs = new HashSet<string>(StringComparer.Ordinal);
        await using var dbQuery = sharedConn.CreateCommand();
        dbQuery.CommandText = "SELECT datname::text FROM pg_database WHERE NOT datistemplate AND datname = ANY(@names);";
        dbQuery.Parameters.AddWithValue("names", candidateDbs.Keys.ToArray());
        await using var reader = await dbQuery.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            existingDbs.Add(reader.GetString(0));
        }

        return existingDbs;
    }

    private static async Task<HashSet<string>> ApplyHostGrantsAsync(
        NpgsqlConnection sharedConn,
        string ownerConnectionString,
        string ownerRole,
        string sharedDatabase,
        string saveDirectory,
        bool splitSeasonSix,
        CancellationToken cancellationToken,
        ILogger? logger = null)
    {
        var sharedHostRole = SeasonDatabaseLogins.SharedHostRoleFor(saveDirectory);
        var folderAllRoles = SeasonDatabaseLogins.AllRolesFor(saveDirectory);
        var folderSeasonRoles = SeasonDatabaseLogins.SeasonRolesFor(saveDirectory);
        var candidateDbs = BuildCandidateHostDatabases(sharedDatabase, SeasonDatabaseLogins.FolderRoleSuffix(saveDirectory));
        var existingDbs = await QueryExistingCandidateDatabasesAsync(
            sharedConn,
            sharedDatabase,
            SeasonDatabaseLogins.FolderRoleSuffix(saveDirectory),
            cancellationToken).ConfigureAwait(false);

        var roleGroupAll = string.Join(", ", folderAllRoles.Select(QuoteIdentifier));
        foreach (var dbName in existingDbs)
        {
            var safeDb = QuoteIdentifier(dbName);
            await ExecuteSqlAsync(sharedConn, $"REVOKE ALL ON DATABASE {safeDb} FROM PUBLIC;", cancellationToken).ConfigureAwait(false);

            if (string.Equals(dbName, sharedDatabase, StringComparison.Ordinal))
            {
                await ExecuteSqlAsync(sharedConn, $"GRANT CONNECT, TEMP ON DATABASE {safeDb} TO {roleGroupAll};", cancellationToken).ConfigureAwait(false);
                continue;
            }

            var ownRole = candidateDbs[dbName];
            await ExecuteSqlAsync(
                sharedConn,
                $"GRANT CONNECT, TEMP ON DATABASE {safeDb} TO {QuoteIdentifier(ownRole)}, {QuoteIdentifier(sharedHostRole)};",
                cancellationToken).ConfigureAwait(false);

            foreach (var otherRole in folderSeasonRoles)
            {
                if (!string.Equals(otherRole, ownRole, StringComparison.Ordinal))
                {
                    await ExecuteSqlAsync(sharedConn, $"REVOKE ALL ON DATABASE {safeDb} FROM {QuoteIdentifier(otherRole)};", cancellationToken).ConfigureAwait(false);
                }
            }
        }

        // Apply grants on sharedDb (hnmo).
        if (existingDbs.Contains(sharedDatabase))
        {
            await GrantSharedDatabaseAsync(sharedConn, ownerRole, saveDirectory, splitSeasonSix, cancellationToken).ConfigureAwait(false);
        }

        // Apply full DML + sequence + default privilege grants on each existing separate season DB.
        foreach (var (dbName, ownRole) in candidateDbs)
        {
            if (string.Equals(dbName, sharedDatabase, StringComparison.Ordinal) || !existingDbs.Contains(dbName))
            {
                continue;
            }

            await using var realmConn = new NpgsqlConnection(WithPoolingDisabled(ownerConnectionString, databaseOverride: dbName));
            await realmConn.OpenAsync(cancellationToken).ConfigureAwait(false);
            await GrantSeasonRealmDatabaseAsync(realmConn, ownerRole, ownRole, sharedHostRole, cancellationToken).ConfigureAwait(false);
        }

        return existingDbs;
    }

    private static async Task GrantSharedDatabaseAsync(
        NpgsqlConnection sharedConn,
        string ownerRole,
        string saveDirectory,
        bool splitSeasonSix,
        CancellationToken cancellationToken)
    {
        var sharedHostRole = SeasonDatabaseLogins.SharedHostRoleFor(saveDirectory);
        var seasonSixRole = SeasonDatabaseLogins.SeasonSixRoleFor(saveDirectory);
        var folderAllRoles = SeasonDatabaseLogins.AllRolesFor(saveDirectory);
        var folderSeasonRoles = SeasonDatabaseLogins.SeasonRolesFor(saveDirectory);
        var allRoles = string.Join(", ", folderAllRoles.Select(QuoteIdentifier));
        var splitSeasonRoles = splitSeasonSix
            ? folderSeasonRoles
            : folderSeasonRoles.Where(r => !string.Equals(r, seasonSixRole, StringComparison.Ordinal)).ToArray();
        var existingSchemas = await ReadExistingSchemasAsync(sharedConn, cancellationToken).ConfigureAwait(false);

        await ExecuteSqlAsync(sharedConn, "REVOKE CREATE ON SCHEMA public FROM PUBLIC;", cancellationToken).ConfigureAwait(false);
        foreach (var schema in existingSchemas)
        {
            var safeSchema = QuoteIdentifier(schema);
            await ExecuteSqlAsync(sharedConn, $"REVOKE CREATE ON SCHEMA {safeSchema} FROM {allRoles};", cancellationToken).ConfigureAwait(false);
            await ExecuteSqlAsync(sharedConn, $"GRANT USAGE ON SCHEMA {safeSchema} TO {allRoles};", cancellationToken).ConfigureAwait(false);
        }

        var fullDmlOnShared = new List<string> { sharedHostRole };
        if (!splitSeasonSix)
        {
            fullDmlOnShared.Add(seasonSixRole);
        }

        var fullDmlRoleList = string.Join(", ", fullDmlOnShared.Select(QuoteIdentifier));
        foreach (var schema in existingSchemas)
        {
            var safeSchema = QuoteIdentifier(schema);
            var fullRoleGrantSql = $"""
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA {safeSchema} TO {fullDmlRoleList};
                GRANT USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA {safeSchema} TO {fullDmlRoleList};
                ALTER DEFAULT PRIVILEGES FOR ROLE {QuoteIdentifier(ownerRole)} IN SCHEMA {safeSchema}
                    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {fullDmlRoleList};
                ALTER DEFAULT PRIVILEGES FOR ROLE {QuoteIdentifier(ownerRole)} IN SCHEMA {safeSchema}
                    GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO {fullDmlRoleList};
                """;
            await ExecuteSqlAsync(sharedConn, fullRoleGrantSql, cancellationToken).ConfigureAwait(false);
        }

        if (splitSeasonRoles.Count == 0)
        {
            return;
        }

        var splitRoleList = string.Join(", ", splitSeasonRoles.Select(QuoteIdentifier));
        foreach (var table in SharedRuntimeTablesReadWrite)
        {
            if (await TableExistsAsync(sharedConn, table, cancellationToken).ConfigureAwait(false))
            {
                await ExecuteSqlAsync(sharedConn, $"GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE {table} TO {splitRoleList};", cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var table in SharedRuntimeTablesInsertUpdate)
        {
            if (await TableExistsAsync(sharedConn, table, cancellationToken).ConfigureAwait(false))
            {
                await ExecuteSqlAsync(sharedConn, $"GRANT SELECT, INSERT, UPDATE ON TABLE {table} TO {splitRoleList};", cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var table in SharedRuntimeTablesReadOnly)
        {
            if (await TableExistsAsync(sharedConn, table, cancellationToken).ConfigureAwait(false))
            {
                await ExecuteSqlAsync(sharedConn, $"GRANT SELECT ON TABLE {table} TO {splitRoleList};", cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var schema in new[] { "hnmo", "admin", "public" })
        {
            if (existingSchemas.Contains(schema))
            {
                var safeSchema = QuoteIdentifier(schema);
                var sequenceSql = $"""
                    GRANT USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA {safeSchema} TO {splitRoleList};
                    ALTER DEFAULT PRIVILEGES FOR ROLE {QuoteIdentifier(ownerRole)} IN SCHEMA {safeSchema}
                        GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO {splitRoleList};
                    """;
                await ExecuteSqlAsync(sharedConn, sequenceSql, cancellationToken).ConfigureAwait(false);
            }
        }

        if (existingSchemas.Contains("data") && await SequenceExistsAsync(sharedConn, "data.\"HnmoCrossWhisper_Id_seq\"", cancellationToken).ConfigureAwait(false))
        {
            await ExecuteSqlAsync(sharedConn, $"GRANT USAGE, SELECT, UPDATE ON SEQUENCE data.\"HnmoCrossWhisper_Id_seq\" TO {splitRoleList};", cancellationToken).ConfigureAwait(false);
        }

        foreach (var schema in new[] { "hnmo", "admin" })
        {
            if (existingSchemas.Contains(schema))
            {
                var safeSchema = QuoteIdentifier(schema);
                var defaultTablesSql = $"""
                    ALTER DEFAULT PRIVILEGES FOR ROLE {QuoteIdentifier(ownerRole)} IN SCHEMA {safeSchema}
                        GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {splitRoleList};
                    """;
                await ExecuteSqlAsync(sharedConn, defaultTablesSql, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task GrantSeasonRealmDatabaseAsync(
        NpgsqlConnection realmConn,
        string ownerRole,
        string ownRole,
        string sharedHostRole,
        CancellationToken cancellationToken)
    {
        var roleGroup = $"{QuoteIdentifier(ownRole)}, {QuoteIdentifier(sharedHostRole)}";
        var schemas = await ReadExistingSchemasAsync(realmConn, cancellationToken).ConfigureAwait(false);
        await ExecuteSqlAsync(realmConn, "REVOKE CREATE ON SCHEMA public FROM PUBLIC;", cancellationToken).ConfigureAwait(false);

        foreach (var schema in schemas)
        {
            var safeSchema = QuoteIdentifier(schema);
            var schemaGrantSql = $"""
                REVOKE CREATE ON SCHEMA {safeSchema} FROM {roleGroup};
                GRANT USAGE ON SCHEMA {safeSchema} TO {roleGroup};
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA {safeSchema} TO {roleGroup};
                GRANT USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA {safeSchema} TO {roleGroup};
                ALTER DEFAULT PRIVILEGES FOR ROLE {QuoteIdentifier(ownerRole)} IN SCHEMA {safeSchema}
                    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO {roleGroup};
                ALTER DEFAULT PRIVILEGES FOR ROLE {QuoteIdentifier(ownerRole)} IN SCHEMA {safeSchema}
                    GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO {roleGroup};
                """;
            await ExecuteSqlAsync(realmConn, schemaGrantSql, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static async Task<bool> VerifySeasonLoginAsync(
        string ownerConnectionString,
        string sharedDatabase,
        string targetDatabase,
        string roleName,
        string password,
        bool splitSeasonSix,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        var roleSharedConnString = BuildRoleConnectionString(ownerConnectionString, sharedDatabase, roleName, password);
        await using (var sharedConn = new NpgsqlConnection(roleSharedConnString))
        {
            await sharedConn.OpenAsync(cancellationToken).ConfigureAwait(false);
            if (!await VerifyCommonSecurityInvariantsAsync(sharedConn, roleName, logger, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            if (!await VerifyNoSchemaCreateRightsAsync(sharedConn, ["hnmo", "data", "admin", "public"], roleName, logger, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            var isFullSharedRole = SeasonDatabaseLogins.IsSharedHostRoleName(roleName)
                || (!splitSeasonSix && SeasonDatabaseLogins.IsSeasonSixRoleName(roleName));

            if (isFullSharedRole)
            {
                if (!await VerifyAllTablesAndSequencesInSchemasAsync(sharedConn, SeasonWorldSchemas, roleName, logger, cancellationToken).ConfigureAwait(false))
                {
                    return false;
                }
            }
            else
            {
                foreach (var table in SharedRuntimeTablesReadWrite)
                {
                    if (!await VerifyTablePrivilegeIfPresentAsync(sharedConn, table, "SELECT, INSERT, UPDATE, DELETE", logger, cancellationToken).ConfigureAwait(false))
                    {
                        return false;
                    }
                }

                foreach (var table in SharedRuntimeTablesInsertUpdate)
                {
                    if (!await VerifyTablePrivilegeIfPresentAsync(sharedConn, table, "SELECT, INSERT, UPDATE", logger, cancellationToken).ConfigureAwait(false))
                    {
                        return false;
                    }
                }

                foreach (var table in SharedRuntimeTablesReadOnly)
                {
                    if (!await VerifyTablePrivilegeIfPresentAsync(sharedConn, table, "SELECT", logger, cancellationToken).ConfigureAwait(false))
                    {
                        return false;
                    }
                }

                if (!await VerifySequencesInSchemasAsync(sharedConn, ["hnmo", "admin", "public"], roleName, logger, cancellationToken).ConfigureAwait(false))
                {
                    return false;
                }

                if (await SequenceExistsAsync(sharedConn, "data.\"HnmoCrossWhisper_Id_seq\"", cancellationToken).ConfigureAwait(false))
                {
                    await using var seqCmd = sharedConn.CreateCommand();
                    seqCmd.CommandText = """
                        SELECT has_sequence_privilege(current_user, 'data."HnmoCrossWhisper_Id_seq"', 'USAGE')
                           AND has_sequence_privilege(current_user, 'data."HnmoCrossWhisper_Id_seq"', 'SELECT')
                           AND has_sequence_privilege(current_user, 'data."HnmoCrossWhisper_Id_seq"', 'UPDATE');
                        """;
                    if (await seqCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
                    {
                        logger?.LogWarning("Season login '{Role}' lacks sequence privileges on data.\"HnmoCrossWhisper_Id_seq\".", roleName);
                        return false;
                    }
                }
            }

            foreach (var (table, column) in SharedAccountVerifiedColumns)
            {
                if (await TableExistsAsync(sharedConn, table, cancellationToken).ConfigureAwait(false))
                {
                    await using var colCmd = sharedConn.CreateCommand();
                    colCmd.CommandText = """
                        SELECT has_column_privilege(current_user, @table, @col, 'SELECT')
                           AND has_column_privilege(current_user, @table, @col, 'UPDATE');
                        """;
                    colCmd.Parameters.AddWithValue("table", table);
                    colCmd.Parameters.AddWithValue("col", column);
                    if (await colCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
                    {
                        logger?.LogWarning("Season login '{Role}' lacks SELECT/UPDATE column privilege on {Table}.{Column}.", roleName, table, column);
                        return false;
                    }
                }
            }

            // Verify season logins cannot connect to any other season's database.
            if (!SeasonDatabaseLogins.IsSharedHostRoleName(roleName))
            {
                var candidateDbs = BuildCandidateHostDatabases(sharedDatabase, SeasonDatabaseLogins.ExtractFolderSuffix(roleName));
                foreach (var (otherDb, dbOwnerRole) in candidateDbs)
                {
                    if (string.Equals(otherDb, sharedDatabase, StringComparison.Ordinal)
                        || string.Equals(dbOwnerRole, roleName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    await using var isoCmd = sharedConn.CreateCommand();
                    isoCmd.CommandText = "SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @db AND has_database_privilege(current_user, datname, 'CONNECT'));";
                    isoCmd.Parameters.AddWithValue("db", otherDb);
                    if (await isoCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true)
                    {
                        logger?.LogWarning("Season login '{Role}' unexpectedly still has CONNECT on '{OtherDb}'.", roleName, otherDb);
                        return false;
                    }
                }
            }
        }

        if (!string.Equals(targetDatabase, sharedDatabase, StringComparison.Ordinal))
        {
            var roleTargetConnString = BuildRoleConnectionString(ownerConnectionString, targetDatabase, roleName, password);
            await using var targetConn = new NpgsqlConnection(roleTargetConnString);
            await targetConn.OpenAsync(cancellationToken).ConfigureAwait(false);
            if (!await VerifyNoSchemaCreateRightsAsync(targetConn, SeasonWorldSchemas, roleName, logger, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            if (!await VerifyAllTablesAndSequencesInSchemasAsync(targetConn, SeasonWorldSchemas, roleName, logger, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            if (await TableExistsAsync(targetConn, "data.\"Account\"", cancellationToken).ConfigureAwait(false))
            {
                await using var colCmd = targetConn.CreateCommand();
                colCmd.CommandText = """
                    SELECT has_column_privilege(current_user, 'data."Account"', 'WCoinC', 'SELECT')
                       AND has_column_privilege(current_user, 'data."Account"', 'WCoinC', 'INSERT')
                       AND has_column_privilege(current_user, 'data."Account"', 'WCoinC', 'UPDATE');
                    """;
                if (await colCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
                {
                    logger?.LogWarning("Season login '{Role}' lacks column privilege on data.\"Account\".WCoinC in {Database}.", roleName, targetDatabase);
                    return false;
                }
            }
        }

        return true;
    }

    private static async Task<bool> VerifyCommonSecurityInvariantsAsync(
        NpgsqlConnection conn,
        string expectedRole,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT current_user::text = @role AND NOT rolsuper AND NOT rolcreaterole AND NOT rolcreatedb FROM pg_roles WHERE rolname = current_user;";
        cmd.Parameters.AddWithValue("role", expectedRole);
        if (await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
        {
            logger?.LogWarning("Season login '{Role}' failed least-privilege role invariant check.", expectedRole);
            return false;
        }

        return true;
    }

    private static async Task<bool> VerifyNoSchemaCreateRightsAsync(
        NpgsqlConnection conn,
        string[] schemas,
        string roleName,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT n.nspname::text
            FROM pg_namespace n
            WHERE n.nspname = ANY(@schemas)
              AND has_schema_privilege(current_user, n.nspname, 'CREATE')
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("schemas", schemas);
        if (await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string forbiddenSchema)
        {
            logger?.LogWarning("Season login '{Role}' unexpectedly retains CREATE on schema '{Schema}'.", roleName, forbiddenSchema);
            return false;
        }

        return true;
    }

    private static async Task<bool> VerifyTablePrivilegeIfPresentAsync(
        NpgsqlConnection conn,
        string regclass,
        string privileges,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(conn, regclass, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        var requiredPrivileges = privileges
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT NOT EXISTS (
                SELECT 1
                FROM unnest(@privs) AS p
                WHERE NOT has_table_privilege(current_user, @tbl, p)
            );
            """;
        cmd.Parameters.AddWithValue("tbl", regclass);
        cmd.Parameters.AddWithValue("privs", requiredPrivileges);
        if (await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
        {
            logger?.LogWarning("Runtime login lacks {Priv} on {Table} in {Database}.", privileges, regclass, conn.Database);
            return false;
        }

        return true;
    }

    private static async Task<bool> VerifyAllTablesAndSequencesInSchemasAsync(
        NpgsqlConnection conn,
        string[] schemas,
        string roleName,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        await using (var tblCmd = conn.CreateCommand())
        {
            tblCmd.CommandText = """
                SELECT format('%I.%I', table_schema, table_name)
                FROM information_schema.tables
                WHERE table_type = 'BASE TABLE'
                  AND table_schema = ANY(@schemas)
                  AND CASE
                        WHEN table_name = '__EFMigrationsHistory'
                            THEN NOT has_table_privilege(current_user, format('%I.%I', table_schema, table_name), 'SELECT')
                        ELSE NOT (
                            has_table_privilege(current_user, format('%I.%I', table_schema, table_name), 'SELECT')
                            AND has_table_privilege(current_user, format('%I.%I', table_schema, table_name), 'INSERT')
                            AND has_table_privilege(current_user, format('%I.%I', table_schema, table_name), 'UPDATE')
                            AND has_table_privilege(current_user, format('%I.%I', table_schema, table_name), 'DELETE'))
                      END
                LIMIT 1;
                """;
            tblCmd.Parameters.AddWithValue("schemas", schemas);
            if (await tblCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string missingTable)
            {
                logger?.LogWarning("Season login '{Role}' lacks table privileges on {Table} in {Database}.", roleName, missingTable, conn.Database);
                return false;
            }
        }

        return await VerifySequencesInSchemasAsync(conn, schemas, roleName, logger, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> VerifySequencesInSchemasAsync(
        NpgsqlConnection conn,
        string[] schemas,
        string roleName,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        await using var seqCmd = conn.CreateCommand();
        seqCmd.CommandText = """
            SELECT format('%I.%I', sequence_schema, sequence_name)
            FROM information_schema.sequences
            WHERE sequence_schema = ANY(@schemas)
              AND NOT (
                  has_sequence_privilege(current_user, format('%I.%I', sequence_schema, sequence_name), 'USAGE')
                  AND has_sequence_privilege(current_user, format('%I.%I', sequence_schema, sequence_name), 'SELECT')
                  AND has_sequence_privilege(current_user, format('%I.%I', sequence_schema, sequence_name), 'UPDATE'))
            LIMIT 1;
            """;
        seqCmd.Parameters.AddWithValue("schemas", schemas);
        if (await seqCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string missingSeq)
        {
            logger?.LogWarning("Season login '{Role}' lacks sequence privileges on {Seq} in {Database}.", roleName, missingSeq, conn.Database);
            return false;
        }

        return true;
    }

    private static Dictionary<string, string> BuildCandidateHostDatabases(string sharedDatabase, string? folderSuffix)
    {
        static string WithSuffix(string baseRole, string? suffix)
            => string.IsNullOrWhiteSpace(suffix) ? baseRole : $"{baseRole}_{suffix}";

        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [sharedDatabase] = WithSuffix(SeasonDatabaseLogins.SharedHostRole, folderSuffix),
        };
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            var db = HnmoSeasonInstance.DatabaseNameFor(season.Key, sharedDatabase, splitSeasonSix: true);
            if (!map.ContainsKey(db))
            {
                map[db] = WithSuffix(SeasonDatabaseLogins.RoleFor(season.Key, isSharedHost: false), folderSuffix);
            }
        }

        return map;
    }

    private static async Task<HashSet<string>> ReadExistingSchemasAsync(NpgsqlConnection conn, CancellationToken cancellationToken)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT nspname::text FROM pg_namespace WHERE nspname NOT LIKE 'pg_%' AND nspname <> 'information_schema';";
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    private static async Task<bool> TableExistsAsync(NpgsqlConnection conn, string regclass, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT to_regclass(@name) IS NOT NULL;";
        cmd.Parameters.AddWithValue("name", regclass);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<bool> SequenceExistsAsync(NpgsqlConnection conn, string regclass, CancellationToken cancellationToken)
        => await TableExistsAsync(conn, regclass, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Retries a PostgreSQL catalog/grant operation when PostgreSQL reports a transient <c>XX000</c>
    /// (<c>tuple concurrently updated</c>) error while multiple realms initialize or grant simultaneously.
    /// </summary>
    internal static async Task<T> ExecuteWithConcurrentCatalogRetryAsync<T>(
        Func<Task<T>> operation,
        ILogger? logger,
        CancellationToken cancellationToken,
        int maxAttempts = 5,
        Func<int, TimeSpan>? delayProvider = null)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (maxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        }

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await operation().ConfigureAwait(false);
            }
            catch (PostgresException ex) when (string.Equals(ex.SqlState, PostgresErrorCodes.InternalError, StringComparison.Ordinal) && attempt < maxAttempts)
            {
                var delay = delayProvider?.Invoke(attempt)
                    ?? TimeSpan.FromMilliseconds((50 * attempt) + Random.Shared.Next(10, 40));
                logger?.LogInformation(
                    ex,
                    "PostgreSQL catalog update contended (SqlState={SqlState}) during season database grants; retrying attempt {NextAttempt}/{MaxAttempts} in {DelayMs} ms.",
                    ex.SqlState,
                    attempt + 1,
                    maxAttempts,
                    (int)delay.TotalMilliseconds);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static Task ExecuteWithConcurrentCatalogRetryAsync(
        Func<Task> operation,
        ILogger? logger,
        CancellationToken cancellationToken)
        => ExecuteWithConcurrentCatalogRetryAsync(
            async () =>
            {
                await operation().ConfigureAwait(false);
                return true;
            },
            logger,
            cancellationToken);

    private static Task ExecuteSqlAsync(NpgsqlConnection conn, string sql, CancellationToken cancellationToken, ILogger? logger = null)
        => ExecuteWithConcurrentCatalogRetryAsync(
            async () =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = sql;
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            },
            logger,
            cancellationToken);

    private static string QuoteIdentifier(string identifier)
        => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static string WithPoolingDisabled(string connectionString, string? databaseOverride = null)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = false,
            Timeout = 5,
        };
        if (!string.IsNullOrWhiteSpace(databaseOverride))
        {
            builder.Database = databaseOverride;
        }

        return builder.ConnectionString;
    }

    private static string BuildRoleConnectionString(string ownerConnectionString, string database, string username, string password)
    {
        var builder = new NpgsqlConnectionStringBuilder(ownerConnectionString)
        {
            Database = database,
            Username = username,
            Password = password,
            Pooling = false,
            Timeout = 5,
        };
        return builder.ConnectionString;
    }
}
