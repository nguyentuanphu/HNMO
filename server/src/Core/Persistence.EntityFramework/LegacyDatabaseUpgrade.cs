// <copyright file="LegacyDatabaseUpgrade.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>Performs a one-time atomic schema and data bridge from a 1.0.9 PostgreSQL database to the Core baseline.</summary>
public static class LegacyDatabaseUpgrade
{
    /// <summary>The sole baseline migration identifier recognized by Core.</summary>
    public const string BaselineMigrationId = "20261225024943_GameBaseline";

    /// <summary>The EF Core product version recorded by <see cref="BaselineMigrationId"/>.</summary>
    public const string BaselineProductVersion = "10.0.16";

    /// <summary>The final migration identifier prefix produced by 1.0.9 databases.</summary>
    public const string LegacyFinalMigrationPrefix = "20261225070000";

    /// <summary>The required <c>Kind</c> discriminator on legacy bought-product JSON payloads stored in <c>GiftMessage</c>.</summary>
    public const string LegacyGiftSnapshotKind = "cash-shop-bought-product-v1";

    private const string EmptyUuid = "00000000-0000-0000-0000-000000000000";

    /// <summary>Classifies the applied EF migration identifiers of a database.</summary>
    /// <param name="appliedMigrations">The migration identifiers read from <c>__EFMigrationsHistory</c>.</param>
    /// <returns>The detected <see cref="MigrationHistoryKind"/>.</returns>
    public static MigrationHistoryKind Classify(IEnumerable<string> appliedMigrations)
    {
        ArgumentNullException.ThrowIfNull(appliedMigrations);
        var hasAny = false;
        var hasLegacyFinal = false;

        foreach (var raw in appliedMigrations)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            hasAny = true;
            var id = raw.Trim();
            if (string.Equals(id, BaselineMigrationId, StringComparison.OrdinalIgnoreCase))
            {
                return MigrationHistoryKind.Baseline;
            }

            if (string.Equals(id, LegacyFinalMigrationPrefix, StringComparison.OrdinalIgnoreCase)
                || id.StartsWith(LegacyFinalMigrationPrefix + "_", StringComparison.OrdinalIgnoreCase))
            {
                hasLegacyFinal = true;
            }
        }

        if (!hasAny)
        {
            return MigrationHistoryKind.Empty;
        }

        return hasLegacyFinal ? MigrationHistoryKind.Legacy109 : MigrationHistoryKind.Unknown;
    }

    /// <summary>Returns whether the applied migration history represents a supported 1.0.9 database that can be upgraded.</summary>
    /// <param name="appliedMigrations">The applied migration identifiers.</param>
    /// <returns><c>true</c> for a supported 1.0.9 history without the baseline migration; otherwise <c>false</c>.</returns>
    public static bool IsSupportedLegacy109History(IEnumerable<string> appliedMigrations)
        => Classify(appliedMigrations) == MigrationHistoryKind.Legacy109;

    /// <summary>Builds the idempotent DDL adding the five snapshot columns on <c>data."CashShopStorageItem"</c>.</summary>
    /// <returns>The PostgreSQL DDL command text matching <c>20261225024943_GameBaseline</c>.</returns>
    public static string BuildSchemaUpgradeSql()
        => """
            ALTER TABLE data."CashShopStorageItem"
                ADD COLUMN IF NOT EXISTS "ItemGroup" smallint NULL,
                ADD COLUMN IF NOT EXISTS "ItemNumber" smallint NULL,
                ADD COLUMN IF NOT EXISTS "ItemLevel" smallint NULL,
                ADD COLUMN IF NOT EXISTS "Quantity" integer NULL,
                ADD COLUMN IF NOT EXISTS "Duration" interval NULL;
            """;

    /// <summary>Builds the read-only query loading bound gift serials from <c>data."GiftItemTag"</c> without modifying the table.</summary>
    /// <returns>The PostgreSQL SELECT command text.</returns>
    public static string BuildLoadBoundGiftSerialsSql()
        => """SELECT "Serial" FROM data."GiftItemTag" WHERE "IsBound" = true;""";

    /// <summary>Loads bound gift serials from <c>data."GiftItemTag"</c> in read-only mode, returning empty if the table or required columns are absent.</summary>
    /// <param name="connectionString">The realm database connection string.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The distinct non-empty bound gift serials found.</returns>
    public static async Task<IReadOnlyList<Guid>> LoadBoundGiftSerialsAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using (var colCheck = new NpgsqlCommand(
            """
            SELECT COUNT(DISTINCT column_name)
            FROM information_schema.columns
            WHERE table_schema = 'data'
              AND table_name = 'GiftItemTag'
              AND column_name IN ('Serial', 'IsBound');
            """,
            connection))
        {
            var count = Convert.ToInt64(await colCheck.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
            if (count < 2)
            {
                return [];
            }
        }

        var serials = new List<Guid>();
        await using var cmd = new NpgsqlCommand(BuildLoadBoundGiftSerialsSql(), connection);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false))
            {
                var serial = reader.GetGuid(0);
                if (serial != Guid.Empty)
                {
                    serials.Add(serial);
                }
            }
        }

        return serials;
    }

    /// <summary>Builds the parameterized UPDATE statement populating snapshot columns while preserving <c>"GiftMessage"</c> intact for 1.0.9 rollback.</summary>
    /// <returns>The PostgreSQL UPDATE command text.</returns>
    public static string BuildGiftSnapshotUpdateSql()
        => """
            UPDATE data."CashShopStorageItem"
            SET "ItemGroup" = @group,
                "ItemNumber" = @number,
                "ItemLevel" = @level,
                "Quantity" = @quantity,
                "Duration" = @duration
            WHERE "Id" = @id;
            """;

    /// <summary>Parses a verified legacy 1.0.9 bought-product JSON snapshot stored in <c>CashShopStorageItem.GiftMessage</c>.</summary>
    /// <param name="rowId">The owning <c>CashShopStorageItem.Id</c>; must match the payload's <c>StorageItemId</c>.</param>
    /// <param name="giftMessage">The stored gift message value.</param>
    /// <param name="snapshot">The extracted snapshot when valid.</param>
    /// <returns><c>true</c> when <paramref name="giftMessage"/> has <c>Kind == "cash-shop-bought-product-v1"</c>, matching <c>StorageItemId</c>, and valid item fields; otherwise <c>false</c>.</returns>
    public static bool TryParseLegacyGiftSnapshot(Guid rowId, string? giftMessage, out LegacyCashShopSnapshot snapshot)
    {
        snapshot = null!;
        if (rowId == Guid.Empty || string.IsNullOrWhiteSpace(giftMessage))
        {
            return false;
        }

        var trimmed = giftMessage.AsSpan().TrimStart();
        if (trimmed.IsEmpty || trimmed[0] != '{')
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(giftMessage);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var obj = doc.RootElement;
            if (!TryGetPropertyIgnoreCase(obj, "kind", out var kindProp)
                || kindProp.ValueKind != JsonValueKind.String
                || !string.Equals(kindProp.GetString(), LegacyGiftSnapshotKind, StringComparison.Ordinal))
            {
                return false;
            }

            if (!TryGetPropertyIgnoreCase(obj, "storageItemId", out var idProp)
                || idProp.ValueKind != JsonValueKind.String
                || !Guid.TryParse(idProp.GetString(), out var payloadStorageItemId)
                || payloadStorageItemId != rowId)
            {
                return false;
            }

            var hasGroup = TryReadByte(obj, out var group, "itemGroup", "group");
            var hasNumber = TryReadInt16(obj, out var number, "itemNumber", "number");
            if (!hasGroup || !hasNumber)
            {
                return false;
            }

            var level = TryReadByte(obj, out var parsedLevel, "itemLevel", "level") ? parsedLevel : (byte)0;
            var quantity = TryReadInt32(obj, out var parsedQuantity, "quantity", "count") && parsedQuantity > 0 ? parsedQuantity : 1;
            var duration = TryReadDuration(obj);

            snapshot = new LegacyCashShopSnapshot(group, number, level, quantity, duration);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Builds the parameterized UPDATE statement enabling selected <c>config."CashShopPackage"</c> rows that are currently off-sale.</summary>
    /// <returns>The PostgreSQL UPDATE command text.</returns>
    public static string BuildCashShopPackageEnableSql()
        => """
            UPDATE config."CashShopPackage"
            SET "IsForSale" = true
            WHERE "Id" = ANY(@ids)
              AND "IsForSale" = false;
            """;

    /// <summary>
    /// Selects valid Cash Shop packages to auto-enable during an upgrade without overriding explicit host disable choices.
    /// If any package is already enabled (<see cref="CashShopPackageUpgradeRow.IsForSale"/>), the catalog is treated as
    /// host-curated and no disabled packages are re-enabled.
    /// </summary>
    /// <param name="packages">The package summary rows read from <c>config."CashShopPackage"</c>.</param>
    /// <param name="explicitlyDisabledSequences">Optional package sequences explicitly disabled by the host.</param>
    /// <returns>The package identifiers that should be set to <c>IsForSale = true</c>.</returns>
    public static IReadOnlyList<Guid> SelectPackagesToEnable(
        IEnumerable<CashShopPackageUpgradeRow> packages,
        IReadOnlySet<int>? explicitlyDisabledSequences = null)
    {
        ArgumentNullException.ThrowIfNull(packages);
        var list = packages.ToList();
        if (list.Count == 0 || list.Any(p => p.IsForSale))
        {
            return [];
        }

        var sequenceCounts = new Dictionary<int, int>();
        foreach (var pkg in list)
        {
            sequenceCounts[pkg.PackageSequence] = sequenceCounts.GetValueOrDefault(pkg.PackageSequence) + 1;
        }

        var toEnable = new List<Guid>();
        foreach (var pkg in list)
        {
            if (pkg.IsForSale
                || sequenceCounts[pkg.PackageSequence] != 1
                || pkg.ProductCount <= 0
                || explicitlyDisabledSequences?.Contains(pkg.PackageSequence) is true)
            {
                continue;
            }

            var isValid = pkg.IsBundle
                ? pkg.Price >= 0 && pkg.AllProductsValid
                : pkg.HasValidSingleProduct;
            if (isValid)
            {
                toEnable.Add(pkg.Id);
            }
        }

        return toEnable;
    }

    /// <summary>Upgrades a 1.0.9 PostgreSQL database atomically in a single transaction if its migration history matches <see cref="MigrationHistoryKind.Legacy109"/>.</summary>
    /// <param name="connectionString">The database connection string.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if the upgrade was applied; <c>false</c> if the database was already at baseline, empty, or not a 1.0.9 database.</returns>
    public static async Task<bool> TryUpgradeFromLegacy109Async(string connectionString, ILogger logger, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(logger);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var applied = await ReadAppliedMigrationsAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        var kind = Classify(applied);
        if (kind != MigrationHistoryKind.Legacy109)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        logger.LogInformation("Detected 1.0.9 database schema ({Prefix}). Starting atomic upgrade to {Baseline}.", LegacyFinalMigrationPrefix, BaselineMigrationId);

        await using (var ddl = new NpgsqlCommand(BuildSchemaUpgradeSql(), connection, transaction))
        {
            await ddl.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await EnsureConfigurationUpdateKeyAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        var migratedGifts = await MigrateCashShopGiftSnapshotsAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        var enabledPackages = await EnableValidCashShopPackagesAsync(connection, transaction, cancellationToken).ConfigureAwait(false);

        await using (var history = new NpgsqlCommand(
            """
            INSERT INTO public."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
            VALUES (@id, @version)
            ON CONFLICT ("MigrationId") DO NOTHING;
            """,
            connection,
            transaction))
        {
            history.Parameters.AddWithValue("id", BaselineMigrationId);
            history.Parameters.AddWithValue("version", BaselineProductVersion);
            await history.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation(
            "Completed atomic 1.0.9 database upgrade to {Baseline} ({MigratedGifts} cash shop snapshot rows migrated, {EnabledPackages} cash shop packages enabled).",
            BaselineMigrationId,
            migratedGifts,
            enabledPackages);
        return true;
    }

    private static async Task<List<string>> ReadAppliedMigrationsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var existsCmd = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1
                FROM information_schema.tables
                WHERE table_schema = 'public' AND table_name = '__EFMigrationsHistory'
            );
            """,
            connection,
            transaction);
        var exists = await existsCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
        if (!exists)
        {
            return [];
        }

        var result = new List<string>();
        await using var cmd = new NpgsqlCommand("""SELECT "MigrationId" FROM public."__EFMigrationsHistory";""", connection, transaction);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    private static async Task EnsureConfigurationUpdateKeyAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var colCmd = new NpgsqlCommand(
            """
            SELECT data_type
            FROM information_schema.columns
            WHERE table_schema = 'config' AND table_name = 'ConfigurationUpdate' AND column_name = 'Key';
            """,
            connection,
            transaction);
        var dataType = await colCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        if (dataType is null)
        {
            await using var addCmd = new NpgsqlCommand(
                $"""
                ALTER TABLE config."ConfigurationUpdate"
                    ADD COLUMN "Key" uuid NOT NULL DEFAULT '{EmptyUuid}'::uuid;
                UPDATE config."ConfigurationUpdate"
                    SET "Key" = "Id"
                    WHERE "Key" = '{EmptyUuid}'::uuid;
                ALTER TABLE config."ConfigurationUpdate"
                    ALTER COLUMN "Key" DROP DEFAULT;
                """,
                connection,
                transaction);
            await addCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (string.Equals(dataType, "uuid", StringComparison.OrdinalIgnoreCase))
        {
            await using var fixCmd = new NpgsqlCommand(
                $"""
                UPDATE config."ConfigurationUpdate"
                    SET "Key" = "Id"
                    WHERE "Key" IS NULL OR "Key" = '{EmptyUuid}'::uuid;
                ALTER TABLE config."ConfigurationUpdate"
                    ALTER COLUMN "Key" SET NOT NULL;
                """,
                connection,
                transaction);
            await fixCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<int> MigrateCashShopGiftSnapshotsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using (var colCmd = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1
                FROM information_schema.columns
                WHERE table_schema = 'data' AND table_name = 'CashShopStorageItem' AND column_name = 'GiftMessage'
            );
            """,
            connection,
            transaction))
        {
            if (await colCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                return 0;
            }
        }

        var pending = new List<(Guid Id, LegacyCashShopSnapshot Snapshot)>();
        await using (var select = new NpgsqlCommand(
            """
            SELECT "Id", "GiftMessage"
            FROM data."CashShopStorageItem"
            WHERE "GiftMessage" IS NOT NULL
              AND ("ItemGroup" IS NULL OR "ItemNumber" IS NULL OR "ItemLevel" IS NULL OR "Quantity" IS NULL OR "Duration" IS NULL);
            """,
            connection,
            transaction))
        await using (var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetGuid(0);
                var message = reader.GetString(1);
                if (TryParseLegacyGiftSnapshot(id, message, out var snapshot))
                {
                    pending.Add((id, snapshot));
                }
            }
        }

        var updateSql = BuildGiftSnapshotUpdateSql();
        foreach (var (id, snap) in pending)
        {
            await using var update = new NpgsqlCommand(updateSql, connection, transaction);
            update.Parameters.AddWithValue("group", (object?)snap.ItemGroup ?? DBNull.Value);
            update.Parameters.AddWithValue("number", (object?)snap.ItemNumber ?? DBNull.Value);
            update.Parameters.AddWithValue("level", (object?)snap.ItemLevel ?? DBNull.Value);
            update.Parameters.AddWithValue("quantity", (object?)snap.Quantity ?? DBNull.Value);
            update.Parameters.AddWithValue("duration", (object?)snap.Duration ?? DBNull.Value);
            update.Parameters.AddWithValue("id", id);
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return pending.Count;
    }

    private static async Task<int> EnableValidCashShopPackagesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken,
        IReadOnlySet<int>? explicitlyDisabledSequences = null)
    {
        await using (var tableCheck = new NpgsqlCommand(
            """
            SELECT COUNT(DISTINCT table_name)
            FROM information_schema.tables
            WHERE table_schema = 'config'
              AND table_name IN ('CashShopPackage', 'CashShopProduct', 'ItemDefinition');
            """,
            connection,
            transaction))
        {
            var count = Convert.ToInt64(await tableCheck.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
            if (count < 3)
            {
                return 0;
            }
        }

        var rows = new List<CashShopPackageUpgradeRow>();
        await using (var select = new NpgsqlCommand(
            """
            SELECT
                p."Id",
                p."PackageSequence",
                p."IsForSale",
                p."IsBundle",
                p."Price",
                COUNT(pr."Id")::int AS "ProductCount",
                COALESCE(BOOL_AND(COALESCE(pr."Quantity" >= 1 AND pr."Duration" >= interval '0' AND i."IsActive" = true, false)), false) AS "AllProductsValid",
                COALESCE(BOOL_OR(COALESCE(pr."Price" >= 0 AND pr."Quantity" >= 1 AND pr."Duration" >= interval '0' AND i."IsActive" = true, false)), false) AS "HasValidSingleProduct"
            FROM config."CashShopPackage" p
            LEFT JOIN config."CashShopProduct" pr ON pr."CashShopPackageId" = p."Id"
            LEFT JOIN config."ItemDefinition" i ON i."Id" = pr."ItemDefinitionId"
            GROUP BY p."Id", p."PackageSequence", p."IsForSale", p."IsBundle", p."Price"
            ORDER BY p."PackageSequence", p."Id";
            """,
            connection,
            transaction))
        await using (var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add(new CashShopPackageUpgradeRow(
                    reader.GetGuid(0),
                    reader.GetInt32(1),
                    reader.GetBoolean(2),
                    reader.GetBoolean(3),
                    reader.GetInt32(4),
                    reader.GetInt32(5),
                    reader.GetBoolean(6),
                    reader.GetBoolean(7)));
            }
        }

        var toEnable = SelectPackagesToEnable(rows, explicitlyDisabledSequences);
        if (toEnable.Count == 0)
        {
            return 0;
        }

        await using var update = new NpgsqlCommand(BuildCashShopPackageEnableSql(), connection, transaction);
        update.Parameters.AddWithValue("ids", toEnable.ToArray());
        return await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool TryReadByte(JsonElement obj, out byte result, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetByte(out result))
            {
                return true;
            }

            if (prop.ValueKind == JsonValueKind.String && byte.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                return true;
            }
        }

        result = 0;
        return false;
    }

    private static bool TryReadInt16(JsonElement obj, out short result, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt16(out result))
            {
                return true;
            }

            if (prop.ValueKind == JsonValueKind.String && short.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                return true;
            }
        }

        result = 0;
        return false;
    }

    private static bool TryReadInt32(JsonElement obj, out int result, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out result))
            {
                return true;
            }

            if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                return true;
            }
        }

        result = 0;
        return false;
    }

    private static TimeSpan TryReadDuration(JsonElement obj)
    {
        if (TryGetPropertyIgnoreCase(obj, "durationSeconds", out var secProp))
        {
            if (secProp.ValueKind == JsonValueKind.Number && secProp.TryGetDouble(out var secs) && secs >= 0)
            {
                return TimeSpan.FromSeconds(secs);
            }

            if (secProp.ValueKind == JsonValueKind.String && double.TryParse(secProp.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSecs) && parsedSecs >= 0)
            {
                return TimeSpan.FromSeconds(parsedSecs);
            }
        }

        if (!TryGetPropertyIgnoreCase(obj, "duration", out var prop))
        {
            return TimeSpan.Zero;
        }

        if (prop.ValueKind == JsonValueKind.String && TimeSpan.TryParse(prop.GetString(), CultureInfo.InvariantCulture, out var span) && span >= TimeSpan.Zero)
        {
            return span;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var numericSeconds) && numericSeconds >= 0)
        {
            return TimeSpan.FromSeconds(numericSeconds);
        }

        return TimeSpan.Zero;
    }
}
