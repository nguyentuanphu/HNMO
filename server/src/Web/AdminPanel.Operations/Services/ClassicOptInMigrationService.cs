// <copyright file="ClassicOptInMigrationService.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Runs the one-time Classic 0.97d migration on startup: if Market, Escrow, or VIP was already
/// in active use before the update, keeps <c>ClassicOptIn = true</c> for that function and marks
/// <c>ClassicOptInMigrated = true</c> so the host's choice is never overwritten afterwards.
/// </summary>
public sealed class ClassicOptInMigrationService(
    ILogger<ClassicOptInMigrationService> logger,
    IPersistenceContextProvider? persistence = null) : IHostedService
{
    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (persistence is null || !ClassicRules.Active)
        {
            return;
        }

        try
        {
            using var context = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false);
            var configs = (await context.GetAsync<PlugInConfiguration>(cancellationToken).ConfigureAwait(false)).ToList();
            var changed = false;

            changed |= MigrateMarket(configs.FirstOrDefault(c => c.TypeId == typeof(MarketPlugIn).GUID), context);
            changed |= MigrateEscrow(configs.FirstOrDefault(c => c.TypeId == typeof(EscrowContractsPlugIn).GUID), context);
            changed |= MigrateVip(configs.FirstOrDefault(c => c.TypeId == typeof(VipPlugIn).GUID), context);

            if (changed)
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                logger.LogInformation("Applied one-time Classic 0.97d opt-in migration for active Market/Escrow/VIP functions.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Classic 0.97d opt-in migration did not complete on startup; will retry next start.");
        }
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static bool MigrateMarket(PlugInConfiguration? row, IContext context)
    {
        if (row is null)
        {
            return false;
        }

        var cfg = row.GetConfiguration<MarketConfiguration>(null) ?? new MarketConfiguration();
        if (cfg.ClassicOptInMigrated)
        {
            return false;
        }

        var hasActive = false;
        var path = HnmoStateStore.ResolveStateFilePath(cfg.FileName);
        if (path is not null && File.Exists(path))
        {
            hasActive = MarketStore.Open(cfg.FileName).Read(d =>
                d.Listings.Count > 0
                || d.PendingDeliveries.Count > 0
                || d.PendingZen.Count > 0
                || d.PendingCoinPayouts.Count > 0
                || d.PendingPurchases.Count > 0);
        }

        if (!ClassicOptInMigration.ApplyOnce(cfg, isClassic: true, hasActive))
        {
            return false;
        }

        row.SetConfiguration(cfg, null);
        return true;
    }

    private static bool MigrateEscrow(PlugInConfiguration? row, IContext context)
    {
        if (row is null)
        {
            return false;
        }

        var cfg = row.GetConfiguration<EscrowConfiguration>(null) ?? new EscrowConfiguration();
        if (cfg.ClassicOptInMigrated)
        {
            return false;
        }

        var hasActive = false;
        var path = HnmoStateStore.ResolveStateFilePath(cfg.FileName);
        if (path is not null && File.Exists(path))
        {
            hasActive = EscrowStore.Open(cfg.FileName).Read(d =>
                d.Contracts.Any(c => c.Status is EscrowContractStatus.Open or EscrowContractStatus.Frozen or EscrowContractStatus.ReservedForPayment or EscrowContractStatus.BuyerMarkedPaid or EscrowContractStatus.Disputed)
                || d.OwedDeliveries.Count > 0
                || d.TradeCreditAccounts.Values.Any(c => c.SpendableUnits > 0 || c.LockedCashOutUnits > 0));
        }

        if (!ClassicOptInMigration.ApplyOnce(cfg, isClassic: true, hasActive))
        {
            return false;
        }

        row.SetConfiguration(cfg, null);
        return true;
    }

    private static bool MigrateVip(PlugInConfiguration? row, IContext context)
    {
        if (row is null)
        {
            return false;
        }

        var cfg = row.GetConfiguration<VipConfiguration>(null) ?? new VipConfiguration();
        if (cfg.ClassicOptInMigrated)
        {
            return false;
        }

        var hasActive = VipStateStore.OpenHost().KnownAccountIds(DateTime.UtcNow).Count > 0;
        if (!ClassicOptInMigration.ApplyOnce(cfg, isClassic: true, hasActive))
        {
            return false;
        }

        row.SetConfiguration(cfg, null);
        return true;
    }
}
