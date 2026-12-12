// <copyright file="ItemTraceScanService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// K4: writes the item trace baseline at start (items that exist now are not reported later), then runs the
/// missing-origin scan once a day in the background. Each process scans its own database.
/// </summary>
internal sealed class ItemTraceScanService : BackgroundService
{
    /// <summary>The wait between scans.</summary>
    internal static readonly TimeSpan Every = TimeSpan.FromHours(24);

    private static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(15);

    private readonly ILogger<ItemTraceScanService> _logger;

    /// <summary>Initializes a new instance of the <see cref="ItemTraceScanService"/> class.</summary>
    /// <param name="logger">The logger.</param>
    public ItemTraceScanService(ILogger<ItemTraceScanService> logger)
    {
        this._logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!ItemTraceScan.IsAvailable)
        {
            return;
        }

        try
        {
            await Task.Yield();
            try
            {
                var baseline = await ItemTraceScan.EnsureBaselineAsync(stoppingToken).ConfigureAwait(false);
                this._logger.LogInformation("Item trace (K4): tracking baseline {Baseline:u}; items from before it are not reported.", baseline);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this._logger.LogWarning(ex, "Item trace (K4): the baseline could not be written now; the first scan will try again.");
            }

            await Task.Delay(FirstWait, stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                var result = await ItemTraceScan.RunAsync("Scheduled", stoppingToken).ConfigureAwait(false);
                if (result?.Error is { } error)
                {
                    this._logger.LogWarning("Item trace (K4): the daily scan failed: {Error}", error);
                }
                else if (result is not null && result.MissingCount > 0)
                {
                    this._logger.LogWarning("Item trace (K4): {Count} items have no origin record (made outside the game, or their origin write was dropped). See the Item trace page.", result.MissingCount);
                }

                await Task.Delay(Every, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }
}
