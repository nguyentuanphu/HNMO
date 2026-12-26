// <copyright file="HnmoStateRetentionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Scheduled daily archival plug-in that moves finished seasonal/race entries and expired gift-code claims older than
/// <see cref="HnmoStateRetentionConfiguration.ArchiveFinishedDataAfterDays"/> from <c>hnmo.player_feature_state</c>
/// into <c>hnmo.archived_feature_state</c>.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoStateRetentionPlugIn_Name), Description = nameof(PlugInResources.HnmoStateRetentionPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C4A7E219-8B35-4F1D-9E60-2A8D4C7F109B")]
public sealed class HnmoStateRetentionPlugIn :
    IPeriodicTaskPlugIn,
    ISupportCustomConfiguration<HnmoStateRetentionConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private const string SectionKey = "stateRetention";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private long _lastTickTicks;

    /// <inheritdoc />
    public HnmoStateRetentionConfiguration? Configuration { get; set; }

    /// <summary>Reads retention metadata from <see cref="HnmoStateStore"/>.</summary>
    /// <param name="fileName">State file name.</param>
    /// <returns>Metadata snapshot.</returns>
    public static HnmoStateRetentionMetadata ReadMetadata(string? fileName)
    {
        var store = HnmoStateStore.Open(fileName);
        return store?.ReadSection<HnmoStateRetentionMetadata>(SectionKey, JsonOptions) ?? new HnmoStateRetentionMetadata();
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new HnmoStateRetentionConfiguration();

    /// <inheritdoc />
    public void ForceStart() => Interlocked.Exchange(ref this._lastTickTicks, 0);

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var now = DateTime.UtcNow;
        var last = Interlocked.Read(ref this._lastTickTicks);
        if (now.Ticks - last < TimeSpan.FromHours(6).Ticks)
        {
            return ValueTask.CompletedTask;
        }

        try
        {
            this.ArchiveNow(now);
            Interlocked.Exchange(ref this._lastTickTicks, now.Ticks);
        }
        catch (Exception ex)
        {
            gameContext.LoggerFactory.CreateLogger<HnmoStateRetentionPlugIn>()
                .LogWarning(ex, "Player state archival failed; it will retry on the next tick.");
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Executes an immediate archival sweep using current configuration.</summary>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Number of archived rows.</returns>
    public int ArchiveNow(DateTime utcNow)
    {
        var cfg = this.Configuration ?? new HnmoStateRetentionConfiguration();
        var days = Math.Max(1, cfg.ArchiveFinishedDataAfterDays);
        var cutoff = utcNow.AddDays(-days);
        var store = HnmoStateStore.Open(cfg.FileName);
        int backendCount;
        if (store is not null)
        {
            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(store.FilePath);
            // ActivityLog entries already bake their retention TTL into expires_at_utc, so archive them at utcNow
            // instead of waiting an extra ArchiveFinishedDataAfterDays window.
            backendCount = backend.ArchiveExpired(utcNow, ActivityLogStore.FeatureKey);
            backendCount += backend.ArchiveExpired(cutoff);
        }
        else
        {
            backendCount = HnmoPlayerStateRowStoreRegistry.ArchiveAll(utcNow, ActivityLogStore.FeatureKey);
            backendCount += HnmoPlayerStateRowStoreRegistry.ArchiveAll(cutoff);
        }

        if (store is not null)
        {
            var meta = store.ReadSection<HnmoStateRetentionMetadata>(SectionKey, JsonOptions) ?? new HnmoStateRetentionMetadata();
            meta.LastArchivedAtUtc = utcNow;
            meta.LastArchivedCount = backendCount;
            meta.TotalArchivedCount += backendCount;
            store.WriteSection(SectionKey, meta, JsonOptions);
        }

        return backendCount;
    }
}
