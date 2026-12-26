// <copyright file="SharedPlugInSettingsContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Persisted configuration row for a host- or website-wide plug-in stored in <c>hnmo.shared_plugin_setting</c>.
/// </summary>
/// <param name="TypeId">The plug-in type GUID.</param>
/// <param name="IsActive">Whether the plug-in is enabled.</param>
/// <param name="CustomConfiguration">Optional JSON custom configuration payload.</param>
/// <param name="UpdatedUtc">The UTC timestamp when the row was last updated.</param>
public sealed record SharedPlugInSettingRecord(
    Guid TypeId,
    bool IsActive,
    string? CustomConfiguration,
    DateTime UpdatedUtc)
{
    /// <summary>
    /// Gets a value indicating whether the host saved it on the Shared Host. Else it was only taken over from the season
    /// which was the main one before (without a real time), and each season uses its own until the host saves it there.
    /// </summary>
    public bool IsSavedByHost => this.UpdatedUtc > DateTime.UnixEpoch;
}

/// <summary>
/// Reads and writes host- and website-wide plug-in settings shared across standalone host and realm processes.
/// </summary>
public interface ISharedPlugInSettingsStore
{
    /// <summary>
    /// Gets the stored shared setting for <paramref name="typeId"/>, or <see langword="null"/> if none exists.
    /// </summary>
    /// <param name="typeId">The plug-in type GUID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The stored record, or <see langword="null"/>.</returns>
    Task<SharedPlugInSettingRecord?> GetAsync(Guid typeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets all stored shared plug-in setting rows.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>All stored records ordered by <see cref="SharedPlugInSettingRecord.TypeId"/>.</returns>
    Task<IReadOnlyList<SharedPlugInSettingRecord>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a shared plug-in setting row idempotently.
    /// </summary>
    /// <param name="record">The setting record to store.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous write.</returns>
    Task UpsertAsync(SharedPlugInSettingRecord record, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the shared plug-in setting row for <paramref name="typeId"/>.
    /// </summary>
    /// <param name="typeId">The plug-in type GUID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> if a row was deleted; otherwise <see langword="false"/>.</returns>
    Task<bool> DeleteAsync(Guid typeId, CancellationToken cancellationToken = default);

    /// <summary>Gets the time of the newest change, so that a program which follows the settings reads them only after one.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The time; <see langword="null"/>, when there are no settings.</returns>
    async Task<DateTime?> GetLastChangeAsync(CancellationToken cancellationToken = default)
        => (await this.GetAllAsync(cancellationToken).ConfigureAwait(false)).Max(row => (DateTime?)row.UpdatedUtc);
}

/// <summary>
/// Canonical catalog of the 11 host- and website-wide plug-in GUIDs stored in <c>hnmo.shared_plugin_setting</c>.
/// Per-realm gameplay plug-ins (such as Market, Escrow, Jewel Bank, and Cash Shop) are intentionally excluded.
/// </summary>
public static class SharedPlugInSettingsCatalog
{
    /// <summary>GUID of <c>GameNamePlugIn</c>.</summary>
    public static readonly Guid GameNamePlugInId = new("5B7E2C1A-9D43-4F6E-8A21-3C0F7D9B4E62");

    /// <summary>GUID of <c>WebsitePlugIn</c>.</summary>
    public static readonly Guid WebsitePlugInId = new("7A3E9C51-2D84-4B6F-9E07-51C8D2A4F6B3");

    /// <summary>GUID of <c>NewsPlugIn</c>.</summary>
    public static readonly Guid NewsPlugInId = new("8F4625A0-F5EC-4D17-93C8-8437C75B4B19");

    /// <summary>GUID of <c>BankTopUpPlugIn</c>.</summary>
    public static readonly Guid BankTopUpPlugInId = new("C4F1A7D2-3B8E-4E59-9A16-7D2E5B3C8F41");

    /// <summary>GUID of <c>TopUpMilestonesPlugIn</c>.</summary>
    public static readonly Guid TopUpMilestonesPlugInId = new("8F32B710-4D6E-49B2-A517-3C8F90D14E55");

    /// <summary>GUID of <c>VipPlugIn</c>.</summary>
    public static readonly Guid VipPlugInId = new("B5EE9346-9ED8-4CC0-8CA2-2D0E27CA2081");

    /// <summary>GUID of <c>ActivityLogPlugIn</c>.</summary>
    public static readonly Guid ActivityLogPlugInId = new("6E2B8D14-4C93-4F81-9A70-5D3E1C8A2B04");

    /// <summary>GUID of <c>CommunityPlugIn</c>.</summary>
    public static readonly Guid CommunityPlugInId = new("8C2F4A71-6D3E-4B95-A1C8-5E7D2F9B0A36");

    /// <summary>GUID of <c>AccountSafetyPlugIn</c>.</summary>
    public static readonly Guid AccountSafetyPlugInId = new("8E4C1B27-6A3D-4F95-B0D2-73C9E15A4F68");

    /// <summary>GUID of <c>GiftCodesPlugIn</c>.</summary>
    public static readonly Guid GiftCodesPlugInId = new("6B2E9F41-3C7D-4A85-B1E0-92D4F57A6C13");

    /// <summary>GUID of <c>EventAlertsPlugIn</c>.</summary>
    public static readonly Guid EventAlertsPlugInId = new("F18B3A27-4C9D-46E0-9B51-7D2C8E6A4F90");

    /// <summary>
    /// Gets the immutable set of all 11 shared host/website plug-in GUIDs.
    /// </summary>
    public static IReadOnlySet<Guid> TypeIds { get; } = new HashSet<Guid>
    {
        GameNamePlugInId,
        WebsitePlugInId,
        NewsPlugInId,
        BankTopUpPlugInId,
        TopUpMilestonesPlugInId,
        VipPlugInId,
        ActivityLogPlugInId,
        CommunityPlugInId,
        AccountSafetyPlugInId,
        GiftCodesPlugInId,
        EventAlertsPlugInId,
    };

    /// <summary>
    /// Returns whether <paramref name="typeId"/> belongs to the shared host/website plug-in catalog.
    /// </summary>
    /// <param name="typeId">The plug-in type GUID.</param>
    /// <returns><see langword="true"/> if shared; otherwise <see langword="false"/>.</returns>
    public static bool IsShared(Guid typeId) => TypeIds.Contains(typeId);

    /// <summary>
    /// Returns whether <paramref name="plugInType"/> belongs to the shared host/website plug-in catalog.
    /// </summary>
    /// <param name="plugInType">The plug-in type.</param>
    /// <returns><see langword="true"/> if shared; otherwise <see langword="false"/>.</returns>
    public static bool IsShared(Type plugInType)
    {
        ArgumentNullException.ThrowIfNull(plugInType);
        return TypeIds.Contains(plugInType.GUID);
    }
}

/// <summary>
/// Process-wide optional registry holding the active <see cref="ISharedPlugInSettingsStore"/>.
/// When <see cref="Current"/> is <see langword="null"/>, callers read local <c>PlugInConfiguration</c> rows as before.
/// </summary>
public static class SharedPlugInSettingsRegistry
{
    private static ISharedPlugInSettingsStore? _current;

    /// <summary>
    /// Gets the currently configured shared plug-in settings store, if any.
    /// </summary>
    public static ISharedPlugInSettingsStore? Current => Volatile.Read(ref _current);

    /// <summary>
    /// Configures the active shared plug-in settings store.
    /// </summary>
    /// <param name="store">The store instance, or <see langword="null"/> to clear.</param>
    public static void Configure(ISharedPlugInSettingsStore? store) => Volatile.Write(ref _current, store);

    /// <summary>
    /// Temporarily replaces <see cref="Current"/> until the returned disposable is disposed. Intended for tests.
    /// </summary>
    /// <param name="store">The temporary store instance, or <see langword="null"/>.</param>
    /// <returns>A disposable that restores the previous store.</returns>
    public static IDisposable UseTemporarily(ISharedPlugInSettingsStore? store)
    {
        var previous = Interlocked.Exchange(ref _current, store);
        return new RestoreScope(previous);
    }

    private sealed class RestoreScope(ISharedPlugInSettingsStore? previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) == 0)
            {
                Volatile.Write(ref _current, previous);
            }
        }
    }
}

/// <summary>
/// Thread-safe in-memory <see cref="ISharedPlugInSettingsStore"/> implementation for tests and local harnesses.
/// </summary>
public sealed class InMemorySharedPlugInSettingsStore : ISharedPlugInSettingsStore
{
    private readonly ConcurrentDictionary<Guid, SharedPlugInSettingRecord> _rows = new();

    /// <inheritdoc />
    public Task<SharedPlugInSettingRecord?> GetAsync(Guid typeId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(this._rows.TryGetValue(typeId, out var row) ? row : null);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<SharedPlugInSettingRecord>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<SharedPlugInSettingRecord> snapshot = this._rows.Values.OrderBy(r => r.TypeId).ToList();
        return Task.FromResult(snapshot);
    }

    /// <inheritdoc />
    public Task UpsertAsync(SharedPlugInSettingRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        cancellationToken.ThrowIfCancellationRequested();
        var normalized = record with { UpdatedUtc = DateTime.SpecifyKind(record.UpdatedUtc.ToUniversalTime(), DateTimeKind.Utc) };
        this._rows[record.TypeId] = normalized;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> DeleteAsync(Guid typeId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(this._rows.TryRemove(typeId, out _));
    }
}
