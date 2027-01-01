// <copyright file="LiveEventViewService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;

/// <summary>
/// Read-only live event snapshot service with 30-second sliding viewer leases,
/// probe support (consuming no viewer place), separate Blood Castle / Devil Square switches,
/// invisible/hidden-GM omission, and a 200-monster-dot cap per snapshot.
/// </summary>
public sealed class LiveEventViewService
{
    private readonly Lock _leaseLock = new();
    private readonly Dictionary<string, DateTime> _leases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Initializes a new instance of the <see cref="LiveEventViewService"/> class.</summary>
    /// <param name="options">Optional settings (defaults to disabled).</param>
    public LiveEventViewService(LiveEventViewOptions? options = null)
    {
        this.Options = options ?? new LiveEventViewOptions();
    }

    /// <summary>Gets or sets the live event viewer options.</summary>
    public LiveEventViewOptions Options { get; set; }

    /// <summary>Builds snapshots for currently running enabled Blood Castle and Devil Square instances.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="options">The live event view options.</param>
    /// <param name="eventTypeFilter">Optional event type filter.</param>
    /// <param name="gameLevelFilter">Optional game level filter.</param>
    /// <returns>The collected read-only snapshots.</returns>
    public static IReadOnlyList<LiveEventSnapshot> CollectSnapshots(
        IGameContext gameContext,
        LiveEventViewOptions options,
        string? eventTypeFilter = null,
        int? gameLevelFilter = null)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        ArgumentNullException.ThrowIfNull(options);

        var snapshots = new List<LiveEventSnapshot>();
        if (options.BloodCastleEnabled && MatchesTypeFilter(eventTypeFilter, MiniGameType.BloodCastle))
        {
            AddEventSnapshots(snapshots, gameContext.MiniGames.GetRunningMiniGames(MiniGameType.BloodCastle), "BloodCastle", gameLevelFilter);
        }

        if (options.DevilSquareEnabled && MatchesTypeFilter(eventTypeFilter, MiniGameType.DevilSquare))
        {
            AddEventSnapshots(snapshots, gameContext.MiniGames.GetRunningMiniGames(MiniGameType.DevilSquare), "DevilSquare", gameLevelFilter);
        }

        return snapshots;
    }

    /// <summary>Queries read-only live event snapshots (or performs a zero-lease probe check).</summary>
    /// <param name="gameContext">The active game context, or <c>null</c> when no game server is running.</param>
    /// <param name="viewerId">The authenticated viewer identifier, or <c>null</c>/empty if unsigned.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="probe">When <c>true</c>, returns status and viewer counts with an empty event list without consuming a viewer place.</param>
    /// <param name="eventTypeFilter">Optional event type filter (<c>BloodCastle</c> or <c>DevilSquare</c>).</param>
    /// <param name="gameLevelFilter">Optional game-level filter.</param>
    /// <returns>The <see cref="LiveEventViewResult"/>.</returns>
    public LiveEventViewResult Query(
        IGameContext? gameContext,
        string? viewerId,
        DateTime utcNow,
        bool probe = false,
        string? eventTypeFilter = null,
        int? gameLevelFilter = null)
    {
        var options = this.Options;
        var maxViewers = options.GetEffectiveMaxViewers();
        var nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);

        if (string.IsNullOrWhiteSpace(viewerId))
        {
            return new LiveEventViewResult(401, options.Enabled, this.GetActiveViewerCount(nowUtc), maxViewers, [], "unauthorized");
        }

        if (!options.Enabled)
        {
            return new LiveEventViewResult(403, false, this.GetActiveViewerCount(nowUtc), maxViewers, [], "disabled");
        }

        if (gameContext is null)
        {
            return new LiveEventViewResult(503, true, this.GetActiveViewerCount(nowUtc), maxViewers, [], "no_running_server");
        }

        if (probe)
        {
            return new LiveEventViewResult(200, true, this.GetActiveViewerCount(nowUtc), maxViewers, []);
        }

        var (acquired, activeCount) = this.TryAcquireOrRenewLease(viewerId.Trim(), nowUtc, maxViewers, options.ViewerLeaseDuration);
        if (!acquired)
        {
            return new LiveEventViewResult(429, true, activeCount, maxViewers, [], "viewer_cap_reached");
        }

        var snapshots = CollectSnapshots(gameContext, options, eventTypeFilter, gameLevelFilter);
        return new LiveEventViewResult(200, true, activeCount, maxViewers, snapshots);
    }

    /// <summary>Gets the count of currently active (non-expired) viewer leases.</summary>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The active viewer count.</returns>
    public int GetActiveViewerCount(DateTime utcNow)
    {
        var nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        lock (this._leaseLock)
        {
            this.PruneExpiredLocked(nowUtc);
            return this._leases.Count;
        }
    }

    private static bool MatchesTypeFilter(string? filter, MiniGameType type)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        return string.Equals(filter.Trim(), type.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static void AddEventSnapshots(
        List<LiveEventSnapshot> target,
        IReadOnlyList<MiniGameContext> games,
        string typeName,
        int? gameLevelFilter)
    {
        foreach (var game in games)
        {
            if (game.State == MiniGameState.Disposed)
            {
                continue;
            }

            if (gameLevelFilter is { } level && game.Definition.GameLevel != level)
            {
                continue;
            }

            int? remainingSeconds = null;
            if (game is HostedMiniGame hosted)
            {
                var rem = hosted.RemainingTime;
                if (rem > TimeSpan.Zero)
                {
                    remainingSeconds = (int)Math.Ceiling(rem.TotalSeconds);
                }
            }

            var players = game.Players
                .Where(static p => !p.IsInvisible && p.Account?.State != AccountState.GameMasterInvisible)
                .Select(static p => new LiveEventParticipantDot(
                    p.SelectedCharacter?.Name ?? p.Name,
                    p.Position.X,
                    p.Position.Y,
                    p.IsAlive))
                .ToList();

            var monsters = game.Map.GetObjects()
                .OfType<Monster>()
                .Where(static m => m.IsAlive)
                .Take(LiveEventViewOptions.MaxMonsterDotsPerSnapshot)
                .Select(static m => new LiveEventMonsterDot(m.Definition.Number, m.Position.X, m.Position.Y))
                .ToList();

            target.Add(new LiveEventSnapshot(
                typeName,
                game.Definition.GameLevel,
                game.State.ToString(),
                game.Map.Definition.Number,
                game.Map.Definition.Name.ToString() ?? string.Empty,
                remainingSeconds,
                players,
                monsters));
        }
    }

    private (bool Acquired, int ActiveCount) TryAcquireOrRenewLease(string viewerId, DateTime nowUtc, int maxViewers, TimeSpan leaseDuration)
    {
        var expiresAt = nowUtc + (leaseDuration > TimeSpan.Zero ? leaseDuration : TimeSpan.FromSeconds(30));
        lock (this._leaseLock)
        {
            this.PruneExpiredLocked(nowUtc);
            if (this._leases.ContainsKey(viewerId))
            {
                this._leases[viewerId] = expiresAt;
                return (true, this._leases.Count);
            }

            if (this._leases.Count >= maxViewers)
            {
                return (false, this._leases.Count);
            }

            this._leases[viewerId] = expiresAt;
            return (true, this._leases.Count);
        }
    }

    private void PruneExpiredLocked(DateTime nowUtc)
    {
        foreach (var kv in this._leases.Where(x => x.Value <= nowUtc).Select(x => x.Key).ToList())
        {
            this._leases.Remove(kv);
        }
    }
}
