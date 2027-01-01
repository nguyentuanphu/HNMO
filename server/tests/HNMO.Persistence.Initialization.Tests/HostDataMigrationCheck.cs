// <copyright file="HostDataMigrationCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using Npgsql;

/// <summary>
/// A migration of the data of a host. <b>This is where a new migrator plugs in:</b> implement it with a call of the real
/// code and hand it to <see cref="HostDataMigrationCheck.FindProblemsAsync"/>.
/// </summary>
internal interface IHostDataMigration
{
    /// <summary>Gets a value indicating whether the source itself is changed, instead of filling another database.</summary>
    bool IsInPlace { get; }

    /// <summary>Gets the names of the moments at which the migration can be broken off.</summary>
    IReadOnlyList<string> BreakPoints { get; }

    /// <summary>Gets what has to stay as it is in the source. Leave out only what the migration notes for itself.</summary>
    DatabaseParityScope Source { get; }

    /// <summary>Gets which data of the source has to arrive in the target.</summary>
    DatabaseParityScope Moved { get; }

    /// <summary>Runs the migration. A second run after a finished or broken one has to be possible.</summary>
    /// <param name="source">The connection string of the source.</param>
    /// <param name="target">The connection string of the target, which doesn't exist before the first run; the source if <see cref="IsInPlace"/>.</param>
    /// <param name="breakAt">One of <see cref="BreakPoints"/>, where the run has to end with an exception; <see langword="null"/> for a whole run.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    Task RunAsync(string source, string target, string? breakAt, CancellationToken cancellationToken);
}

/// <summary>
/// Checks a migration of host data on a filled database: a verified backup first; a run which breaks off changes nothing
/// in the source; a run after that has the same result as one which wasn't disturbed; all data arrives with the same
/// rows, sums and values; one more run changes nothing; and the backup still brings the old state back.
/// </summary>
/// <param name="server">The connection string of the server, with a superuser.</param>
/// <param name="programs">The folder with <c>pg_dump</c> and <c>pg_restore</c>.</param>
/// <param name="folder">The folder for the backups.</param>
internal sealed class HostDataMigrationCheck(string server, string programs, string folder)
{
    /// <summary>Creates the connection string of a database.</summary>
    /// <param name="database">The name of the database.</param>
    /// <returns>The connection string.</returns>
    public string ConnectionString(string database) => new NpgsqlConnectionStringBuilder(server) { Database = database, Pooling = false }.ConnectionString;

    /// <summary>Runs all checks.</summary>
    /// <param name="migration">The migration.</param>
    /// <param name="source">The name of the filled database; it's migrated.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The problems; empty if the data is safe.</returns>
    public async Task<IReadOnlyList<string>> FindProblemsAsync(IHostDataMigration migration, string source, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        void Note(string when, IEnumerable<string> found) => problems.AddRange(found.Select(problem => $"{when}: {problem}"));

        var sourceConnection = this.ConnectionString(source);
        var target = migration.IsInPlace ? source : source + "_new";
        var reference = source + "_ref";
        var referenceTarget = migration.IsInPlace ? reference : reference + "_new";
        try
        {
            var before = await DatabaseParitySnapshot.ReadAsync(sourceConnection, cancellationToken: cancellationToken).ConfigureAwait(false);
            var kept = await DatabaseParitySnapshot.ReadAsync(sourceConnection, migration.Source, cancellationToken: cancellationToken).ConfigureAwait(false);
            var moving = await DatabaseParitySnapshot.ReadAsync(sourceConnection, migration.Moved, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (moving.Rows == 0)
            {
                problems.Add("there is nothing to move, so this proves nothing");
            }

            async Task CheckSourceAsync(string when) => Note(
                $"{when}, source",
                kept.FindDifferences(await DatabaseParitySnapshot.ReadAsync(sourceConnection, migration.Source, kept, cancellationToken).ConfigureAwait(false), alsoStructure: false));

            var backup = await this.BackUpAsync(source, cancellationToken).ConfigureAwait(false);
            Note("backup", await this.CheckBackupAsync(backup.File, backup.Checksum, before, cancellationToken).ConfigureAwait(false));

            // The same data, migrated without a disturbance.
            await this.ExecuteAsync($"CREATE DATABASE \"{reference}\" TEMPLATE \"{source}\"", cancellationToken).ConfigureAwait(false);
            await migration.RunAsync(this.ConnectionString(reference), this.ConnectionString(referenceTarget), null, cancellationToken).ConfigureAwait(false);
            var undisturbed = await DatabaseParitySnapshot.ReadAsync(this.ConnectionString(referenceTarget), cancellationToken: cancellationToken).ConfigureAwait(false);

            foreach (var breakPoint in migration.BreakPoints)
            {
                Exception? stopped = null;
                try
                {
                    await migration.RunAsync(sourceConnection, this.ConnectionString(target), breakPoint, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    stopped = ex;
                }

                if (stopped is null)
                {
                    problems.Add($"broken off '{breakPoint}': the run didn't break off");
                }

                await CheckSourceAsync($"broken off '{breakPoint}'").ConfigureAwait(false);
            }

            foreach (var run in new[] { "run", "second run" })
            {
                await migration.RunAsync(sourceConnection, this.ConnectionString(target), null, cancellationToken).ConfigureAwait(false);
                await CheckSourceAsync(run).ConfigureAwait(false);
                var arrived = await DatabaseParitySnapshot.ReadAsync(this.ConnectionString(target), migration.Moved with { Filter = null }, moving, cancellationToken).ConfigureAwait(false);
                Note($"{run}, target", moving.FindDifferences(arrived, alsoStructure: false));
                var all = await DatabaseParitySnapshot.ReadAsync(this.ConnectionString(target), cancellationToken: cancellationToken).ConfigureAwait(false);
                Note($"{run}, compared with an undisturbed one", undisturbed.FindDifferences(all, alsoStructure: true));
            }

            // The way back.
            Note("backup after the migration", await this.CheckBackupAsync(backup.File, backup.Checksum, before, cancellationToken).ConfigureAwait(false));
            return problems;
        }
        finally
        {
            foreach (var database in new[] { reference, reference + "_new", source + "_new" })
            {
                await this.ExecuteAsync($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Makes a backup with <c>pg_dump</c>.</summary>
    /// <param name="database">The name of the database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The file and its SHA-256.</returns>
    public async Task<(string File, string Checksum)> BackUpAsync(string database, CancellationToken cancellationToken)
    {
        var file = Path.Combine(folder, $"{database}-{Guid.NewGuid():N}.dump");
        if (await this.RunAsync("pg_dump", ["-Fc", "-f", file, "-d", database], cancellationToken).ConfigureAwait(false) is { } error)
        {
            throw new InvalidOperationException(error);
        }

        return (file, await ReadChecksumAsync(file, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Checks a backup in the only way which proves something: it's restored and compared.</summary>
    /// <param name="file">The file.</param>
    /// <param name="checksum">The SHA-256 the file had, or <see langword="null"/> to only look at the content.</param>
    /// <param name="expected">What the database contained.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The problems; empty if the backup is good.</returns>
    public async Task<IReadOnlyList<string>> CheckBackupAsync(string file, string? checksum, DatabaseParitySnapshot expected, CancellationToken cancellationToken)
    {
        if (checksum is not null && await ReadChecksumAsync(file, cancellationToken).ConfigureAwait(false) != checksum)
        {
            return ["the file isn't the one which was written"];
        }

        var database = "hnmo_restored_" + Guid.NewGuid().ToString("N")[..12];
        await this.ExecuteAsync($"CREATE DATABASE \"{database}\" TEMPLATE template0", cancellationToken).ConfigureAwait(false);
        try
        {
            if (await this.RunAsync("pg_restore", ["--exit-on-error", "-d", database, file], cancellationToken).ConfigureAwait(false) is { } error)
            {
                return [error];
            }

            return expected.FindDifferences(await DatabaseParitySnapshot.ReadAsync(this.ConnectionString(database), cancellationToken: cancellationToken).ConfigureAwait(false), alsoStructure: true);
        }
        finally
        {
            await this.ExecuteAsync($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Runs a statement in the maintenance database.</summary>
    /// <param name="sql">The statement.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public Task ExecuteAsync(string sql, CancellationToken cancellationToken) => this.ExecuteAsync("postgres", sql, cancellationToken);

    /// <summary>Runs a statement in a database.</summary>
    /// <param name="database">The name of the database.</param>
    /// <param name="sql">The statement.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task ExecuteAsync(string database, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(this.ConnectionString(database));
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadChecksumAsync(string file, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    private async Task<string?> RunAsync(string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var settings = new NpgsqlConnectionStringBuilder(server);
        var start = new ProcessStartInfo(Path.Combine(programs, OperatingSystem.IsWindows() ? program + ".exe" : program)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        start.Environment["PGPASSWORD"] = settings.Password;
        foreach (var argument in new[] { "-h", settings.Host!, "-p", settings.Port.ToString(CultureInfo.InvariantCulture), "-U", settings.Username! }.Concat(arguments))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        try
        {
            var errors = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0 ? null : $"{program} failed: {errors.Trim()}";
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }
}
