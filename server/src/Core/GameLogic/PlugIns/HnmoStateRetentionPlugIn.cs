// <copyright file="HnmoStateRetentionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Configures retention and archival of finished HNMO JSON feature state.</summary>
[Guid("C4A7E219-8B35-4F1D-9E60-2A8D4C7F109B")]
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoStateRetentionPlugIn_Name), Description = nameof(PlugInResources.HnmoStateRetentionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class HnmoStateRetentionPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<HnmoStateRetentionConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <summary>The section key inside <c>hnmo-state.json</c>.</summary>
    public const string SectionKey = "stateRetention";

    /// <inheritdoc />
    public HnmoStateRetentionConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    internal IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new HnmoStateRetentionConfiguration();

    /// <summary>Reads persisted retention metadata from <see cref="StateStore"/>.</summary>
    /// <returns>The stored metadata or a new default instance.</returns>
    public HnmoStateRetentionMetadata ReadMetadata()
    {
        var cfg = this.Configuration ??= new();
        return this.StateStore.Read<HnmoStateRetentionMetadata>(cfg.FileName, SectionKey) ?? new();
    }

    /// <summary>Updates persisted retention metadata in <see cref="StateStore"/>.</summary>
    /// <param name="nowUtc">The execution timestamp in UTC.</param>
    /// <param name="archivedCount">How many finished entries were archived.</param>
    /// <returns>The updated metadata.</returns>
    public HnmoStateRetentionMetadata RecordPass(DateTime nowUtc, int archivedCount = 0)
    {
        var cfg = this.Configuration ??= new();
        _ = Math.Clamp(cfg.ArchiveFinishedDataAfterDays, 1, 3650);
        var clampedCount = Math.Max(0, archivedCount);
        return this.StateStore.Update<HnmoStateRetentionMetadata>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var next = existing ?? new();
                next.LastArchivedAtUtc = nowUtc.ToUniversalTime();
                next.LastArchivedCount = clampedCount;
                next.TotalArchivedCount += clampedCount;
                return next;
            });
    }
}
