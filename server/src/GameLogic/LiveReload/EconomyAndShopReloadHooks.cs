// <copyright file="EconomyAndShopReloadHooks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.LiveReload;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces.LiveReload;

/// <summary>
/// Thread-safe per-season atomic snapshot container using <see cref="Volatile"/> reads/writes.
/// </summary>
/// <typeparam name="TSnapshot">The immutable snapshot type.</typeparam>
public sealed class AtomicSnapshotStore<TSnapshot>
    where TSnapshot : class
{
    private readonly ConcurrentDictionary<string, SnapshotHolder> _holders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the currently active snapshot for <paramref name="realmKey"/>, or <c>null</c> if none has been published.
    /// </summary>
    /// <param name="realmKey">The target season key.</param>
    /// <returns>The active immutable snapshot, or <c>null</c>.</returns>
    public TSnapshot? GetSnapshot(string realmKey)
    {
        if (!this._holders.TryGetValue(Normalize(realmKey), out var holder))
        {
            return null;
        }

        return Volatile.Read(ref holder.Current);
    }

    /// <summary>
    /// Atomically swaps the active snapshot for <paramref name="realmKey"/>.
    /// </summary>
    /// <param name="realmKey">The target season key.</param>
    /// <param name="snapshot">The validated immutable snapshot.</param>
    public void Swap(string realmKey, TSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var holder = this._holders.GetOrAdd(Normalize(realmKey), static _ => new SnapshotHolder());
        Volatile.Write(ref holder.Current, snapshot);
    }

    private static string Normalize(string? realmKey) =>
        string.IsNullOrWhiteSpace(realmKey) ? "default" : realmKey.Trim().ToLowerInvariant();

    private sealed class SnapshotHolder
    {
        public TSnapshot? Current;
    }
}

/// <summary>
/// Immutable snapshot of NPC merchant shop configurations.
/// </summary>
/// <param name="Revision">The monotonic revision.</param>
/// <param name="MerchantCount">The number of active merchant catalogs.</param>
/// <param name="ItemCount">The total number of merchant item entries.</param>
/// <param name="PriceMultiplier">The global merchant price multiplier (&gt; 0).</param>
public sealed record MerchantShopsSnapshot(
    long Revision,
    int MerchantCount,
    int ItemCount,
    decimal PriceMultiplier = 1.0m);

/// <summary>
/// Hot-reload hook for <see cref="LiveReloadDomain.MerchantShops"/>.
/// </summary>
public sealed class MerchantShopsReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<MerchantShopsSnapshot>> _loader;
    private readonly Func<string, long, CancellationToken, ValueTask>? _onCatalogRefreshed;

    /// <summary>
    /// Initializes a new instance of the <see cref="MerchantShopsReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader; defaults to an empty valid snapshot.</param>
    /// <param name="onCatalogRefreshed">Optional non-disconnecting client catalog refresh callback.</param>
    public MerchantShopsReloadHook(
        Func<string, long, CancellationToken, ValueTask<MerchantShopsSnapshot>>? loader = null,
        Func<string, long, CancellationToken, ValueTask>? onCatalogRefreshed = null)
    {
        this._loader = loader ?? (static (_, rev, _) => ValueTask.FromResult(new MerchantShopsSnapshot(rev, 0, 0, 1.0m)));
        this._onCatalogRefreshed = onCatalogRefreshed;
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain => LiveReloadDomain.MerchantShops;

    /// <summary>Gets the atomic snapshot store for merchant shops.</summary>
    public AtomicSnapshotStore<MerchantShopsSnapshot> Store { get; } = new();

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var snapshot = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (snapshot is null || snapshot.MerchantCount < 0 || snapshot.ItemCount < 0 || snapshot.PriceMultiplier <= 0m)
        {
            throw new InvalidOperationException("MerchantShops snapshot failed validation.");
        }

        this.Store.Swap(realmKey, snapshot with { Revision = revision });

        if (this._onCatalogRefreshed is not null)
        {
            await this._onCatalogRefreshed(realmKey, revision, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Immutable snapshot of Cash Shop catalog and pricing.
/// </summary>
/// <param name="Revision">The monotonic revision.</param>
/// <param name="ProductCount">The number of active Cash Shop products.</param>
/// <param name="BannerCount">The number of active Cash Shop banners.</param>
/// <param name="WcoinDiscountPercent">Optional global discount percentage (0..90).</param>
public sealed record CashShopSnapshot(
    long Revision,
    int ProductCount,
    int BannerCount,
    int WcoinDiscountPercent = 0);

/// <summary>
/// Hot-reload hook for <see cref="LiveReloadDomain.CashShop"/>.
/// </summary>
public sealed class CashShopReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<CashShopSnapshot>> _loader;
    private readonly Func<string, long, CancellationToken, ValueTask>? _onCatalogRefreshed;

    /// <summary>
    /// Initializes a new instance of the <see cref="CashShopReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    /// <param name="onCatalogRefreshed">Optional non-disconnecting Cash Shop refresh callback.</param>
    public CashShopReloadHook(
        Func<string, long, CancellationToken, ValueTask<CashShopSnapshot>>? loader = null,
        Func<string, long, CancellationToken, ValueTask>? onCatalogRefreshed = null)
    {
        this._loader = loader ?? (static (_, rev, _) => ValueTask.FromResult(new CashShopSnapshot(rev, 0, 0, 0)));
        this._onCatalogRefreshed = onCatalogRefreshed;
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain => LiveReloadDomain.CashShop;

    /// <summary>Gets the atomic snapshot store for Cash Shop.</summary>
    public AtomicSnapshotStore<CashShopSnapshot> Store { get; } = new();

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var snapshot = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (snapshot is null || snapshot.ProductCount < 0 || snapshot.BannerCount < 0 || snapshot.WcoinDiscountPercent is < 0 or > 90)
        {
            throw new InvalidOperationException("CashShop snapshot failed validation.");
        }

        this.Store.Swap(realmKey, snapshot with { Revision = revision });

        if (this._onCatalogRefreshed is not null)
        {
            await this._onCatalogRefreshed(realmKey, revision, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Immutable snapshot of server experience and drop rates.
/// </summary>
/// <param name="Revision">The monotonic revision.</param>
/// <param name="ExperienceRate">Base EXP multiplier (&gt;= 0).</param>
/// <param name="MasterExperienceRate">Master EXP multiplier (forced to 0 on Classic 0.97d).</param>
/// <param name="ZenDropRate">Zen drop multiplier (&gt;= 0).</param>
/// <param name="ItemDropRate">Item drop multiplier (&gt;= 0).</param>
/// <param name="IsActive">Whether the rate profile is active.</param>
public sealed record RatesAndDropsSnapshot(
    long Revision,
    double ExperienceRate,
    double MasterExperienceRate,
    double ZenDropRate,
    double ItemDropRate,
    bool IsActive = true);

/// <summary>
/// Hot-reload hook for <see cref="LiveReloadDomain.RatesAndDrops"/> with Classic 0.97d purity enforcement.
/// </summary>
public sealed class RatesAndDropsReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<RatesAndDropsSnapshot>> _loader;

    /// <summary>
    /// Initializes a new instance of the <see cref="RatesAndDropsReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    public RatesAndDropsReloadHook(
        Func<string, long, CancellationToken, ValueTask<RatesAndDropsSnapshot>>? loader = null)
    {
        this._loader = loader ?? (static (_, rev, _) => ValueTask.FromResult(new RatesAndDropsSnapshot(rev, 1.0, 1.0, 1.0, 1.0, true)));
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain => LiveReloadDomain.RatesAndDrops;

    /// <summary>Gets the atomic snapshot store for rates and drops.</summary>
    public AtomicSnapshotStore<RatesAndDropsSnapshot> Store { get; } = new();

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var snapshot = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (snapshot is null
            || double.IsNaN(snapshot.ExperienceRate) || snapshot.ExperienceRate < 0
            || double.IsNaN(snapshot.MasterExperienceRate) || snapshot.MasterExperienceRate < 0
            || double.IsNaN(snapshot.ZenDropRate) || snapshot.ZenDropRate < 0
            || double.IsNaN(snapshot.ItemDropRate) || snapshot.ItemDropRate < 0)
        {
            throw new InvalidOperationException("RatesAndDrops snapshot failed validation.");
        }

        var normalized = LiveConfigReloadService.IsClassicTarget(realmKey)
            ? snapshot with { Revision = revision, MasterExperienceRate = 0 }
            : snapshot with { Revision = revision };

        this.Store.Swap(realmKey, normalized);
    }
}

/// <summary>
/// Immutable snapshot of Chaos Machine and Jewel upgrade rates.
/// </summary>
/// <param name="Revision">The monotonic revision.</param>
/// <param name="ChaosMixRatesByLevel">Success rates (0..100) keyed by target item level.</param>
/// <param name="JewelOfSoulSuccessRate">Jewel of Soul success rate (0..100).</param>
/// <param name="JewelOfLifeSuccessRate">Jewel of Life success rate (0..100).</param>
public sealed record ChaosAndJewelsSnapshot(
    long Revision,
    IReadOnlyDictionary<byte, byte> ChaosMixRatesByLevel,
    byte JewelOfSoulSuccessRate,
    byte JewelOfLifeSuccessRate);

/// <summary>
/// Hot-reload hook for <see cref="LiveReloadDomain.ChaosAndJewels"/>.
/// </summary>
public sealed class ChaosAndJewelsReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<ChaosAndJewelsSnapshot>> _loader;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChaosAndJewelsReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    public ChaosAndJewelsReloadHook(
        Func<string, long, CancellationToken, ValueTask<ChaosAndJewelsSnapshot>>? loader = null)
    {
        this._loader = loader ?? (static (_, rev, _) => ValueTask.FromResult(
            new ChaosAndJewelsSnapshot(rev, new Dictionary<byte, byte>(), 50, 50)));
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain => LiveReloadDomain.ChaosAndJewels;

    /// <summary>Gets the atomic snapshot store for Chaos and Jewel rates.</summary>
    public AtomicSnapshotStore<ChaosAndJewelsSnapshot> Store { get; } = new();

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var snapshot = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (snapshot is null
            || snapshot.ChaosMixRatesByLevel is null
            || snapshot.JewelOfSoulSuccessRate > 100
            || snapshot.JewelOfLifeSuccessRate > 100)
        {
            throw new InvalidOperationException("ChaosAndJewels snapshot failed validation.");
        }

        foreach (var kvp in snapshot.ChaosMixRatesByLevel)
        {
            if (kvp.Value > 100)
            {
                throw new InvalidOperationException($"Chaos mix rate for +{kvp.Key} exceeds 100%.");
            }
        }

        this.Store.Swap(realmKey, snapshot with { Revision = revision });
    }
}
