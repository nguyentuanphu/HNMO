// <copyright file="DbSnapshotDiffRunner.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.DbDiff;

/// <summary>
/// Snapshot comparison mode matching <c>pg_dump --schema-only</c> and <c>pg_dump --data-only</c>.
/// </summary>
public enum DbSnapshotMode
{
    /// <summary>Compare sorted DDL statements.</summary>
    SchemaOnly,

    /// <summary>Compare table-and-primary-key sorted rows.</summary>
    DataOnly,
}

/// <summary>
/// Single schema or data mismatch reported as <c>database / mode / target -&gt; expected vs actual</c>.
/// </summary>
public sealed record DbMismatch(
    RealmId Realm,
    string DatabaseName,
    DbSnapshotMode Mode,
    string Target,
    string Expected,
    string Actual)
{
    /// <summary>Formats the mismatch line clearly for parity reports.</summary>
    public override string ToString()
    {
        var modeLabel = this.Mode == DbSnapshotMode.SchemaOnly ? "schema-only" : "data-only";
        return $"{this.DatabaseName} / {modeLabel} / {this.Target} -> expected {this.Expected} vs actual {this.Actual}";
    }
}

/// <summary>
/// Result of comparing one snapshot mode for a single realm database.
/// </summary>
public sealed record DbDiffReport(
    RealmId Realm,
    string DatabaseName,
    DbSnapshotMode Mode,
    int OldEntryCount,
    int NewEntryCount,
    IReadOnlyList<DbMismatch> Mismatches)
{
    /// <summary>Gets a value indicating whether old and new snapshots matched after allowlisted normalization.</summary>
    public bool Success => this.Mismatches.Count == 0;
}

/// <summary>
/// Compares sorted <c>--schema-only</c> and <c>--data-only</c> snapshots across all four realm databases
/// (<c>hnmo</c>, <c>hnmo_s9</c>, <c>hnmo_arena</c>, <c>hnmo_classic</c>).
/// </summary>
public sealed class DbSnapshotDiffRunner
{
    private readonly DbSnapshotNormalizationPolicy _policy;

    /// <summary>Initializes a new instance of the <see cref="DbSnapshotDiffRunner"/> class.</summary>
    public DbSnapshotDiffRunner(DbSnapshotNormalizationPolicy? policy = null)
    {
        this._policy = policy ?? DbSnapshotNormalizationPolicy.Default;
    }

    /// <summary>Compares two <c>--schema-only</c> SQL dump texts for the given realm.</summary>
    public DbDiffReport CompareSchema(RealmId realm, string oldSchemaSql, string newSchemaSql)
    {
        var descriptor = RealmCatalog.Get(realm);
        var oldStatements = DbSnapshotNormalizer.NormalizeSchema(oldSchemaSql, this._policy);
        var newStatements = DbSnapshotNormalizer.NormalizeSchema(newSchemaSql, this._policy);

        var oldBag = BuildCountMap(oldStatements);
        var newBag = BuildCountMap(newStatements);

        var onlyOld = new List<string>();
        var onlyNew = new List<string>();

        foreach (var stmt in oldStatements.Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal))
        {
            var diff = oldBag.GetValueOrDefault(stmt) - newBag.GetValueOrDefault(stmt);
            for (var i = 0; i < diff; i++)
            {
                onlyOld.Add(stmt);
            }
        }

        foreach (var stmt in newStatements.Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal))
        {
            var diff = newBag.GetValueOrDefault(stmt) - oldBag.GetValueOrDefault(stmt);
            for (var i = 0; i < diff; i++)
            {
                onlyNew.Add(stmt);
            }
        }

        var mismatches = new List<DbMismatch>();
        var oldByTarget = GroupByStatementTarget(onlyOld);
        var newByTarget = GroupByStatementTarget(onlyNew);
        var allTargets = oldByTarget.Keys.Union(newByTarget.Keys, StringComparer.Ordinal)
            .OrderBy(t => t, StringComparer.Ordinal);

        foreach (var target in allTargets)
        {
            var oldList = oldByTarget.GetValueOrDefault(target) ?? [];
            var newList = newByTarget.GetValueOrDefault(target) ?? [];
            var count = Math.Max(oldList.Count, newList.Count);
            for (var i = 0; i < count; i++)
            {
                mismatches.Add(new DbMismatch(
                    realm,
                    descriptor.DatabaseName,
                    DbSnapshotMode.SchemaOnly,
                    target,
                    i < oldList.Count ? oldList[i] : "<MISSING>",
                    i < newList.Count ? newList[i] : "<MISSING>"));
            }
        }

        return new DbDiffReport(realm, descriptor.DatabaseName, DbSnapshotMode.SchemaOnly, oldStatements.Count, newStatements.Count, mismatches);
    }

    /// <summary>Compares two <c>--data-only</c> SQL dump texts sorted by table and primary key.</summary>
    public DbDiffReport CompareData(
        RealmId realm,
        string oldDataSql,
        string newDataSql,
        IReadOnlyDictionary<string, string[]>? primaryKeys = null)
    {
        var descriptor = RealmCatalog.Get(realm);
        var oldRows = DbSnapshotNormalizer.NormalizeData(oldDataSql, primaryKeys, this._policy);
        var newRows = DbSnapshotNormalizer.NormalizeData(newDataSql, primaryKeys, this._policy);

        var oldByKey = IndexRows(oldRows);
        var newByKey = IndexRows(newRows);
        var allKeys = oldByKey.Keys.Union(newByKey.Keys, StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal);

        var mismatches = new List<DbMismatch>();
        foreach (var key in allKeys)
        {
            var hasOld = oldByKey.TryGetValue(key, out var oldRow);
            var hasNew = newByKey.TryGetValue(key, out var newRow);

            if (hasOld && hasNew)
            {
                if (!string.Equals(oldRow!.CanonicalValues, newRow!.CanonicalValues, StringComparison.Ordinal))
                {
                    mismatches.Add(new DbMismatch(
                        realm,
                        descriptor.DatabaseName,
                        DbSnapshotMode.DataOnly,
                        $"{oldRow.TableName} [pk={oldRow.PrimaryKey}]",
                        oldRow.CanonicalValues,
                        newRow.CanonicalValues));
                }

                continue;
            }

            if (hasOld)
            {
                mismatches.Add(new DbMismatch(
                    realm,
                    descriptor.DatabaseName,
                    DbSnapshotMode.DataOnly,
                    $"{oldRow!.TableName} [pk={oldRow.PrimaryKey}]",
                    oldRow.CanonicalValues,
                    "<MISSING>"));
            }
            else
            {
                mismatches.Add(new DbMismatch(
                    realm,
                    descriptor.DatabaseName,
                    DbSnapshotMode.DataOnly,
                    $"{newRow!.TableName} [pk={newRow.PrimaryKey}]",
                    "<MISSING>",
                    newRow.CanonicalValues));
            }
        }

        return new DbDiffReport(realm, descriptor.DatabaseName, DbSnapshotMode.DataOnly, oldRows.Count, newRows.Count, mismatches);
    }

    /// <summary>
    /// Compares snapshot files in <paramref name="oldDirectory"/> and <paramref name="newDirectory"/>
    /// using canonical filenames <c>&lt;db&gt;.schema.sql</c> and <c>&lt;db&gt;.data.sql</c>.
    /// </summary>
    public IReadOnlyList<DbDiffReport> CompareDirectories(
        IReadOnlyList<RealmId> realms,
        string oldDirectory,
        string newDirectory,
        bool includeSchema,
        bool includeData,
        IReadOnlyDictionary<string, string[]>? primaryKeys = null)
    {
        var reports = new List<DbDiffReport>();
        foreach (var realm in realms)
        {
            var db = RealmCatalog.Get(realm).DatabaseName;
            if (includeSchema)
            {
                var oldPath = Path.Combine(oldDirectory, $"{db}.schema.sql");
                var newPath = Path.Combine(newDirectory, $"{db}.schema.sql");
                reports.Add(this.CompareFiles(realm, DbSnapshotMode.SchemaOnly, oldPath, newPath, primaryKeys));
            }

            if (includeData)
            {
                var oldPath = Path.Combine(oldDirectory, $"{db}.data.sql");
                var newPath = Path.Combine(newDirectory, $"{db}.data.sql");
                reports.Add(this.CompareFiles(realm, DbSnapshotMode.DataOnly, oldPath, newPath, primaryKeys));
            }
        }

        return reports;
    }

    /// <summary>Compares a single pair of snapshot files for the specified realm and mode.</summary>
    public DbDiffReport CompareFiles(
        RealmId realm,
        DbSnapshotMode mode,
        string oldPath,
        string newPath,
        IReadOnlyDictionary<string, string[]>? primaryKeys = null)
    {
        if (!File.Exists(oldPath))
        {
            throw new FileNotFoundException($"Old snapshot file not found: '{oldPath}'.", oldPath);
        }

        if (!File.Exists(newPath))
        {
            throw new FileNotFoundException($"New snapshot file not found: '{newPath}'.", newPath);
        }

        var oldContent = File.ReadAllText(oldPath);
        var newContent = File.ReadAllText(newPath);
        return mode == DbSnapshotMode.SchemaOnly
            ? this.CompareSchema(realm, oldContent, newContent)
            : this.CompareData(realm, oldContent, newContent, primaryKeys);
    }

    private static Dictionary<string, int> BuildCountMap(IReadOnlyList<string> items)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            counts[item] = counts.GetValueOrDefault(item) + 1;
        }

        return counts;
    }

    private static Dictionary<string, List<string>> GroupByStatementTarget(IEnumerable<string> statements)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var stmt in statements)
        {
            var key = ExtractStatementTarget(stmt);
            if (!map.TryGetValue(key, out var list))
            {
                list = [];
                map[key] = list;
            }

            list.Add(stmt);
        }

        return map;
    }

    private static string ExtractStatementTarget(string statement)
    {
        var tokens = statement.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length >= 3 && (tokens[0].Equals("CREATE", StringComparison.OrdinalIgnoreCase)
                                   || tokens[0].Equals("ALTER", StringComparison.OrdinalIgnoreCase)))
        {
            return $"{tokens[0]} {tokens[1]} {tokens[2]}";
        }

        return tokens.Length > 0 ? tokens[0] : "statement";
    }

    private static Dictionary<string, NormalizedDbRow> IndexRows(IReadOnlyList<NormalizedDbRow> rows)
    {
        var indexed = new Dictionary<string, NormalizedDbRow>(StringComparer.Ordinal);
        var occurrence = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var row in rows)
        {
            var baseKey = $"{row.TableName}\0{row.PrimaryKey}";
            var count = occurrence.GetValueOrDefault(baseKey);
            occurrence[baseKey] = count + 1;
            var uniqueKey = count == 0 ? baseKey : $"{baseKey}#{count}";
            indexed[uniqueKey] = row;
        }

        return indexed;
    }
}
