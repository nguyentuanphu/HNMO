// <copyright file="PostgresToolLocator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using Npgsql;

/// <summary>
/// Locates PostgreSQL CLI binaries (<c>pg_dump</c>, <c>pg_restore</c>, <c>psql</c>)
/// matching the target PostgreSQL server's major version so <c>pg_dump</c>/<c>pg_restore</c>
/// never fail with version-mismatch errors (such as <c>SET transaction_timeout = 0</c>).
/// </summary>
public static class PostgresToolLocator
{
    /// <summary>Finds a folder containing <c>pg_dump</c> and <c>pg_restore</c> (and optionally <c>psql</c>) compatible with <paramref name="serverConnectionString"/>.</summary>
    /// <param name="serverConnectionString">Optional PostgreSQL connection string to query <c>server_version_num</c>.</param>
    /// <param name="requirePsql">When <see langword="true"/>, also requires <c>psql</c> in the folder.</param>
    /// <returns>The matching bin folder, or <see langword="null"/> with a descriptive skip reason.</returns>
    public static async Task<(string? Folder, string SkipReason)> FindProgramsAsync(
        string? serverConnectionString = null,
        bool requirePsql = false)
    {
        var serverMajor = await TryGetServerMajorVersionAsync(serverConnectionString).ConfigureAwait(false);
        var folders = new List<string>();
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES_BIN") is { Length: > 0 } configured)
        {
            folders.Add(configured);
        }

        if (Directory.Exists("/usr/lib/postgresql"))
        {
            var dirs = Directory.GetDirectories("/usr/lib/postgresql")
                .OrderByDescending(d => int.TryParse(Path.GetFileName(d), out var v) ? v : 0)
                .Select(d => Path.Combine(d, "bin"))
                .ToList();
            if (serverMajor is { } major)
            {
                var exact = dirs.FirstOrDefault(d => string.Equals(Path.GetFileName(Path.GetDirectoryName(d)), major.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
                if (exact is not null)
                {
                    folders.Add(exact);
                }
            }

            folders.AddRange(dirs);
        }

        if (OperatingSystem.IsLinux() && Directory.Exists("/usr/bin"))
        {
            folders.Add("/usr/bin");
        }

        int? newerFound = null;
        foreach (var folder in folders.Distinct(StringComparer.Ordinal))
        {
            if (!Directory.Exists(folder)
                || !Directory.EnumerateFiles(folder, "pg_restore*").Any()
                || !Directory.EnumerateFiles(folder, "pg_dump*").Any()
                || (requirePsql && !Directory.EnumerateFiles(folder, "psql*").Any()))
            {
                continue;
            }

            if (serverMajor is { } major && await TryGetToolMajorVersionAsync(folder).ConfigureAwait(false) is { } toolMajor)
            {
                if (toolMajor > major)
                {
                    newerFound ??= toolMajor;
                    continue;
                }
            }

            return (folder, string.Empty);
        }

        return newerFound is { } newer && serverMajor is { } srv
            ? (null, $"pg_dump/pg_restore major version ({newer}) is newer than PostgreSQL {srv} server; set HNMO_TEST_POSTGRES_BIN to matching tools.")
            : (null, "pg_dump and pg_restore are missing; set HNMO_TEST_POSTGRES_BIN to their folder.");
    }

    /// <summary>Queries the PostgreSQL server's major version from <c>SHOW server_version_num</c>.</summary>
    /// <param name="connectionString">Connection string.</param>
    /// <returns>Server major version (e.g. 16), or <see langword="null"/> if unavailable.</returns>
    public static async Task<int?> TryGetServerMajorVersionAsync(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync().ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "SHOW server_version_num;";
            var raw = (await command.ExecuteScalarAsync().ConfigureAwait(false))?.ToString();
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) && num >= 10000
                ? num / 10000
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Reads the major version of <c>pg_dump</c> in <paramref name="folder"/>.</summary>
    /// <param name="folder">Bin directory.</param>
    /// <returns>Tool major version, or <see langword="null"/> if it could not be determined.</returns>
    public static async Task<int?> TryGetToolMajorVersionAsync(string folder)
    {
        try
        {
            var exe = Directory.EnumerateFiles(folder, "pg_dump*").FirstOrDefault();
            if (exe is null)
            {
                return null;
            }

            using var process = Process.Start(new ProcessStartInfo(exe, "--version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null)
            {
                return null;
            }

            var output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            await process.WaitForExitAsync().ConfigureAwait(false);
            var token = output.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            if (token is null)
            {
                return null;
            }

            var majorPart = token.Split('.')[0];
            return int.TryParse(majorPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var major) ? major : null;
        }
        catch
        {
            return null;
        }
    }
}
