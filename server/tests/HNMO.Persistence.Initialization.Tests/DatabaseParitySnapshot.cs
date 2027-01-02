// <copyright file="DatabaseParitySnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Data;
using System.Globalization;
using System.Threading;
using Npgsql;

/// <summary>What of a database counts for a comparison.</summary>
/// <param name="IncludesTable">Whether a table (<c>schema.table</c>) counts; all do if it's <see langword="null"/>.</param>
/// <param name="Filter">The <c>WHERE</c> clause for the rows of a table which count; all do if it's <see langword="null"/>.</param>
/// <param name="IgnoredColumns">The columns (<c>schema.table.column</c>) which may differ.</param>
internal sealed record DatabaseParityScope(Func<string, bool>? IncludesTable = null, Func<string, string?>? Filter = null, IReadOnlyCollection<string>? IgnoredColumns = null)
{
    /// <summary>Gets the scope of everything.</summary>
    public static DatabaseParityScope Everything { get; } = new();
}

/// <summary>The content of a table.</summary>
/// <param name="Columns">The columns with their types.</param>
/// <param name="Rows">The number of rows.</param>
/// <param name="Sums">The sum of each number column.</param>
/// <param name="Checksum">The checksum over all values of all rows, in any order.</param>
internal sealed record TableParity(IReadOnlyList<string> Columns, long Rows, IReadOnlyDictionary<string, string> Sums, string Checksum);

/// <summary>
/// The whole content of a database at one moment: rows, sums and a checksum of every table, the sequences, and the
/// indexes and constraints. Two of them tell whether data was kept.
/// </summary>
internal sealed class DatabaseParitySnapshot
{
    private static readonly HashSet<string> NumberTypes = ["smallint", "integer", "bigint", "numeric", "real", "double precision"];

    /// <summary>Gets the tables by <c>schema.table</c>.</summary>
    public SortedDictionary<string, TableParity> Tables { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the state of each sequence.</summary>
    public SortedDictionary<string, string> Sequences { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the definitions of the indexes and constraints.</summary>
    public SortedSet<string> Structure { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the number of rows of all tables.</summary>
    public long Rows => this.Tables.Values.Sum(table => table.Rows);

    /// <summary>Reads a database, all of it in the same moment.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <param name="scope">What counts; everything by default.</param>
    /// <param name="like">
    /// An earlier snapshot: only its tables and columns are read, so that the values can be compared although a newer
    /// version has more of them. What is missing now is missing in the result, too.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The snapshot.</returns>
    public static async Task<DatabaseParitySnapshot> ReadAsync(string connectionString, DatabaseParityScope? scope = null, DatabaseParitySnapshot? like = null, CancellationToken cancellationToken = default)
    {
        scope ??= DatabaseParityScope.Everything;
        var result = new DatabaseParitySnapshot();
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        // The text of a value must not depend on the settings of the database or the machine.
        await using (var settings = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL TimeZone = 'UTC'; SET LOCAL DateStyle = 'ISO, YMD'; SET LOCAL extra_float_digits = 1; SET LOCAL bytea_output = 'hex';", connection, transaction))
        {
            await settings.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var columns = await QueryAsync(
            connection,
            """
            SELECT n.nspname || '.' || c.relname, a.attname, format_type(a.atttypid, a.atttypmod), format('%I.%I', n.nspname, c.relname)
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace LEFT JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
            WHERE c.relkind IN ('r', 'p') AND n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname NOT LIKE 'pg\_%'
            ORDER BY 1, 2
            """,
            cancellationToken).ConfigureAwait(false);
        foreach (var table in columns.GroupBy(row => row[0], StringComparer.Ordinal))
        {
            var known = like?.Tables.GetValueOrDefault(table.Key)?.Columns;
            if (scope.IncludesTable?.Invoke(table.Key) == false || (like is not null && known is null))
            {
                continue;
            }

            var read = table
                .Where(row => row[1].Length > 0 && scope.IgnoredColumns?.Contains($"{table.Key}.{row[1]}") != true)
                .Select(row => (Name: row[1], Type: row[2], Text: $"{row[1]} {row[2]}"))
                .Where(column => known?.Contains(column.Text) != false)
                .ToList();
            result.Tables[table.Key] = await ReadTableAsync(connection, table.First()[3], read, scope.Filter?.Invoke(table.Key), cancellationToken).ConfigureAwait(false);
        }

        foreach (var row in await QueryAsync(connection, "SELECT schemaname || '.' || sequencename, coalesce(last_value::text, 'unused') FROM pg_sequences", cancellationToken).ConfigureAwait(false))
        {
            result.Sequences[row[0]] = row[1];
        }

        const string structure = """
            SELECT indexdef FROM pg_indexes WHERE schemaname NOT IN ('pg_catalog', 'information_schema')
            UNION ALL
            SELECT conrelid::regclass || ' ' || conname || ' ' || pg_get_constraintdef(c.oid) || CASE WHEN convalidated THEN '' ELSE ' NOT VALID' END
            FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace WHERE conrelid <> 0 AND n.nspname NOT IN ('pg_catalog', 'information_schema')
            """;
        foreach (var row in await QueryAsync(connection, structure, cancellationToken).ConfigureAwait(false))
        {
            result.Structure.Add(row[0]);
        }

        return result;
    }

    /// <summary>Compares the content of the tables of this snapshot with another one.</summary>
    /// <param name="actual">What is there now.</param>
    /// <param name="alsoStructure">Whether further tables, the sequences, the indexes and the constraints have to be the same, too.</param>
    /// <returns>The differences; empty if nothing was lost or changed.</returns>
    public IReadOnlyList<string> FindDifferences(DatabaseParitySnapshot actual, bool alsoStructure)
    {
        var result = new List<string>();
        foreach (var (name, table) in this.Tables)
        {
            if (!actual.Tables.TryGetValue(name, out var other))
            {
                result.Add($"{name}: the table is missing");
                continue;
            }

            var missing = table.Columns.Except(other.Columns).ToList();
            var added = other.Columns.Except(table.Columns).ToList();
            if (missing.Count + added.Count > 0)
            {
                result.Add($"{name}: columns missing [{string.Join(", ", missing)}], added [{string.Join(", ", added)}]");
            }
            else if (table.Rows != other.Rows)
            {
                result.Add($"{name}: {other.Rows} rows instead of {table.Rows}");
            }
            else if (table.Checksum != other.Checksum)
            {
                var sums = table.Sums.Where(sum => other.Sums[sum.Key] != sum.Value).Select(sum => $"{sum.Key} {other.Sums[sum.Key]} instead of {sum.Value}").ToList();
                result.Add($"{name}: {(sums.Count > 0 ? "sums differ: " + string.Join(", ", sums) : "same sums, other values")}");
            }
        }

        if (alsoStructure)
        {
            result.AddRange(actual.Tables.Keys.Except(this.Tables.Keys).Select(name => $"{name}: the table is new"));
            result.AddRange(this.Sequences.Except(actual.Sequences).Select(sequence => $"{sequence.Key}: the sequence isn't at {sequence.Value}"));
            result.AddRange(this.Structure.Except(actual.Structure).Select(definition => $"missing: {definition}"));
            result.AddRange(actual.Structure.Except(this.Structure).Select(definition => $"new: {definition}"));
        }

        return result;
    }

    private static async Task<TableParity> ReadTableAsync(NpgsqlConnection connection, string table, IReadOnlyList<(string Name, string Type, string Text)> columns, string? filter, CancellationToken cancellationToken)
    {
        static string Quote(string name) => $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

        var numbers = columns.Where(column => NumberTypes.Contains(column.Type.Split('(')[0])).ToList();
        var sums = string.Concat(numbers.Select(column => $", coalesce(sum({Quote(column.Name)}::numeric), 0)::text"));
        var hash = $"md5(ROW({string.Join(", ", columns.Select(column => Quote(column.Name)))})::text)";
        await using var command = new NpgsqlCommand($"SELECT count(*), md5(coalesce(string_agg({hash}, '' ORDER BY {hash}), '')){sums} FROM {table} {filter}", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new TableParity(
            columns.Select(column => column.Text).ToList(),
            reader.GetInt64(0),
            numbers.Select((column, i) => (column.Name, Sum: reader.GetString(i + 2))).ToDictionary(sum => sum.Name, sum => sum.Sum, StringComparer.Ordinal),
            reader.GetString(1));
    }

    private static async Task<List<string[]>> QueryAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<string[]>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? string.Empty : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)!).ToArray());
        }

        return result;
    }
}
