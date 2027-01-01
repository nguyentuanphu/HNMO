// <copyright file="PostgresToolLocator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// Locates PostgreSQL CLI binaries (<c>pg_dump</c>, <c>pg_restore</c>, <c>psql</c>)
/// matching the target PostgreSQL server's major version so <c>pg_dump</c>/<c>pg_restore</c>
/// never fail with version-mismatch errors (such as <c>SET transaction_timeout = 0</c>).
/// </summary>
internal static class PostgresToolLocator
{
    /// <summary>Fails on CI (<c>CI=true</c>) or skips locally when PostgreSQL CLI tools matching the server are missing.</summary>
    /// <param name="reason">Descriptive reason.</param>
    public static void FailOnCiOrIgnore(string reason)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Fail(reason);
        }

        Assert.Ignore(reason);
    }

    /// <summary>Finds a folder containing <c>pg_dump</c> and <c>pg_restore</c> (and optionally <c>psql</c>) compatible with <paramref name="serverConnectionString"/>.</summary>
    /// <param name="serverConnectionString">Optional PostgreSQL connection string to query <c>server_version_num</c>.</param>
    /// <param name="requirePsql">When <see langword="true"/>, also requires <c>psql</c> in the folder.</param>
    /// <returns>The matching bin folder, or <see langword="null"/> with a descriptive skip/failure reason.</returns>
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

        if (await TryCreateDockerShimAsync(serverMajor, requirePsql).ConfigureAwait(false) is { } shimFolder)
        {
            return (shimFolder, string.Empty);
        }

        return newerFound is { } newer && serverMajor is { } srv
            ? (null, $"pg_dump/pg_restore major version ({newer}) is newer than PostgreSQL {srv} server; set HNMO_TEST_POSTGRES_BIN to matching tools.")
            : (null, "pg_dump and pg_restore are missing; set HNMO_TEST_POSTGRES_BIN to their folder.");
    }

    private static async Task<string?> TryCreateDockerShimAsync(int? serverMajor, bool requirePsql)
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        try
        {
            using var ps = Process.Start(new ProcessStartInfo("docker", "ps --format \"{{.ID}}\\t{{.Image}}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (ps is null)
            {
                return null;
            }

            var output = await ps.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            await ps.WaitForExitAsync().ConfigureAwait(false);
            if (ps.ExitCode != 0)
            {
                return null;
            }

            var containers = output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split('\t', 2))
                .Where(parts => parts.Length == 2 && parts[1].Contains("postgres", StringComparison.OrdinalIgnoreCase))
                .ToList();

            string? chosenId = null;
            foreach (var parts in containers)
            {
                var id = parts[0].Trim();
                var ver = await TryGetDockerToolMajorVersionAsync(id).ConfigureAwait(false);
                if (ver is null)
                {
                    continue;
                }

                if (serverMajor is { } srv && ver > srv)
                {
                    continue;
                }

                if (serverMajor is { } exactSrv && ver == exactSrv)
                {
                    chosenId = id;
                    break;
                }

                chosenId ??= id;
            }

            if (chosenId is null)
            {
                return null;
            }

            var shimDir = Path.Combine(Path.GetTempPath(), $"hnmo-pg-docker-shim-{chosenId}");
            Directory.CreateDirectory(shimDir);

            WriteLinuxShim(
                Path.Combine(shimDir, "pg_dump"),
                $$"""
                #!/usr/bin/env bash
                set -euo pipefail
                out_file=""
                args=()
                skip_next=0
                for arg in "$@"; do
                  if [ "$skip_next" -eq 1 ]; then
                    out_file="$arg"
                    skip_next=0
                    continue
                  fi
                  case "$arg" in
                    -f|--file)
                      skip_next=1
                      ;;
                    --file=*)
                      out_file="${arg#--file=}"
                      ;;
                    -hlocalhost)
                      args+=("-h127.0.0.1")
                      ;;
                    --host=localhost)
                      args+=("--host=127.0.0.1")
                      ;;
                    *)
                      args+=("$arg")
                      ;;
                  esac
                done
                env_args=()
                if [ -n "${PGPASSWORD:-}" ]; then
                  env_args+=(-e "PGPASSWORD=$PGPASSWORD")
                fi
                if [ -n "$out_file" ]; then
                  docker exec "${env_args[@]}" {{chosenId}} pg_dump "${args[@]}" > "$out_file"
                else
                  docker exec "${env_args[@]}" {{chosenId}} pg_dump "${args[@]}"
                fi
                """);

            WriteLinuxShim(
                Path.Combine(shimDir, "pg_restore"),
                $$"""
                #!/usr/bin/env bash
                set -euo pipefail
                in_file=""
                args=()
                skip_next=0
                for arg in "$@"; do
                  if [ "$skip_next" -eq 1 ]; then
                    args+=("$arg")
                    skip_next=0
                    continue
                  fi
                  case "$arg" in
                    -d|-h|-p|-U|-F|-j|-n|-t|-l|-L|--dbname|--host|--port|--username|--format|--jobs|--schema|--table)
                      args+=("$arg")
                      skip_next=1
                      ;;
                    -hlocalhost)
                      args+=("-h127.0.0.1")
                      ;;
                    --host=localhost)
                      args+=("--host=127.0.0.1")
                      ;;
                    -*)
                      args+=("$arg")
                      ;;
                    *)
                      if [ -f "$arg" ] && [ -z "$in_file" ]; then
                        in_file="$arg"
                      else
                        args+=("$arg")
                      fi
                      ;;
                  esac
                done
                env_args=()
                if [ -n "${PGPASSWORD:-}" ]; then
                  env_args+=(-e "PGPASSWORD=$PGPASSWORD")
                fi
                if [ -n "$in_file" ]; then
                  docker exec -i "${env_args[@]}" {{chosenId}} pg_restore "${args[@]}" < "$in_file"
                else
                  docker exec -i "${env_args[@]}" {{chosenId}} pg_restore "${args[@]}"
                fi
                """);

            if (requirePsql)
            {
                WriteLinuxShim(
                    Path.Combine(shimDir, "psql"),
                    $$"""
                    #!/usr/bin/env bash
                    set -euo pipefail
                    env_args=()
                    if [ -n "${PGPASSWORD:-}" ]; then
                      env_args+=(-e "PGPASSWORD=$PGPASSWORD")
                    fi
                    exec docker exec -i "${env_args[@]}" {{chosenId}} psql "$@"
                    """);
            }

            return shimDir;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteLinuxShim(string path, string content)
    {
        File.WriteAllText(path, content.Replace("\r\n", "\n", StringComparison.Ordinal));
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    private static async Task<int?> TryGetDockerToolMajorVersionAsync(string containerId)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("docker", $"exec {containerId} pg_dump --version")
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
            if (process.ExitCode != 0)
            {
                return null;
            }

            var token = output.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            var majorPart = token?.Split('.')[0];
            return int.TryParse(majorPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var major) ? major : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<int?> TryGetServerMajorVersionAsync(string? connectionString)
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

    private static async Task<int?> TryGetToolMajorVersionAsync(string folder)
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
