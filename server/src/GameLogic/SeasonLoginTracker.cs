// <copyright file="SeasonLoginTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Represents an active shared-database season login claim held by a player or offline session.
/// </summary>
/// <param name="LoginName">Normalized lowercase login name.</param>
/// <param name="Season">Season identifier (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
/// <param name="Holder">Program instance token that owns the claim.</param>
/// <param name="Generation">Monotonic claim generation within this tracker.</param>
public sealed record SeasonLoginClaim(string LoginName, string Season, string Holder, long Generation);

/// <summary>
/// Tracks which accounts are signed in to this season in the shared <c>hnmo</c> database
/// (<see cref="IArenaShared.TryClaimSeasonLogin"/>, <see cref="IArenaShared.RenewSeasonLogins"/>).
/// </summary>
public sealed class SeasonLoginTracker
{
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(2);

    private readonly Func<IArenaShared?> _sharedProvider;
    private readonly Func<string> _seasonProvider;
    private readonly Func<bool> _allowMultipleSeasons;
    private readonly TimeSpan _ttl;
    private readonly ConcurrentDictionary<string, long> _activeLogins = new(StringComparer.Ordinal);
    private long _nextGeneration;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonLoginTracker"/> class.
    /// </summary>
    /// <param name="sharedProvider">Optional shared DB provider (defaults to <see cref="ArenaShared.Current"/>).</param>
    /// <param name="seasonProvider">Optional season provider (defaults to <see cref="HnmoSeasonInstance.Current"/>).</param>
    /// <param name="allowMultipleSeasons">Optional setting reader (defaults to <see cref="HostSettings.AllowSameAccountInMultipleSeasons"/>).</param>
    /// <param name="holder">Optional unique program token.</param>
    /// <param name="ttl">Optional lease lifetime (defaults to 2 minutes).</param>
    public SeasonLoginTracker(
        Func<IArenaShared?>? sharedProvider = null,
        Func<string>? seasonProvider = null,
        Func<bool>? allowMultipleSeasons = null,
        string? holder = null,
        TimeSpan? ttl = null)
    {
        this._sharedProvider = sharedProvider ?? (() => ArenaShared.Current);
        this._seasonProvider = seasonProvider ?? (() => HnmoSeasonInstance.Current);
        this._allowMultipleSeasons = allowMultipleSeasons ?? ReadAllowMultipleFromHostSettings;
        this.Holder = string.IsNullOrWhiteSpace(holder) ? Guid.NewGuid().ToString("N") : holder;
        this._ttl = ttl ?? DefaultTtl;
    }

    /// <summary>Gets or sets the process-wide tracker used by login/logout and the 30-second heartbeat.</summary>
    public static SeasonLoginTracker Current { get; set; } = new();

    /// <summary>Gets the unique token identifying this running program instance.</summary>
    public string Holder { get; }

    /// <summary>
    /// Attempts to claim or record a shared per-season login for <paramref name="username"/>.
    /// </summary>
    /// <param name="username">The account login name.</param>
    /// <param name="logger">Logger for warning when the shared DB is unreachable.</param>
    /// <param name="claim">The held claim when one was registered, or <c>null</c> when skipped/unavailable.</param>
    /// <returns><c>true</c> when sign-in may proceed; <c>false</c> when refused because another live season holds the account.</returns>
    public bool TryAcquire(string username, ILogger? logger, out SeasonLoginClaim? claim)
    {
        claim = null;
        if (string.IsNullOrWhiteSpace(username) || this._sharedProvider() is not { } shared)
        {
            return true;
        }

        var key = Normalize(username);
        var season = this._seasonProvider();
        bool allowMultiple;
        try
        {
            allowMultiple = this._allowMultipleSeasons();
        }
        catch
        {
            allowMultiple = true;
        }

        if (allowMultiple)
        {
            var generation = Interlocked.Increment(ref this._nextGeneration);
            this._activeLogins[key] = generation;
            claim = new SeasonLoginClaim(key, season, this.Holder, generation);
            _ = DetachedTask.Run(() =>
            {
                try
                {
                    if (this._activeLogins.TryGetValue(key, out var current) && current == generation)
                    {
                        shared.RecordSeasonLogin(key, season, this.Holder, this._ttl);
                    }
                }
                catch
                {
                    // Multi-season allowed: a failing or slow DB must never block or slow sign-in.
                }
            });
            return true;
        }

        try
        {
            var result = shared.TryClaimSeasonLogin(key, season, this.Holder, this._ttl);
            switch (result)
            {
                case SeasonLoginClaimResult.Claimed:
                    var generation = Interlocked.Increment(ref this._nextGeneration);
                    this._activeLogins[key] = generation;
                    claim = new SeasonLoginClaim(key, season, this.Holder, generation);
                    return true;
                case SeasonLoginClaimResult.HeldByOtherSeason:
                    return false;
                default:
                    logger?.LogWarning("Shared season login record is unavailable while checking [{Username}]; allowing sign-in.", username);
                    return true;
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Could not read shared season login record for [{Username}]; allowing sign-in.", username);
            return true;
        }
    }

    /// <summary>
    /// Releases a previously acquired <paramref name="claim"/> from memory and the shared database.
    /// If a newer claim already replaced <paramref name="claim"/> in memory, the database row is left untouched.
    /// </summary>
    /// <param name="claim">The claim to release, or <c>null</c>.</param>
    /// <param name="logger">Optional logger.</param>
    public void Release(SeasonLoginClaim? claim, ILogger? logger = null)
    {
        if (claim is null)
        {
            return;
        }

        if (!this._activeLogins.TryRemove(new KeyValuePair<string, long>(claim.LoginName, claim.Generation)))
        {
            return;
        }

        if (this._sharedProvider() is not { } shared)
        {
            return;
        }

        bool allowMultiple;
        try
        {
            allowMultiple = this._allowMultipleSeasons();
        }
        catch
        {
            allowMultiple = true;
        }

        if (allowMultiple)
        {
            _ = DetachedTask.Run(() =>
            {
                try
                {
                    shared.ReleaseSeasonLogin(claim.LoginName, claim.Season, claim.Holder);
                }
                catch
                {
                    // Multi-season allowed: a slow or failing DB must never block sign-out.
                }
            });
            return;
        }

        try
        {
            shared.ReleaseSeasonLogin(claim.LoginName, claim.Season, claim.Holder);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Could not release shared season login record for [{Username}].", claim.LoginName);
        }
    }

    /// <summary>
    /// Renews only the accounts currently signed in to this tracker and prunes stale rows for this holder.
    /// </summary>
    public void RenewActive()
    {
        if (this._sharedProvider() is not { } shared)
        {
            return;
        }

        var logins = this._activeLogins.Keys.ToArray();
        try
        {
            shared.RenewSeasonLogins(this._seasonProvider(), this.Holder, logins, this._ttl);
        }
        catch
        {
            // Transient DB errors are retried on the next 30-second heartbeat.
        }
    }

    private static string Normalize(string username) => username.Trim().ToLowerInvariant();

    private static bool ReadAllowMultipleFromHostSettings()
        => HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))?.AllowSameAccountInMultipleSeasons ?? true;
}
