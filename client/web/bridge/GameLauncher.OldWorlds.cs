// <copyright file="GameLauncher.OldWorlds.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Globalization;
using System.Text.RegularExpressions;
using HNMO.Interfaces;

/// <content>
/// The databases which were set aside when the Season 6.3 data moved (OldWorldDatabase in the server names them). Nothing
/// reads them; the backup page lists them, and only the host's click deletes one.
/// </content>
internal sealed partial class GameLauncher
{
    private string SeasonSixDatabaseName => this.HostSeasonDatabaseName(HnmoSeasonInstance.SeasonSix, standaloneSharedHost: true);

    /// <summary>Lists the databases which were set aside, the newest first.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The databases; none, when the database server doesn't run.</returns>
    internal async Task<IReadOnlyList<OldWorldView>> ListOldWorldsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var rows = await this.AskMaintenanceAsync("SELECT datname || '|' || pg_database_size(oid) FROM pg_database WHERE NOT datistemplate AND datname LIKE '%\\_old\\_%';", cancellationToken).ConfigureAwait(false);
            var known = new[] { this.SharedDatabaseName(), MainDatabaseName, this.SeasonSixDatabaseName }.Distinct(StringComparer.Ordinal).ToArray();
            var result = new List<OldWorldView>();
            foreach (var row in rows.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var separator = row.LastIndexOf('|');
                if (separator > 0
                    && long.TryParse(row[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var size)
                    && ParseOldWorldName(row[..separator], known, this.SeasonSixDatabaseName) is { } old)
                {
                    result.Add(new OldWorldView(row[..separator], old.IsSeasonSixOnly, old.AtUtc, size));
                }
            }

            return [.. result.OrderByDescending(old => old.AtUtc)];
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            logger.LogInformation("The old copies of the Season 6.3 data couldn't be listed: {Reason}", ex.Message);
            return [];
        }
    }

    /// <summary>Deletes one database which was set aside. Every other name is refused.</summary>
    /// <param name="name">The name, as <see cref="ListOldWorldsAsync"/> gives it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if it was deleted; <c>false</c>, if there's no such old copy.</returns>
    internal async Task<bool> DeleteOldWorldAsync(string name, CancellationToken cancellationToken)
    {
        await this._lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false); // not while the data moves
        try
        {
            if ((await this.ListOldWorldsAsync(cancellationToken).ConfigureAwait(false)).All(old => old.Name != name))
            {
                return false;
            }

            // The name is one of the list: letters, digits and underscores of a database of HNMO.
            await this.AskMaintenanceAsync($"DROP DATABASE \"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\";", cancellationToken).ConfigureAwait(false);
            logger.LogInformation("The host deleted the old copy {Name}.", name);
            return true;
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    /// <summary>Reads the name of a database which was set aside.</summary>
    /// <param name="name">The name.</param>
    /// <param name="databases">The databases which are set aside.</param>
    /// <returns>Whether it holds only Season 6.3, and when it was set aside; <c>null</c> for any other database.</returns>
    internal static (bool IsSeasonSixOnly, DateTime AtUtc)? ParseOldWorldName(string name, IReadOnlyCollection<string> databases, string? seasonSixDatabase = null)
        => OldWorldNameRegex().Match(name) is { Success: true } match
            && databases.Contains(match.Groups["database"].Value, StringComparer.Ordinal)
            && DateTime.TryParseExact(match.Groups["time"].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
                ? (match.Groups["database"].Value == (seasonSixDatabase ?? HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.DefaultDatabaseName, splitSeasonSix: true)), time)
                : null;

    [GeneratedRegex("^(?<database>.+)_old_(?<time>[0-9]{14})$", RegexOptions.CultureInvariant)]
    private static partial Regex OldWorldNameRegex();

    private Task<string> AskMaintenanceAsync(string sql, CancellationToken cancellationToken)
        => RunPsqlAsync(this.PostgresTool("psql"), options.DatabasePort, this.CurrentDatabasePassword(), "postgres", ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", sql], cancellationToken);
}

/// <summary>A database which was set aside.</summary>
/// <param name="Name">The name.</param>
/// <param name="IsSeasonSixOnly">Whether it holds only Season 6.3; otherwise the accounts of then too.</param>
/// <param name="AtUtc">When it was set aside.</param>
/// <param name="SizeBytes">The size.</param>
internal sealed record OldWorldView(string Name, bool IsSeasonSixOnly, DateTime AtUtc, long SizeBytes);

/// <summary>Asks to delete an <see cref="OldWorldView"/>.</summary>
/// <param name="Name">The name.</param>
internal sealed record OldWorldDeleteRequest(string Name);
