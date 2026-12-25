// <copyright file="ActivityLogRetentionService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Periodically archives expired <c>activityLog.entry</c> rows in this realm process's PostgreSQL database
/// (<c>expires_at_utc &lt;= utcNow</c>), independent of whether <c>ActivityLogPlugIn</c> is enabled.
/// </summary>
internal sealed class ActivityLogRetentionService : BackgroundService
{
    internal static readonly TimeSpan Every = TimeSpan.FromHours(6);

    private static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(15);

    private readonly ILogger<ActivityLogRetentionService> _logger;

    /// <summary>Initializes a new instance of the <see cref="ActivityLogRetentionService"/> class.</summary>
    /// <param name="logger">The logger.</param>
    public ActivityLogRetentionService(ILogger<ActivityLogRetentionService> logger)
    {
        this._logger = logger;
    }

    /// <summary>Gets or sets the initial wait before the first sweep.</summary>
    internal TimeSpan FirstSweepWait { get; set; } = FirstWait;

    /// <summary>Gets or sets the wait between sweeps.</summary>
    internal TimeSpan SweepInterval { get; set; } = Every;

    /// <summary>Runs one expiry-archival pass against this process's database backends without reloading rows into memory.</summary>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Number of archived rows.</returns>
    internal int RunOnce(DateTime utcNow)
    {
        if (!HnmoPlayerStateRowStoreRegistry.HasPostgresFactory)
        {
            return 0;
        }

        var defaultKey = HnmoStateStore.ResolveStateFilePath(null);
        var defaultBackend = string.IsNullOrWhiteSpace(defaultKey)
            ? null
            : HnmoPlayerStateRowStoreRegistry.GetBackend(defaultKey);

        var archived = HnmoPlayerStateRowStoreRegistry.ArchiveAll(utcNow, ActivityLogStore.FeatureKey);
        if (defaultBackend is not null && archived == 0)
        {
            // Ensure default realm DB key was materialized and checked.
            _ = defaultBackend;
        }

        return archived;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Yield();
            var nextRun = DateTime.UtcNow + this.FirstSweepWait;
            while (!stoppingToken.IsCancellationRequested)
            {
                var wait = nextRun - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                try
                {
                    var archived = this.RunOnce(DateTime.UtcNow);
                    if (archived > 0)
                    {
                        this._logger.LogInformation("Activity log retention: archived {Count} expired rows in realm {Season}.", archived, HnmoSeasonInstance.Current);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    this._logger.LogWarning(ex, "Activity log retention: failed to archive expired rows; retrying on next cycle.");
                }

                nextRun = DateTime.UtcNow + this.SweepInterval;
            }
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }
}
