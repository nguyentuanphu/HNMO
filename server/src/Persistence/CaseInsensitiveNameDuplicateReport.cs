// <copyright file="CaseInsensitiveNameDuplicateReport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections.Concurrent;
using System.Text.Json;

/// <summary>One case-insensitive duplicate group blocking a unique name index.</summary>
/// <param name="LoweredName">The shared lowercase name key.</param>
/// <param name="RowCount">Number of conflicting rows sharing that key.</param>
/// <param name="Variants">Distinct stored name variants (up to sample limit).</param>
public sealed record CaseInsensitiveNameDuplicateSample(
    string LoweredName,
    int RowCount,
    IReadOnlyList<string> Variants);

/// <summary>Duplicate summary for a single entity scope (<c>Account</c>, <c>Character</c>, or <c>Guild</c>).</summary>
/// <param name="Scope">Logical scope name (<c>Account</c>, <c>Character</c>, or <c>Guild</c>).</param>
/// <param name="TableName">Qualified PostgreSQL table name.</param>
/// <param name="IndexName">Target unique index name.</param>
/// <param name="DuplicateGroupCount">Count of distinct lowercase names having more than one row.</param>
/// <param name="ConflictingRowCount">Total number of rows involved across all duplicate groups.</param>
/// <param name="Samples">Representative duplicate groups with stored variants.</param>
public sealed record CaseInsensitiveNameDuplicateIssue(
    string Scope,
    string TableName,
    string IndexName,
    int DuplicateGroupCount,
    int ConflictingRowCount,
    IReadOnlyList<CaseInsensitiveNameDuplicateSample> Samples);

/// <summary>Point-in-time report produced by bootstrap unique-index verification.</summary>
/// <param name="CheckedAtUtc">UTC timestamp when the scan ran.</param>
/// <param name="Issues">Detected duplicate issues (empty when all tables are clean).</param>
public sealed record CaseInsensitiveNameDuplicateReport(
    DateTime CheckedAtUtc,
    IReadOnlyList<CaseInsensitiveNameDuplicateIssue> Issues);

/// <summary>
/// Tracks bootstrap duplicate-name diagnostics per database so the Host Overview page can warn administrators
/// without failing startup when pre-existing case-insensitive duplicates block unique index creation.
/// </summary>
public static class NameDuplicateReportStore
{
    /// <summary>Feature key in <c>hnmo.player_feature_state</c> used to persist duplicate-name reports across processes.</summary>
    public const string FeatureKey = "bootstrap.nameDuplicates";

    /// <summary>Default row scope id in <c>hnmo.player_feature_state</c>.</summary>
    public const string ScopeId = "default";

    private static readonly ConcurrentDictionary<string, CaseInsensitiveNameDuplicateReport> Reports = new(StringComparer.Ordinal);
    private static Func<CaseInsensitiveNameDuplicateReport?>? _persistentReader;

    /// <summary>Configures a durable reader callback (for example backed by PostgreSQL) used when no in-memory report exists.</summary>
    /// <param name="reader">The callback returning the persisted report, or <c>null</c> to clear.</param>
    public static void ConfigurePersistentReader(Func<CaseInsensitiveNameDuplicateReport?>? reader) => _persistentReader = reader;

    /// <summary>Records a scan result for <paramref name="databaseKey"/> (removes entry when clean).</summary>
    /// <param name="databaseKey">Normalized database key or connection string.</param>
    /// <param name="report">The report.</param>
    public static void Record(string databaseKey, CaseInsensitiveNameDuplicateReport report)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseKey);
        ArgumentNullException.ThrowIfNull(report);
        var canonical = CanonicalizeKey(databaseKey);
        if (report.Issues.Count == 0)
        {
            Reports.TryRemove(canonical, out _);
            Reports.TryRemove(databaseKey, out _);
            return;
        }

        Reports[canonical] = report;
    }

    /// <summary>Gets the recorded report for <paramref name="databaseKey"/> if conflicts exist.</summary>
    /// <param name="databaseKey">Normalized database key or connection string.</param>
    /// <returns>The report when non-empty; otherwise <c>null</c>.</returns>
    public static CaseInsensitiveNameDuplicateReport? TryGet(string? databaseKey)
    {
        if (string.IsNullOrWhiteSpace(databaseKey))
        {
            return null;
        }

        if (Reports.TryGetValue(CanonicalizeKey(databaseKey), out var canonicalHit) && canonicalHit.Issues.Count > 0)
        {
            return canonicalHit;
        }

        return Reports.TryGetValue(databaseKey, out var rawHit) && rawHit.Issues.Count > 0 ? rawHit : null;
    }

    /// <summary>Gets all currently active duplicate issues across the recorded database reports (plus durable backend fallback if configured).</summary>
    /// <returns>Merged list of unresolved duplicate issues.</returns>
    public static IReadOnlyList<CaseInsensitiveNameDuplicateIssue> GetCurrentIssues()
    {
        var inMemory = Reports.Values
            .SelectMany(r => r.Issues)
            .ToArray();
        if (inMemory.Length > 0)
        {
            return inMemory;
        }

        if (_persistentReader?.Invoke() is { Issues.Count: > 0 } stored)
        {
            return stored.Issues;
        }

        return [];
    }

    /// <summary>Clears any cached report for <paramref name="databaseKey"/>.</summary>
    /// <param name="databaseKey">Normalized database key or connection string.</param>
    public static void Clear(string? databaseKey)
    {
        if (string.IsNullOrWhiteSpace(databaseKey))
        {
            return;
        }

        Reports.TryRemove(CanonicalizeKey(databaseKey), out _);
        Reports.TryRemove(databaseKey, out _);
    }

    /// <summary>Clears all cached duplicate reports and resets durable reader hooks (used by test cleanup).</summary>
    public static void ClearAll()
    {
        Reports.Clear();
        _persistentReader = null;
    }

    /// <summary>Serializes a duplicate report to JSON for durable persistence in <c>hnmo.player_feature_state</c>.</summary>
    /// <param name="report">The report.</param>
    /// <returns>JSON payload string.</returns>
    public static string Serialize(CaseInsensitiveNameDuplicateReport report) => JsonSerializer.Serialize(report);

    /// <summary>Deserializes a duplicate report JSON payload from <c>hnmo.player_feature_state</c>.</summary>
    /// <param name="json">JSON payload string.</param>
    /// <returns>The report, or <c>null</c> if invalid.</returns>
    public static CaseInsensitiveNameDuplicateReport? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<CaseInsensitiveNameDuplicateReport>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string CanonicalizeKey(string value)
    {
        if (!value.Contains('=', StringComparison.Ordinal))
        {
            return value.Trim().ToLowerInvariant();
        }

        string host = "localhost";
        string port = "5432";
        string database = string.Empty;
        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var k = part[..eq].Trim();
            var v = part[(eq + 1)..].Trim();
            if (k.Equals("Host", StringComparison.OrdinalIgnoreCase)
                || k.Equals("Server", StringComparison.OrdinalIgnoreCase)
                || k.Equals("Data Source", StringComparison.OrdinalIgnoreCase))
            {
                host = v.ToLowerInvariant();
            }
            else if (k.Equals("Port", StringComparison.OrdinalIgnoreCase))
            {
                port = v;
            }
            else if (k.Equals("Database", StringComparison.OrdinalIgnoreCase)
                || k.Equals("Initial Catalog", StringComparison.OrdinalIgnoreCase))
            {
                database = v.ToLowerInvariant();
            }
        }

        return $"{host}:{port}/{database}";
    }
}
