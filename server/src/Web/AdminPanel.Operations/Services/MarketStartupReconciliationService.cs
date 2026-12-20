// <copyright file="MarketStartupReconciliationService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Reconciles stranded <see cref="MarketPendingPurchase"/> reservations and queued
/// <see cref="MarketPendingCoinPayout"/> seller coin payouts when the server starts.
/// </summary>
public sealed class MarketStartupReconciliationService(
    ILogger<MarketStartupReconciliationService> logger,
    IPersistenceContextProvider? persistence = null,
    IDataSource<GameConfiguration>? gameConfigurationSource = null,
    ISharedPersistenceContextProvider? sharedPersistence = null) : IHostedService
{
    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (persistence is null || gameConfigurationSource is null)
        {
            return;
        }

        try
        {
            var marketCfg = await ReadMarketConfigurationAsync(persistence, logger, cancellationToken).ConfigureAwait(false);
            var resolvedPath = HnmoStateStore.ResolveStateFilePath(marketCfg.FileName);
            if (resolvedPath is null || !File.Exists(resolvedPath))
            {
                return;
            }

            var store = MarketStore.Open(marketCfg.FileName);
            var hasPending = store.Read(d => d.PendingPurchases.Count > 0 || d.PendingCoinPayouts.Count > 0);
            if (!hasPending)
            {
                return;
            }

            var gameConfig = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
            if (gameConfig is null)
            {
                return;
            }

            var engine = new MarketEngine(marketCfg, store, enabled: true);
            await MarketReconciler.ReconcilePendingPurchasesAsync(
                engine,
                persistence,
                sharedPersistence,
                gameConfig,
                logger,
                TimeSpan.Zero,
                cancellationToken).ConfigureAwait(false);
            await MarketReconciler.ReconcileCoinPayoutsAsync(
                engine,
                persistence,
                sharedPersistence,
                gameConfig,
                logger,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Market startup reconciliation failed; periodic game ticks will retry.");
        }
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async ValueTask<MarketConfiguration> ReadMarketConfigurationAsync(IPersistenceContextProvider persistence, ILogger logger, CancellationToken cancellationToken)
    {
        var cfg = new MarketConfiguration();
        using var context = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        var configs = await context.GetAsync<PlugInConfiguration>(cancellationToken).ConfigureAwait(false);
        var saved = configs.SingleOrDefault(c => c.TypeId == typeof(MarketPlugIn).GUID);
        if (string.IsNullOrWhiteSpace(saved?.CustomConfiguration))
        {
            return cfg;
        }

        try
        {
            if (saved.GetConfiguration<MarketConfiguration>(null) is { } parsed)
            {
                return parsed;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or JsonException)
        {
            try
            {
                if (JsonNode.Parse(saved.CustomConfiguration) is JsonObject obj
                    && (obj["FileName"]?.GetValue<string>() ?? obj["fileName"]?.GetValue<string>()) is { Length: > 0 } customFile)
                {
                    cfg.FileName = customFile;
                }
            }
            catch (Exception parseEx) when (parseEx is JsonException or InvalidOperationException or FormatException)
            {
                logger.LogWarning(parseEx, "Market startup reconciliation: ignoring malformed MarketPlugIn configuration; using default file name.");
            }
        }

        return cfg;
    }
}
