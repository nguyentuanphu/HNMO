// <copyright file="ClassicOptInMigrationService.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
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
    private static readonly JsonSerializerOptions WriteJsonOptions = new();

    private static readonly JsonSerializerOptions ParseJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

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

            changed |= this.MigrateMarket(configs.FirstOrDefault(c => c.TypeId == typeof(MarketPlugIn).GUID));
            changed |= this.MigrateEscrow(configs.FirstOrDefault(c => c.TypeId == typeof(EscrowContractsPlugIn).GUID));
            var vipChangedLocal = await this.MigrateVipAsync(
                configs.FirstOrDefault(c => c.TypeId == typeof(VipPlugIn).GUID),
                cancellationToken).ConfigureAwait(false);
            changed |= vipChangedLocal;

            if (changed)
            {
                var saved = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                if (saved)
                {
                    ClassicOptInMigration.SetUncertain(typeof(MarketPlugIn).GUID, false);
                    ClassicOptInMigration.SetUncertain(typeof(EscrowContractsPlugIn).GUID, false);
                    ClassicOptInMigration.SetUncertain(typeof(VipPlugIn).GUID, false);
                    logger.LogInformation("Applied one-time Classic 0.97d opt-in migration for active Market/Escrow/VIP functions.");
                }
                else
                {
                    ClassicOptInMigration.SetUncertain(typeof(MarketPlugIn).GUID, true);
                    ClassicOptInMigration.SetUncertain(typeof(EscrowContractsPlugIn).GUID, true);
                    ClassicOptInMigration.SetUncertain(typeof(VipPlugIn).GUID, true);
                    logger.LogWarning("Classic 0.97d opt-in migration did not persist changes (SaveChangesAsync returned false); keeping functions enabled and will retry next start.");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            ClassicOptInMigration.SetUncertain(typeof(MarketPlugIn).GUID, true);
            ClassicOptInMigration.SetUncertain(typeof(EscrowContractsPlugIn).GUID, true);
            ClassicOptInMigration.SetUncertain(typeof(VipPlugIn).GUID, true);
            logger.LogError(ex, "Classic 0.97d opt-in migration failed on startup; keeping functions enabled and will retry at the next start.");
        }
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Parses stored plug-in JSON, stripping <c>$id</c>/<c>$ref</c>/<c>$values</c> reference wrappers.</summary>
    /// <typeparam name="T">The configuration type.</typeparam>
    /// <param name="stored">Raw JSON from database.</param>
    /// <returns>The parsed configuration, or <see langword="null"/> when empty.</returns>
    public static T? ParseConfig<T>(string? stored)
        where T : class =>
        string.IsNullOrWhiteSpace(stored)
            ? null
            : JsonSerializer.Deserialize<T>(WithoutReferences(JsonNode.Parse(stored)), ParseJsonOptions);

    private bool MigrateMarket(PlugInConfiguration? row)
    {
        if (row is null)
        {
            logger.LogDebug("ClassicOptInMigration: MarketPlugIn row not present yet; will retry next start.");
            return false;
        }

        var cfg = ParseConfig<MarketConfiguration>(row.CustomConfiguration) ?? new MarketConfiguration();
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
                || d.PendingPurchases.Count > 0
                || d.AuditLog.Count > 0);
        }

        if (!ClassicOptInMigration.ApplyOnce(cfg, isClassic: true, hasActive))
        {
            return false;
        }

        row.SetConfiguration(cfg, null);
        return true;
    }

    private bool MigrateEscrow(PlugInConfiguration? row)
    {
        if (row is null)
        {
            logger.LogDebug("ClassicOptInMigration: EscrowContractsPlugIn row not present yet; will retry next start.");
            return false;
        }

        var cfg = ParseConfig<EscrowConfiguration>(row.CustomConfiguration) ?? new EscrowConfiguration();
        if (cfg.ClassicOptInMigrated)
        {
            return false;
        }

        var hasActive = false;
        var path = HnmoStateStore.ResolveStateFilePath(cfg.FileName);
        if (path is not null && File.Exists(path))
        {
            hasActive = EscrowStore.Open(cfg.FileName).Read(d =>
                d.Contracts.Count > 0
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

    private async Task<bool> MigrateVipAsync(PlugInConfiguration? localRow, CancellationToken cancellationToken)
    {
        var sharedStore = SharedPlugInSettingsRegistry.Current;
        var sharedRecord = sharedStore is null
            ? null
            : await sharedStore.GetAsync(typeof(VipPlugIn).GUID, cancellationToken).ConfigureAwait(false);

        // Only use and update the shared VIP row when the host actually saved it (UpdatedUtc > UnixEpoch).
        // Otherwise leave the shared row untouched and migrate Classic's own local row only.
        var hostSavedShared = sharedRecord is { IsSavedByHost: true } ? sharedRecord : null;
        if (hostSavedShared is null && localRow is null)
        {
            logger.LogDebug("ClassicOptInMigration: VipPlugIn settings row not present yet; will retry next start.");
            return false;
        }

        var rawJson = hostSavedShared?.CustomConfiguration ?? localRow?.CustomConfiguration;
        var cfg = ParseConfig<VipConfiguration>(rawJson) ?? new VipConfiguration();
        if (cfg.ClassicOptInMigrated)
        {
            return false;
        }

        var nowUtc = DateTime.UtcNow;
        var hasActive = VipStateStore.OpenHost().KnownAccountIds(nowUtc).Count > 0
            || await this.HasActiveIsVipAsync(nowUtc, cancellationToken).ConfigureAwait(false);

        if (!ClassicOptInMigration.ApplyOnce(cfg, isClassic: true, hasActive))
        {
            return false;
        }

        // Write with default options (numeric enums) to match PlugInConfiguration.SetConfiguration / SharedSettingsFollower.
        var updatedJson = JsonSerializer.Serialize(cfg, WriteJsonOptions);
        if (sharedStore is not null && hostSavedShared is not null)
        {
            await sharedStore.UpsertAsync(hostSavedShared with { CustomConfiguration = updatedJson, UpdatedUtc = nowUtc }, cancellationToken).ConfigureAwait(false);
            if (localRow is null)
            {
                return false;
            }
        }

        if (localRow is not null)
        {
            localRow.SetConfiguration(cfg, null);
            return true;
        }

        return false;
    }

    private async Task<bool> HasActiveIsVipAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        if (persistence is null)
        {
            return false;
        }

        using var grantContext = persistence.CreateNewTypedContext(typeof(AccountAttributeGrant), false);
        var grants = await grantContext.GetAsync<AccountAttributeGrant>(cancellationToken).ConfigureAwait(false);
        if (grants.Any(g => g.Attribute?.Id == Stats.IsVip.Id && g.Value > 0 && g.IsValidAt(nowUtc)))
        {
            return true;
        }

        using var accountContext = persistence.CreateNewTypedContext(typeof(Account), false);
        var accounts = await accountContext.GetAsync<Account>(cancellationToken).ConfigureAwait(false);
        return accounts.Any(a => a.Attributes.Any(attr => attr.Definition?.Id == Stats.IsVip.Id && attr.Value > 0));
    }

    private static JsonNode? WithoutReferences(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj when obj["$values"] is JsonArray values:
                return WithoutReferences(values.DeepClone());
            case JsonObject obj:
                var result = new JsonObject();
                foreach (var (key, value) in obj)
                {
                    if (key is "$id" or "$ref")
                    {
                        continue;
                    }

                    result[key] = WithoutReferences(value?.DeepClone());
                }

                return result;
            case JsonArray array:
                var list = new JsonArray();
                foreach (var item in array)
                {
                    list.Add(WithoutReferences(item?.DeepClone()));
                }

                return list;
            default:
                return node;
        }
    }
}
