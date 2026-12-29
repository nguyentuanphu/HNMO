// <copyright file="SharedRealmSchemaSql.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using Npgsql;

/// <summary>Idempotent DDL statements and runners for runtime raw-SQL tables outside the EF Core baseline model.</summary>
public static class SharedRealmSchemaSql
{
    /// <summary>Creates the shared-database-only unlogged login ticket table in <c>public</c>.</summary>
    public const string SharedLoginTicketSql =
        """
        CREATE UNLOGGED TABLE IF NOT EXISTS public.hnmo_login_ticket (
            hash text NOT NULL,
            login_name text NOT NULL,
            expires_at timestamp with time zone NOT NULL,
            PRIMARY KEY (hash)
        );
        """;

    /// <summary>Creates the gift item tag table in <c>data</c>.</summary>
    public const string GiftItemTagSql =
        """
        CREATE SCHEMA IF NOT EXISTS data;
        CREATE TABLE IF NOT EXISTS data."GiftItemTag" (
            "Serial" uuid NOT NULL,
            "IsGift" boolean NOT NULL DEFAULT true,
            "IsBound" boolean NOT NULL DEFAULT true,
            "GiftId" uuid NOT NULL,
            "Source" text NOT NULL DEFAULT '',
            "GrantedBy" text NOT NULL DEFAULT '',
            "Reason" text NOT NULL DEFAULT '',
            "CreatedAtUtc" timestamp with time zone NOT NULL,
            "UnboundBy" text,
            "UnboundReason" text,
            "UnboundAtUtc" timestamp with time zone,
            PRIMARY KEY ("Serial")
        );
        """;

    /// <summary>Creates the append-only GM command log table and descending time index in <c>data</c>.</summary>
    public const string GmCommandLogSql =
        """
        CREATE SCHEMA IF NOT EXISTS data;
        CREATE TABLE IF NOT EXISTS data."GmCommandLog" (
            "Id" uuid NOT NULL,
            "TimeUtc" timestamp with time zone NOT NULL,
            "AccountLogin" text NOT NULL,
            "CharacterName" text NOT NULL,
            "Command" text NOT NULL,
            "Target" text NOT NULL,
            "Values" text NOT NULL,
            "Reason" text NOT NULL,
            "Outcome" text NOT NULL,
            "RefusalReason" text,
            PRIMARY KEY ("Id")
        );
        CREATE INDEX IF NOT EXISTS "IX_GmCommandLog_TimeUtc" ON data."GmCommandLog" ("TimeUtc" DESC);
        """;

    /// <summary>Creates the six shared-database-only Arena and cross-realm tables in <c>data</c>.</summary>
    public const string ArenaSharedTablesSql =
        """
        CREATE SCHEMA IF NOT EXISTS data;
        CREATE TABLE IF NOT EXISTS data."HnmoArenaAccount" (
            "Login" text NOT NULL,
            "Points" integer NOT NULL DEFAULT 0,
            "EarnedDay" text NOT NULL DEFAULT '',
            "EarnedToday" integer NOT NULL DEFAULT 0,
            "Rating" integer,
            PRIMARY KEY ("Login")
        );
        CREATE TABLE IF NOT EXISTS data."HnmoArenaGuildXp" (
            "Reference" text NOT NULL,
            "GuildId" uuid NOT NULL,
            "GuildName" text NOT NULL,
            "Xp" integer NOT NULL,
            "Reason" text NOT NULL DEFAULT '',
            "CreatedUtc" timestamp with time zone NOT NULL,
            "ClaimedUtc" timestamp with time zone,
            PRIMARY KEY ("Reference")
        );
        CREATE TABLE IF NOT EXISTS data."HnmoArenaSchedule" (
            "Kind" text NOT NULL,
            "Days" text NOT NULL DEFAULT '',
            "Times" text NOT NULL DEFAULT '',
            "NextStartUtc" timestamp with time zone,
            "UpdatedUtc" timestamp with time zone NOT NULL,
            PRIMARY KEY ("Kind")
        );
        CREATE TABLE IF NOT EXISTS data."HnmoCrossWhisper" (
            "Id" bigserial PRIMARY KEY,
            "From" text NOT NULL,
            "FromSeason" text NOT NULL,
            "ToSeason" text NOT NULL,
            "ToCharacter" text NOT NULL,
            "Text" text NOT NULL,
            "CreatedUtc" timestamp with time zone NOT NULL
        );
        CREATE TABLE IF NOT EXISTS data."HnmoLicensedLogin" (
            "Login" text NOT NULL,
            "Season" text NOT NULL,
            "UpdatedUtc" timestamp with time zone NOT NULL,
            PRIMARY KEY ("Login", "Season")
        );
        CREATE TABLE IF NOT EXISTS data."HnmoOnlinePlayer" (
            "Login" text NOT NULL,
            "Character" text NOT NULL,
            "Season" text NOT NULL,
            "ServerId" integer NOT NULL,
            "UpdatedUtc" timestamp with time zone NOT NULL,
            PRIMARY KEY ("Login")
        );
        """;

    /// <summary>Gets the combined idempotent DDL covering realm-local and shared-database-only raw-SQL tables.</summary>
    public static string AllTablesSql { get; } = string.Join(
        Environment.NewLine + Environment.NewLine,
        SharedLoginTicketSql,
        GiftItemTagSql,
        GmCommandLogSql,
        ArenaSharedTablesSql);

    /// <summary>Creates the realm-local raw-SQL tables (<c>data."GiftItemTag"</c> and <c>data."GmCommandLog"</c>) in one transaction.</summary>
    /// <param name="connectionString">The connection string of the target realm database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static Task EnsureRealmFeatureTablesAsync(string connectionString, CancellationToken cancellationToken = default)
        => ExecuteInTransactionAsync(connectionString, GiftItemTagSql + Environment.NewLine + GmCommandLogSql, cancellationToken);

    /// <summary>Creates the shared <c>public.hnmo_login_ticket</c> table in one transaction.</summary>
    /// <param name="connectionString">The connection string of the shared database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static Task EnsureLoginTicketTableAsync(string connectionString, CancellationToken cancellationToken = default)
        => ExecuteInTransactionAsync(connectionString, SharedLoginTicketSql, cancellationToken);

    /// <summary>Creates all realm-local and shared-database-only raw-SQL tables in one transaction.</summary>
    /// <param name="connectionString">The connection string of the shared database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static Task EnsureSharedRealmTablesAsync(string connectionString, CancellationToken cancellationToken = default)
        => ExecuteInTransactionAsync(connectionString, AllTablesSql, cancellationToken);

    private static async Task ExecuteInTransactionAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
#pragma warning disable CA2100 // SQL statements are constant definitions in this class.
        await using var command = new NpgsqlCommand(sql, connection, transaction);
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}
