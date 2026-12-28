// <copyright file="WorldDataMoveCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.Initialization;
using Microsoft.Extensions.Logging;

/// <summary>
/// Runs <see cref="WorldDataMove"/> as the only task of this process (<c>--move-world-data</c>, <c>--move-world-data-back</c>).
/// The launcher starts it and reads its lines.
/// </summary>
internal static class WorldDataMoveCommand
{
    /// <summary>The exit code when the data is where it should be.</summary>
    internal const int Succeeded = 0;

    /// <summary>The exit code when nothing was changed; the last line names the reason.</summary>
    internal const int Refused = 1;

    /// <summary>Gets the direction which the arguments ask for.</summary>
    /// <param name="args">The arguments.</param>
    /// <returns><c>false</c> for the move, <c>true</c> for the way back, <c>null</c> when it's a normal start.</returns>
    internal static bool? Find(IReadOnlyCollection<string> args)
        => args.Contains(WorldDataMove.MoveBackArgument, StringComparer.OrdinalIgnoreCase) ? true
            : args.Contains(WorldDataMove.MoveArgument, StringComparer.OrdinalIgnoreCase) ? false
            : null;

    /// <summary>Runs the move or the way back.</summary>
    /// <param name="isWayBack">Whether the data is brought back.</param>
    /// <param name="output">Receives the lines for the launcher.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The exit code.</returns>
    internal static async Task<int> RunAsync(bool isWayBack, TextWriter output, CancellationToken cancellationToken)
    {
        WorldDataMoveResult result;
        using (var loggerFactory = LoggerFactory.Create(static builder => builder.AddSimpleConsole(static o => o.SingleLine = true)))
        {
            var logger = loggerFactory.CreateLogger(nameof(WorldDataMove));
            if (!ConnectionConfigurator.IsInitialized)
            {
                await new ConfigFileDatabaseConnectionStringProvider().InitializeAsync(cancellationToken).ConfigureAwait(false);
            }
            if (HnmoSeasonInstance.Current != HnmoSeasonInstance.SeasonSix
                || !HnmoSeasonInstance.IsSplitSeasonSixEnabled()
                || PersistenceContextProvider.ResolveConnectionString() is not { Length: > 0 } realm)
            {
                result = new WorldDataMoveResult(false, WorldDataMoveReason.Failed, "Season 6.3 with its own database isn't configured.");
            }
            else
            {
                var shared = ConnectionConfigurator.SharedDatabaseConnectionString(realm, hostSetsPoolSize: true);
                var progress = new LineProgress(output);
                var save = HnmoSaveFolder.Default.Directory;
                result = await RecoverAsync(shared, realm, logger, cancellationToken).ConfigureAwait(false)
                    ?? (isWayBack
                        ? await WorldDataMove.MoveBackAsync(shared, realm, save, logger, progress, cancellationToken).ConfigureAwait(false)
                        : await WorldDataMove.MoveAsync(shared, realm, save, logger, progress, cancellationToken).ConfigureAwait(false));
            }
        }

        // The last line, after everything the logger still had to write.
        await output.WriteLineAsync(WorldDataMove.Format(new WorldDataMoveLine(null, 0, 0, result))).ConfigureAwait(false);
        await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        return result.Ok ? Succeeded : Refused;
    }

    /// <summary>
    /// Puts the data of an interrupted snapshot restore back first, because a database which waits in a copy would look
    /// missing or empty to the move.
    /// </summary>
    /// <returns>The reason to stop, or <c>null</c>.</returns>
    private static async Task<WorldDataMoveResult?> RecoverAsync(string shared, string realm, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            await PostgresBootstrap.RecoverInterruptedSwapIfMissingAsync(shared, logger, cancellationToken).ConfigureAwait(false);
            await PostgresBootstrap.RecoverInterruptedSwapIfMissingAsync(realm, logger, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (Npgsql.NpgsqlException ex)
        {
            logger.LogError(ex, "Couldn't check for an interrupted snapshot restore; no data is moved.");
            return new WorldDataMoveResult(false, WorldDataMoveReason.Failed, ex.Message);
        }
    }

    /// <summary>Writes the progress at once; <see cref="Progress{T}"/> would do it later, in any order.</summary>
    private sealed class LineProgress(TextWriter output) : IProgress<SplitMigrationProgress>
    {
        public void Report(SplitMigrationProgress value)
        {
            output.WriteLine(WorldDataMove.Format(new WorldDataMoveLine(WorldDataMove.NameOf(value.Step), value.TablesDone, value.TablesTotal)));
            output.Flush();
        }
    }
}
