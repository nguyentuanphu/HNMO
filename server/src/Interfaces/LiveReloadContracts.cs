// <copyright file="LiveReloadContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.LiveReload;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Deterministic hot-reload domains applied to running GameServer RAM in &lt; 1s with zero player disconnect.
/// </summary>
public enum LiveReloadDomain : byte
{
    /// <summary>NPC merchant item lists, prices, durability, and +0..+15 presets.</summary>
    MerchantShops = 1,

    /// <summary>Active Cash Shop catalog, banners, and WCoin/GP pricing.</summary>
    CashShop = 2,

    /// <summary>EXP, Master EXP, Zen/item drop rates, duration, and active guards.</summary>
    RatesAndDrops = 3,

    /// <summary>Chaos Machine mix success percentages, Jewel upgrade rates, and safe limits.</summary>
    ChaosAndJewels = 4,

    /// <summary>Bot counts, presets, Anti-KS radius/curve, and AutoPlay policy.</summary>
    BotsAndAutoPlay = 5,

    /// <summary>Reset requirements/rewards/limits and starter kit items and Zen.</summary>
    ResetAndStarter = 6,

    /// <summary>Event schedules, Dark Elf 412 respawn, and i483 reward tables.</summary>
    EventsAndRewards = 7,

    /// <summary>Branding name, MOTD, announcements, banners, and community links.</summary>
    NoticesAndBranding = 8,

    /// <summary>PK clear cost, safezone/PvP flags, anti-cheat thresholds, and chat spam guard.</summary>
    PvpAndSecurity = 9,
}

/// <summary>
/// Domains that strictly require a controlled season restart before taking effect.
/// </summary>
public enum RestartRequiredDomain : byte
{
    /// <summary>Spawns or tears down a season process and ConnectServer slot.</summary>
    SeasonEnableDisable = 1,

    /// <summary>Rebinds TCP/UDP listeners, connection strings, or PostgreSQL pool settings.</summary>
    NetworkPortsOrDatabase = 2,

    /// <summary>Reloads static .att/terrain navigation grids or applies binary/schema upgrades.</summary>
    MapTerrainOrUpgrade = 3,
}

/// <summary>
/// Result of a single live configuration hot-reload operation.
/// </summary>
/// <param name="Succeeded">Whether the new snapshot was validated and atomically swapped into memory.</param>
/// <param name="Domain">The hot-reload domain that was targeted.</param>
/// <param name="AppliedRevision">The monotonic revision currently active in memory after the operation.</param>
/// <param name="ElapsedMs">The elapsed wall-clock duration in milliseconds.</param>
/// <param name="ErrorCode">Optional machine-readable error code when <paramref name="Succeeded"/> is <c>false</c>.</param>
/// <param name="ErrorMessageEn">Optional localized English error message.</param>
/// <param name="ErrorMessageVi">Optional localized Vietnamese error message.</param>
public sealed record LiveReloadResult(
    bool Succeeded,
    LiveReloadDomain Domain,
    long AppliedRevision,
    int ElapsedMs,
    string? ErrorCode,
    string? ErrorMessageEn,
    string? ErrorMessageVi);

/// <summary>
/// Request payload for a controlled 1-click season restart.
/// </summary>
/// <param name="RealmKey">The target season key.</param>
/// <param name="PendingDomains">The deduplicated restart-required domains pending application.</param>
/// <param name="CountdownSeconds">The in-game countdown duration in seconds (default 10s).</param>
/// <param name="ActorName">The administrator actor initiating the restart.</param>
public sealed record RestartApplyRequest(
    string RealmKey,
    IReadOnlyCollection<RestartRequiredDomain> PendingDomains,
    int CountdownSeconds,
    string ActorName);

/// <summary>
/// Structured audit entry emitted for every live configuration reload attempt.
/// </summary>
/// <param name="ActorName">The administrator or system actor that triggered the reload.</param>
/// <param name="RealmKey">The target season key.</param>
/// <param name="Domain">The targeted hot-reload domain.</param>
/// <param name="AppliedRevision">The active revision after the attempt.</param>
/// <param name="ElapsedMs">The elapsed duration in milliseconds.</param>
/// <param name="Succeeded">Whether the reload succeeded.</param>
/// <param name="ErrorCode">Optional error code on failure.</param>
/// <param name="TimestampUtc">The UTC timestamp when the attempt completed.</param>
public sealed record LiveReloadAuditEntry(
    string ActorName,
    string RealmKey,
    LiveReloadDomain Domain,
    long AppliedRevision,
    int ElapsedMs,
    bool Succeeded,
    string? ErrorCode,
    DateTimeOffset TimestampUtc);

/// <summary>
/// Domain-specific hook that builds, validates, and atomically swaps an immutable configuration snapshot.
/// </summary>
public interface ILiveConfigDomainHook
{
    /// <summary>Gets the hot-reload domain handled by this hook.</summary>
    LiveReloadDomain Domain { get; }

    /// <summary>
    /// Builds and validates a new snapshot off the game loop, then atomically swaps it into memory.
    /// </summary>
    /// <param name="realmKey">The target season key.</param>
    /// <param name="revision">The monotonic revision stamp for this reload.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous reload operation.</returns>
    ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default);
}

/// <summary>
/// Publishes immutable configuration snapshots into running GameServer memory and tracks restart-required changes.
/// </summary>
public interface ILiveConfigReloadService
{
    /// <summary>
    /// Publishes an immutable snapshot for <paramref name="domain"/> into running GameServer memory.
    /// </summary>
    /// <param name="realmKey">The target season key.</param>
    /// <param name="domain">The hot-reload domain to apply.</param>
    /// <param name="actorName">The administrator or system actor triggering the reload.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The <see cref="LiveReloadResult"/> describing outcome, revision, and elapsed time.</returns>
    ValueTask<LiveReloadResult> ReloadAsync(
        string realmKey,
        LiveReloadDomain domain,
        string actorName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the domains currently queued as needing a restart for <paramref name="realmKey"/>.
    /// </summary>
    /// <param name="realmKey">The target season key.</param>
    /// <returns>A deduplicated collection of pending <see cref="RestartRequiredDomain"/> values.</returns>
    IReadOnlyCollection<RestartRequiredDomain> GetPendingRestartDomains(string realmKey);

    /// <summary>
    /// Records a saved change that cannot hot-reload so the single yellow banner appears.
    /// </summary>
    /// <param name="realmKey">The target season key.</param>
    /// <param name="domain">The restart-required domain that was modified.</param>
    void MarkRestartRequired(string realmKey, RestartRequiredDomain domain);

    /// <summary>
    /// Clears pending flags once the restarted season boots cleanly on the saved configuration.
    /// </summary>
    /// <param name="realmKey">The target season key.</param>
    void ClearPendingRestarts(string realmKey);
}
