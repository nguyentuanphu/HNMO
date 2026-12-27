// <copyright file="SharedCoinUpkeep.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Keeps the shared coins free of coin changes left open, as long as the program runs: a season marks that it runs and
/// settles its own leftovers, the program that owns the shared database settles those of the seasons which don't run.
/// </summary>
public sealed class SharedCoinUpkeep : IAsyncDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    // Two rounds of the mark: a season that lost its mark has set it again before its coin changes are old enough.
    private static readonly TimeSpan MinimumAge = TimeSpan.FromSeconds(60);

    private readonly SharedCoinRealmPresence? _presence;
    private readonly SharedCoinLeftoverRecovery _recovery;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<string> _reportedPending = new(StringComparer.Ordinal);
    private Task _loop = Task.CompletedTask;
    private bool _failed;

    private SharedCoinUpkeep(SharedCoinRealmPresence? presence, SharedCoinLeftoverRecovery recovery, ILogger logger)
    {
        this._presence = presence;
        this._recovery = recovery;
        this._logger = logger;
    }

    /// <summary>Starts the upkeep. A season's running mark is set when this returns, unless the log says otherwise.</summary>
    /// <param name="sharedConnectionString">The connection string of the shared database.</param>
    /// <param name="ownRealm">The season this program runs next to the shared database; <c>null</c> for the program that owns the shared database.</param>
    /// <param name="ownSeasonConnectionString">The connection string of the own season's database, with <paramref name="ownRealm"/>.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token of the start.</param>
    /// <param name="resolveSharedConnectionString">Optional resolver returning the current shared connection string.</param>
    /// <param name="resolveOwnSeasonConnectionString">Optional resolver returning the current own season connection string.</param>
    /// <returns>The running upkeep; dispose it when the program ends.</returns>
    public static async Task<SharedCoinUpkeep> StartAsync(
        string sharedConnectionString,
        string? ownRealm,
        string? ownSeasonConnectionString,
        ILogger logger,
        CancellationToken cancellationToken,
        Func<string>? resolveSharedConnectionString = null,
        Func<string?>? resolveOwnSeasonConnectionString = null)
    {
        var presence = ownRealm is null ? null : new SharedCoinRealmPresence(sharedConnectionString, ownRealm, resolveSharedConnectionString);
        var upkeep = new SharedCoinUpkeep(presence, new SharedCoinLeftoverRecovery(sharedConnectionString, ownRealm, ownSeasonConnectionString, logger, resolveSharedConnectionString, resolveOwnSeasonConnectionString), logger);
        if (presence is not null)
        {
            try
            {
                await presence.EnsureHeldAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // The coin changes are still safe: each one holds its own lock while it is worked on. Tried again soon.
                logger.LogWarning(ex, "Shared coins: the mark that this season runs could not be set yet; it is tried again.");
            }
        }

        upkeep._loop = Task.Run(upkeep.RunAsync, CancellationToken.None);
        return upkeep;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await this._stop.CancelAsync().ConfigureAwait(false);
        await this._loop.ConfigureAwait(false);
        if (this._presence is not null)
        {
            await this._presence.DisposeAsync().ConfigureAwait(false);
        }

        this._stop.Dispose();
    }

    private async Task RunAsync()
    {
        while (!this._stop.IsCancellationRequested)
        {
            try
            {
                if (this._presence is not null)
                {
                    await this._presence.EnsureHeldAsync(this._stop.Token).ConfigureAwait(false);
                }

                this.Log(await this._recovery.ResolveAsync(MinimumAge, this._stop.Token).ConfigureAwait(false));
                this._failed = false;
            }
            catch (Exception ex)
            {
                if (!this._stop.IsCancellationRequested && !this._failed)
                {
                    this._failed = true; // once, not every round
                    this._logger.LogWarning(ex, "Shared coins: open coin changes could not be checked; it is tried again.");
                }
            }

            try
            {
                await Task.Delay(Interval, this._stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Log(SharedCoinLeftoverReport report)
    {
        if (report.Committed.Count > 0 || report.RolledBack.Count > 0)
        {
            this._logger.LogInformation(
                "Shared coins: settled open coin changes from the season's receipts: {Committed} completed, {RolledBack} taken back.",
                report.Committed.Count,
                report.RolledBack.Count);
        }

        var pending = report.KeptPending.Where(gid => !this._reportedPending.Contains(gid)).ToList();
        if (pending.Count > 0)
        {
            this._logger.LogWarning(
                "Shared coins: {Count} open coin change(s) can't be settled, because the season's database gives no certain answer; they stay open: {Gids}.",
                pending.Count,
                string.Join(", ", pending));
        }

        this._reportedPending.Clear();
        this._reportedPending.UnionWith(report.KeptPending);
    }
}
