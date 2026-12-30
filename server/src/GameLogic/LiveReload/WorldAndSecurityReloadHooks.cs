// <copyright file="WorldAndSecurityReloadHooks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.LiveReload;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces.LiveReload;

/// <summary>
/// Immutable snapshot of event schedules, Dark Elf 412 respawn, and reward tables.
/// </summary>
/// <param name="Revision">The monotonic revision.</param>
/// <param name="HighestBloodCastle">Highest enabled Blood Castle level (clamped to 6 on Classic 0.97d).</param>
/// <param name="HighestDevilSquare">Highest enabled Devil Square level (clamped to 4 on Classic 0.97d).</param>
/// <param name="AllowedMapNumbers">Enabled map numbers (filtered to 0..16 on Classic 0.97d).</param>
/// <param name="DarkElfRespawnMinutes">Dark Elf (412) respawn interval in minutes (&gt;= 1).</param>
public sealed record EventsAndRewardsSnapshot(
    long Revision,
    byte HighestBloodCastle,
    byte HighestDevilSquare,
    IReadOnlyList<short> AllowedMapNumbers,
    int DarkElfRespawnMinutes = 60);

/// <summary>
/// Hot-reload hook for <see cref="LiveReloadDomain.EventsAndRewards"/> with Classic 0.97d purity enforcement.
/// </summary>
public sealed class EventsAndRewardsReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<EventsAndRewardsSnapshot>> _loader;

    /// <summary>
    /// Initializes a new instance of the <see cref="EventsAndRewardsReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    public EventsAndRewardsReloadHook(
        Func<string, long, CancellationToken, ValueTask<EventsAndRewardsSnapshot>>? loader = null)
    {
        this._loader = loader ?? (static (_, rev, _) => ValueTask.FromResult(
            new EventsAndRewardsSnapshot(rev, ClassicRules.HighestBloodCastle, ClassicRules.HighestDevilSquare, new short[] { 0, 1, 2, 3 }, 60)));
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain => LiveReloadDomain.EventsAndRewards;

    /// <summary>Gets the atomic snapshot store for events and rewards.</summary>
    public AtomicSnapshotStore<EventsAndRewardsSnapshot> Store { get; } = new();

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var snapshot = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (snapshot is null
            || snapshot.AllowedMapNumbers is null
            || snapshot.HighestBloodCastle == 0
            || snapshot.HighestDevilSquare == 0
            || snapshot.DarkElfRespawnMinutes < 1)
        {
            throw new InvalidOperationException("EventsAndRewards snapshot failed validation.");
        }

        EventsAndRewardsSnapshot normalized;
        if (LiveConfigReloadService.IsClassicTarget(realmKey))
        {
            var clampedBc = Math.Min(snapshot.HighestBloodCastle, ClassicRules.HighestBloodCastle);
            var clampedDs = Math.Min(snapshot.HighestDevilSquare, ClassicRules.HighestDevilSquare);
            var classicMaps = snapshot.AllowedMapNumbers
                .Where(static m => m is >= 0 and <= 16)
                .Distinct()
                .ToArray();

            normalized = snapshot with
            {
                Revision = revision,
                HighestBloodCastle = clampedBc,
                HighestDevilSquare = clampedDs,
                AllowedMapNumbers = classicMaps,
            };
        }
        else
        {
            normalized = snapshot with { Revision = revision };
        }

        this.Store.Swap(realmKey, normalized);
    }
}

/// <summary>
/// Immutable snapshot of notices, MOTD, branding, and community links.
/// </summary>
/// <param name="Revision">The monotonic revision.</param>
/// <param name="DisplayName">The public brand/season display name.</param>
/// <param name="Motd">The message of the day.</param>
/// <param name="AnnouncementCount">The number of active scheduled announcements.</param>
public sealed record NoticesAndBrandingSnapshot(
    long Revision,
    string DisplayName,
    string Motd,
    int AnnouncementCount = 0);

/// <summary>
/// Hot-reload hook for <see cref="LiveReloadDomain.NoticesAndBranding"/> that also invalidates web/armory ETag caches.
/// </summary>
public sealed class NoticesAndBrandingReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<NoticesAndBrandingSnapshot>> _loader;
    private readonly Func<string, long, CancellationToken, ValueTask>? _onArmoryCacheInvalidate;

    /// <summary>
    /// Initializes a new instance of the <see cref="NoticesAndBrandingReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    /// <param name="onArmoryCacheInvalidate">Optional cross-layer callback to invalidate <c>/armory</c> ETag and web cache.</param>
    public NoticesAndBrandingReloadHook(
        Func<string, long, CancellationToken, ValueTask<NoticesAndBrandingSnapshot>>? loader = null,
        Func<string, long, CancellationToken, ValueTask>? onArmoryCacheInvalidate = null)
    {
        this._loader = loader ?? (static (_, rev, _) => ValueTask.FromResult(new NoticesAndBrandingSnapshot(rev, "HNMO", string.Empty, 0)));
        this._onArmoryCacheInvalidate = onArmoryCacheInvalidate;
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain => LiveReloadDomain.NoticesAndBranding;

    /// <summary>Gets the atomic snapshot store for notices and branding.</summary>
    public AtomicSnapshotStore<NoticesAndBrandingSnapshot> Store { get; } = new();

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var snapshot = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (snapshot is null || string.IsNullOrWhiteSpace(snapshot.DisplayName) || snapshot.AnnouncementCount < 0)
        {
            throw new InvalidOperationException("NoticesAndBranding snapshot failed validation.");
        }

        this.Store.Swap(realmKey, snapshot with { Revision = revision });

        if (this._onArmoryCacheInvalidate is not null)
        {
            await this._onArmoryCacheInvalidate(realmKey, revision, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Immutable snapshot of PvP, PK clear, anti-cheat, and chat spam guard settings.
/// </summary>
/// <param name="Revision">The monotonic revision.</param>
/// <param name="PkClearCostZen">Zen required to clear PK status (&gt;= 0).</param>
/// <param name="PvpEnabled">Whether open-world PvP is enabled.</param>
/// <param name="ChatSpamCooldownMs">Minimum interval between chat messages in milliseconds (&gt;= 0).</param>
public sealed record PvpAndSecuritySnapshot(
    long Revision,
    int PkClearCostZen,
    bool PvpEnabled,
    int ChatSpamCooldownMs);

/// <summary>
/// Hot-reload hook for <see cref="LiveReloadDomain.PvpAndSecurity"/>.
/// </summary>
public sealed class PvpAndSecurityReloadHook : ILiveConfigDomainHook
{
    private readonly Func<string, long, CancellationToken, ValueTask<PvpAndSecuritySnapshot>> _loader;

    /// <summary>
    /// Initializes a new instance of the <see cref="PvpAndSecurityReloadHook"/> class.
    /// </summary>
    /// <param name="loader">Optional snapshot loader.</param>
    public PvpAndSecurityReloadHook(
        Func<string, long, CancellationToken, ValueTask<PvpAndSecuritySnapshot>>? loader = null)
    {
        this._loader = loader ?? (static (_, rev, _) => ValueTask.FromResult(new PvpAndSecuritySnapshot(rev, 1_000_000, true, 500)));
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain => LiveReloadDomain.PvpAndSecurity;

    /// <summary>Gets the atomic snapshot store for PvP and security settings.</summary>
    public AtomicSnapshotStore<PvpAndSecuritySnapshot> Store { get; } = new();

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        var snapshot = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        if (snapshot is null || snapshot.PkClearCostZen < 0 || snapshot.ChatSpamCooldownMs < 0)
        {
            throw new InvalidOperationException("PvpAndSecurity snapshot failed validation.");
        }

        this.Store.Swap(realmKey, snapshot with { Revision = revision });
    }
}
