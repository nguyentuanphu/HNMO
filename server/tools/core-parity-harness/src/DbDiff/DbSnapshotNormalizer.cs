// <copyright file="DbSnapshotNormalizer.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.DbDiff;

using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

/// <summary>
/// Explicit allowlisted column normalization rule for <c>--data-only</c> comparisons.
/// Only the named column on the matching table is replaced with a sentinel token.
/// </summary>
public sealed record DbDataColumnRule
{
    /// <summary>Gets the exact table name (optionally schema-qualified, case-insensitive) or <c>*</c> when explicitly scoped to all tables.</summary>
    [JsonPropertyName("table")]
    public required string Table { get; init; }

    /// <summary>Gets the exact column name (case-insensitive) to normalize.</summary>
    [JsonPropertyName("column")]
    public required string Column { get; init; }

    /// <summary>Gets the documented reason this column is volatile across runs.</summary>
    [JsonPropertyName("reason")]
    public required string Reason { get; init; }

    /// <summary>Checks whether this rule matches the supplied table and column names.</summary>
    public bool Matches(string tableName, string columnName)
    {
        var tableMatches = string.Equals(this.Table, "*", StringComparison.Ordinal)
            || string.Equals(this.Table, tableName, StringComparison.OrdinalIgnoreCase);
        return tableMatches && string.Equals(this.Column, columnName, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Documented normalization policy for <c>pg_dump --schema-only</c> and <c>--data-only</c> snapshots.
/// </summary>
public sealed class DbSnapshotNormalizationPolicy
{
    /// <summary>
    /// Standard allowlisted <c>pg_dump</c> metadata lines ignored across runs.
    /// </summary>
    public static IReadOnlyList<string> StandardIgnoredDumpLines { get; } =
    [
        "-- PostgreSQL database dump",
        "-- PostgreSQL database dump complete",
        "-- Dumped from database version ... (engine patch banner varies across QA hosts)",
        "-- Dumped by pg_dump version ... (client tool banner varies across QA hosts)",
        "-- Started on ... (wall-clock dump timestamp)",
        "-- Completed on ... (wall-clock dump timestamp)",
        "\\restrict ... (per-dump random psql restriction token)",
        "\\unrestrict ... (per-dump random psql restriction token)",
        "Line endings normalized (CRLF -> LF) and blank lines collapsed",
    ];

    /// <summary>Default policy: ignores only dump banners/timestamps/restrict tokens; zero column masks.</summary>
    public static DbSnapshotNormalizationPolicy Default { get; } = new();

    /// <summary>Strict policy: preserves even dump metadata comments and performs zero column normalization.</summary>
    public static DbSnapshotNormalizationPolicy None { get; } = new(
        stripDumpMetadata: false,
        stripSetValSequences: false,
        columnRules: []);

    /// <summary>Initializes a new instance of the <see cref="DbSnapshotNormalizationPolicy"/> class.</summary>
    public DbSnapshotNormalizationPolicy(
        bool stripDumpMetadata = true,
        bool stripSetValSequences = false,
        IReadOnlyList<DbDataColumnRule>? columnRules = null)
    {
        this.StripDumpMetadata = stripDumpMetadata;
        this.StripSetValSequences = stripSetValSequences;
        this.ColumnRules = columnRules is null ? [] : columnRules.ToArray();
    }

    /// <summary>Gets a value indicating whether allowlisted <c>pg_dump</c> metadata lines are stripped.</summary>
    public bool StripDumpMetadata { get; }

    /// <summary>Gets a value indicating whether <c>SELECT pg_catalog.setval(...)</c> lines are ignored (opt-in only).</summary>
    public bool StripSetValSequences { get; }

    /// <summary>Gets explicit allowlisted volatile column rules for <c>--data-only</c> snapshots.</summary>
    public IReadOnlyList<DbDataColumnRule> ColumnRules { get; }

    /// <summary>Creates a policy with the standard dump-metadata allowlist plus explicit column rules.</summary>
    public static DbSnapshotNormalizationPolicy WithColumnRules(params DbDataColumnRule[] rules)
        => new(stripDumpMetadata: true, stripSetValSequences: false, columnRules: rules);

    /// <summary>Checks whether a single comment/meta line is allowlisted for removal.</summary>
    public bool ShouldIgnoreLine(string trimmedLine)
    {
        if (string.IsNullOrWhiteSpace(trimmedLine))
        {
            return true;
        }

        if (this.StripDumpMetadata)
        {
            if (string.Equals(trimmedLine, "-- PostgreSQL database dump", StringComparison.Ordinal)
                || string.Equals(trimmedLine, "-- PostgreSQL database dump complete", StringComparison.Ordinal)
                || trimmedLine.StartsWith("-- Dumped from database version ", StringComparison.Ordinal)
                || trimmedLine.StartsWith("-- Dumped by pg_dump version ", StringComparison.Ordinal)
                || trimmedLine.StartsWith("-- Started on ", StringComparison.Ordinal)
                || trimmedLine.StartsWith("-- Completed on ", StringComparison.Ordinal)
                || trimmedLine.StartsWith("\\restrict ", StringComparison.Ordinal)
                || trimmedLine.StartsWith("\\unrestrict ", StringComparison.Ordinal)
                || string.Equals(trimmedLine, "--", StringComparison.Ordinal))
            {
                return true;
            }
        }

        if (this.StripSetValSequences
            && trimmedLine.StartsWith("SELECT pg_catalog.setval(", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    /// <summary>Returns the documented allowlist summary for this policy.</summary>
    public IReadOnlyList<string> DescribeAllowlist()
    {
        var lines = new List<string>();
        if (this.StripDumpMetadata)
        {
            lines.AddRange(StandardIgnoredDumpLines);
        }

        if (this.StripSetValSequences)
        {
            lines.Add("SELECT pg_catalog.setval(...) — opted in sequence state normalization");
        }

        foreach (var rule in this.ColumnRules)
        {
            lines.Add($"column-mask '{rule.Table}.{rule.Column}' — {rule.Reason}");
        }

        return lines;
    }
}

/// <summary>
/// Canonicalized row extracted from a <c>pg_dump --data-only</c> snapshot.
/// </summary>
public sealed record NormalizedDbRow(
    string TableName,
    string PrimaryKey,
    string CanonicalValues,
    IReadOnlyList<string> Columns,
    IReadOnlyList<string> Values);

/// <summary>
/// Canonicalizes <c>pg_dump --schema-only</c> and <c>--data-only</c> text into sorted comparable representations.
/// </summary>
public static partial class DbSnapshotNormalizer
{
    private static readonly Regex CopyHeaderRegex = BuildCopyHeaderRegex();
    private static readonly Regex InsertRegex = BuildInsertRegex();

    /// <summary>
    /// Normalizes a <c>--schema-only</c> SQL dump into canonically sorted SQL statements.
    /// </summary>
    public static IReadOnlyList<string> NormalizeSchema(string sqlDump, DbSnapshotNormalizationPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(sqlDump);
        var activePolicy = policy ?? DbSnapshotNormalizationPolicy.Default;
        var filtered = StripIgnoredLines(sqlDump, activePolicy);
        var statements = SplitSqlStatements(filtered);
        return statements
            .Select(NormalizeStatementWhitespace)
            .Where(s => s.Length > 0)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Normalizes a <c>--data-only</c> SQL dump (supports <c>COPY ... FROM stdin</c> and <c>INSERT INTO ...</c>)
    /// into rows sorted by table name and primary key.
    /// </summary>
    public static IReadOnlyList<NormalizedDbRow> NormalizeData(
        string dataDump,
        IReadOnlyDictionary<string, string[]>? primaryKeys = null,
        DbSnapshotNormalizationPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(dataDump);
        var activePolicy = policy ?? DbSnapshotNormalizationPolicy.Default;
        var normalizedText = dataDump.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalizedText.Split('\n');
        var rows = new List<NormalizedDbRow>();
        var leftoverSql = new StringBuilder();

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();
            if (activePolicy.ShouldIgnoreLine(trimmed))
            {
                continue;
            }

            var copyMatch = CopyHeaderRegex.Match(trimmed);
            if (copyMatch.Success)
            {
                var tableName = NormalizeIdentifier(copyMatch.Groups["table"].Value);
                var columns = ParseColumnList(copyMatch.Groups["cols"].Value);
                i++;
                while (i < lines.Length)
                {
                    var rowLine = lines[i];
                    if (string.Equals(rowLine.Trim(), @"\.", StringComparison.Ordinal))
                    {
                        break;
                    }

                    if (rowLine.Length == 0)
                    {
                        i++;
                        continue;
                    }

                    var rawValues = rowLine.Split('\t');
                    rows.Add(BuildRow(tableName, columns, rawValues, primaryKeys, activePolicy));
                    i++;
                }

                continue;
            }

            leftoverSql.AppendLine(line);
        }

        // Parse any INSERT INTO statements outside COPY blocks.
        foreach (var statement in SplitSqlStatements(leftoverSql.ToString()))
        {
            var collapsed = NormalizeStatementWhitespace(statement);
            if (collapsed.Length == 0)
            {
                continue;
            }

            var insertMatch = InsertRegex.Match(collapsed);
            if (!insertMatch.Success)
            {
                // Preserve non-INSERT statements (such as non-ignored setval calls) deterministically.
                rows.Add(new NormalizedDbRow("__statement__", collapsed, collapsed, [], []));
                continue;
            }

            var tableName = NormalizeIdentifier(insertMatch.Groups["table"].Value);
            var columns = ParseColumnList(insertMatch.Groups["cols"].Value);
            var values = SplitSqlValueList(insertMatch.Groups["vals"].Value);
            rows.Add(BuildRow(tableName, columns, values, primaryKeys, activePolicy));
        }

        return rows
            .OrderBy(r => r.TableName, StringComparer.Ordinal)
            .ThenBy(r => r.PrimaryKey, StringComparer.Ordinal)
            .ThenBy(r => r.CanonicalValues, StringComparer.Ordinal)
            .ToArray();
    }

    private static NormalizedDbRow BuildRow(
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> rawValues,
        IReadOnlyDictionary<string, string[]>? primaryKeys,
        DbSnapshotNormalizationPolicy policy)
    {
        var values = new string[rawValues.Count];
        for (var i = 0; i < rawValues.Count; i++)
        {
            var columnName = i < columns.Count ? columns[i] : $"col{i}";
            var value = rawValues[i].Trim();
            if (policy.ColumnRules.Any(r => r.Matches(tableName, columnName)))
            {
                value = $"<NORMALIZED:{columnName}>";
            }

            values[i] = value;
        }

        var pk = ResolvePrimaryKey(tableName, columns, values, primaryKeys);
        var formattedCols = new List<string>(values.Length);
        for (var i = 0; i < values.Length; i++)
        {
            var colName = i < columns.Count ? columns[i] : $"col{i}";
            formattedCols.Add($"{colName}={values[i]}");
        }

        var canonicalValues = string.Join(", ", formattedCols);
        return new NormalizedDbRow(tableName, pk, canonicalValues, columns, values);
    }

    private static string ResolvePrimaryKey(
        string tableName,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> values,
        IReadOnlyDictionary<string, string[]>? primaryKeys)
    {
        if (primaryKeys is not null)
        {
            var matchedEntry = primaryKeys.FirstOrDefault(
                kvp => string.Equals(NormalizeIdentifier(kvp.Key), tableName, StringComparison.OrdinalIgnoreCase));
            if (matchedEntry.Value is { Length: > 0 })
            {
                var parts = new List<string>(matchedEntry.Value.Length);
                foreach (var pkCol in matchedEntry.Value)
                {
                    var idx = IndexOfColumn(columns, pkCol);
                    parts.Add(idx >= 0 && idx < values.Count ? $"{pkCol}={values[idx]}" : $"{pkCol}=<MISSING>");
                }

                return string.Join("|", parts);
            }
        }

        var defaultIdIdx = IndexOfColumn(columns, "id");
        if (defaultIdIdx >= 0 && defaultIdIdx < values.Count)
        {
            return $"{columns[defaultIdIdx]}={values[defaultIdIdx]}";
        }

        return string.Join("|", values);
    }

    private static int IndexOfColumn(IReadOnlyList<string> columns, string target)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            if (string.Equals(columns[i], target, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static string StripIgnoredLines(string sql, DbSnapshotNormalizationPolicy policy)
    {
        var normalized = sql.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var sb = new StringBuilder();
        foreach (var line in normalized.Split('\n'))
        {
            var trimmed = line.Trim();
            if (policy.ShouldIgnoreLine(trimmed))
            {
                continue;
            }

            sb.AppendLine(line.TrimEnd());
        }

        return sb.ToString();
    }

    private static List<string> SplitSqlStatements(string sql)
    {
        var statements = new List<string>();
        var current = new StringBuilder();
        var inSingleQuote = false;
        var inDoubleQuote = false;
        string? dollarTag = null;

        for (var i = 0; i < sql.Length; i++)
        {
            var c = sql[i];
            if (dollarTag is not null)
            {
                if (sql.AsSpan(i).StartsWith(dollarTag, StringComparison.Ordinal))
                {
                    current.Append(dollarTag);
                    i += dollarTag.Length - 1;
                    dollarTag = null;
                    continue;
                }

                current.Append(c);
                continue;
            }

            if (inSingleQuote)
            {
                current.Append(c);
                if (c == '\'' && i + 1 < sql.Length && sql[i + 1] == '\'')
                {
                    current.Append(sql[++i]);
                }
                else if (c == '\'')
                {
                    inSingleQuote = false;
                }

                continue;
            }

            if (inDoubleQuote)
            {
                current.Append(c);
                if (c == '"' && i + 1 < sql.Length && sql[i + 1] == '"')
                {
                    current.Append(sql[++i]);
                }
                else if (c == '"')
                {
                    inDoubleQuote = false;
                }

                continue;
            }

            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                while (i < sql.Length && sql[i] != '\n')
                {
                    current.Append(sql[i]);
                    i++;
                }

                if (i < sql.Length)
                {
                    current.Append('\n');
                }

                continue;
            }

            if (c == '\'')
            {
                inSingleQuote = true;
                current.Append(c);
                continue;
            }

            if (c == '"')
            {
                inDoubleQuote = true;
                current.Append(c);
                continue;
            }

            if (c == '$')
            {
                var tag = TryReadDollarQuoteTag(sql, i);
                if (tag is not null)
                {
                    dollarTag = tag;
                    current.Append(tag);
                    i += tag.Length - 1;
                    continue;
                }
            }

            if (c == ';')
            {
                var stmt = current.ToString().Trim();
                if (stmt.Length > 0)
                {
                    statements.Add(stmt + ";");
                }

                current.Clear();
                continue;
            }

            current.Append(c);
        }

        var tail = current.ToString().Trim();
        if (tail.Length > 0)
        {
            statements.Add(tail);
        }

        return statements;
    }

    private static string? TryReadDollarQuoteTag(string sql, int start)
    {
        var end = start + 1;
        while (end < sql.Length && (char.IsLetterOrDigit(sql[end]) || sql[end] == '_'))
        {
            end++;
        }

        if (end < sql.Length && sql[end] == '$')
        {
            return sql[start..(end + 1)];
        }

        return null;
    }

    private static string NormalizeStatementWhitespace(string statement)
    {
        var sb = new StringBuilder(statement.Length);
        var inSingleQuote = false;
        var inDoubleQuote = false;
        var pendingSpace = false;

        for (var i = 0; i < statement.Length; i++)
        {
            var c = statement[i];
            if (inSingleQuote)
            {
                sb.Append(c);
                if (c == '\'' && i + 1 < statement.Length && statement[i + 1] == '\'')
                {
                    sb.Append(statement[++i]);
                }
                else if (c == '\'')
                {
                    inSingleQuote = false;
                }

                continue;
            }

            if (inDoubleQuote)
            {
                sb.Append(c);
                if (c == '"' && i + 1 < statement.Length && statement[i + 1] == '"')
                {
                    sb.Append(statement[++i]);
                }
                else if (c == '"')
                {
                    inDoubleQuote = false;
                }

                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (sb.Length > 0)
                {
                    pendingSpace = true;
                }

                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            if (c == '\'')
            {
                inSingleQuote = true;
            }
            else if (c == '"')
            {
                inDoubleQuote = true;
            }

            sb.Append(c);
        }

        return sb.ToString().Trim();
    }

    private static string NormalizeIdentifier(string raw)
    {
        return string.Join(
            '.',
            raw.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => part.Trim('"')));
    }

    private static string[] ParseColumnList(string rawCols)
    {
        if (string.IsNullOrWhiteSpace(rawCols))
        {
            return [];
        }

        return rawCols.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(c => c.Trim('"'))
            .ToArray();
    }

    private static List<string> SplitSqlValueList(string rawValues)
    {
        var values = new List<string>();
        var current = new StringBuilder();
        var inSingleQuote = false;
        var parenDepth = 0;

        for (var i = 0; i < rawValues.Length; i++)
        {
            var c = rawValues[i];
            if (inSingleQuote)
            {
                current.Append(c);
                if (c == '\'' && i + 1 < rawValues.Length && rawValues[i + 1] == '\'')
                {
                    current.Append(rawValues[++i]);
                }
                else if (c == '\'')
                {
                    inSingleQuote = false;
                }

                continue;
            }

            if (c == '\'')
            {
                inSingleQuote = true;
                current.Append(c);
                continue;
            }

            if (c == '(')
            {
                parenDepth++;
                current.Append(c);
                continue;
            }

            if (c == ')')
            {
                parenDepth = Math.Max(0, parenDepth - 1);
                current.Append(c);
                continue;
            }

            if (c == ',' && parenDepth == 0)
            {
                values.Add(current.ToString().Trim());
                current.Clear();
                continue;
            }

            current.Append(c);
        }

        values.Add(current.ToString().Trim());
        return values;
    }

    [GeneratedRegex(@"^COPY\s+(?<table>[^\s(]+)\s*\((?<cols>[^)]*)\)\s+FROM\s+stdin\s*;\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BuildCopyHeaderRegex();

    [GeneratedRegex(@"^INSERT\s+INTO\s+(?<table>[^\s(]+)\s*\((?<cols>[^)]*)\)\s+VALUES\s*\((?<vals>.*)\)\s*;\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex BuildInsertRegex();
}
