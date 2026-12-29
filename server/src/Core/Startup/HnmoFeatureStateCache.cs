// <copyright file="HnmoFeatureStateCache.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.Persistence.EntityFramework.Originals;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>Caches 1.0.9 <c>hnmo.player_feature_state</c> rows loaded at realm startup and wires loaders into active plug-ins.</summary>
public sealed class HnmoFeatureStateCache
{
    private static readonly string[] KnownFeatures =
    [
        MultiVaultPlugIn.SectionKey,
        AccountSafetyPlugIn.FeatureStateAccountKey,
    ];

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _rows = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the cached raw JSON payload for <paramref name="feature"/> and <paramref name="scopeId"/>, or <c>null</c>.</summary>
    /// <param name="feature">The feature key (for example <c>multiVault.account</c>).</param>
    /// <param name="scopeId">The scope identifier (for example an account login name).</param>
    /// <returns>The raw payload JSON, or <c>null</c> if not cached.</returns>
    public string? GetPayload(string feature, string scopeId)
    {
        if (string.IsNullOrWhiteSpace(feature) || string.IsNullOrWhiteSpace(scopeId))
        {
            return null;
        }

        return this._rows.TryGetValue(feature, out var scopes) && scopes.TryGetValue(scopeId, out var json)
            ? json
            : null;
    }

    /// <summary>Replaces all cached rows for <paramref name="feature"/>.</summary>
    /// <param name="feature">The feature key.</param>
    /// <param name="rows">The rows to cache (scope ID to raw JSON payload).</param>
    public void SetFeatureRows(string feature, IEnumerable<KeyValuePair<string, string>> rows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feature);
        ArgumentNullException.ThrowIfNull(rows);

        var map = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (scopeId, payloadJson) in rows)
        {
            if (!string.IsNullOrWhiteSpace(scopeId) && !string.IsNullOrWhiteSpace(payloadJson))
            {
                map[scopeId] = payloadJson;
            }
        }

        this._rows[feature] = map;
    }

    /// <summary>Loads all known 1.0.9 feature-state rows from PostgreSQL, handling missing <c>hnmo.player_feature_state</c> (<c>42P01</c>) gracefully.</summary>
    /// <param name="connectionString">The PostgreSQL connection string for the realm.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of rows loaded across all features.</returns>
    public async Task<int> LoadFromDatabaseAsync(string connectionString, ILogger logger, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return 0;
        }

        var loaded = 0;
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            foreach (var feature in KnownFeatures)
            {
                var rows = await HnmoPlayerFeatureStateReader.ReadAllAsync(connection, feature, cancellationToken).ConfigureAwait(false);
                this.SetFeatureRows(feature, rows.Select(r => new KeyValuePair<string, string>(r.ScopeId, r.PayloadJson)));
                loaded += rows.Count;
            }

            if (loaded > 0)
            {
                logger.LogInformation("Loaded {Count} 1.0.9 feature-state rows across {FeatureCount} features.", loaded, KnownFeatures.Length);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (HnmoPlayerFeatureStateReader.IsMissingTableError(ex))
        {
            logger.LogDebug("Table hnmo.player_feature_state does not exist; skipping 1.0.9 feature-state preload.");
        }
#pragma warning disable CA1031 // Failure to preload legacy feature state must not prevent the realm host or panel from starting.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogWarning(ex, "Failed to preload 1.0.9 feature-state rows; continuing with empty cache.");
        }

        return loaded;
    }

    /// <summary>Wires this cache's payload loaders into active feature plug-ins without overwriting an explicitly set loader.</summary>
    /// <param name="plugInManager">The plug-in manager.</param>
    public void WirePlugIns(PlugInManager plugInManager)
    {
        ArgumentNullException.ThrowIfNull(plugInManager);
        foreach (var plugIn in plugInManager.GetActivePlugInsOf<IFeaturePlugIn>())
        {
            switch (plugIn)
            {
                case MultiVaultPlugIn multiVault:
                    multiVault.FeatureStatePayloadLoader ??= login => this.GetPayload(MultiVaultPlugIn.SectionKey, login);
                    break;
                case AccountSafetyPlugIn accountSafety:
                    accountSafety.FeatureStatePayloadLoader ??= login => this.GetPayload(AccountSafetyPlugIn.FeatureStateAccountKey, login);
                    break;
            }
        }
    }
}
