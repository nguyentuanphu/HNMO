// <copyright file="ArenaBattleService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;

/// <summary>Coordinates Arena Realm queues, matchmaking, active matches, combat rules, and ranked points.</summary>
public sealed class ArenaBattleService
{
    private readonly Lock _lock = new();
    private readonly Dictionary<ArenaMode, List<Player>> _queues = new()
    {
        [ArenaMode.Duel1v1] = [],
        [ArenaMode.Team5v5] = [],
        [ArenaMode.BattleRoyale] = [],
        [ArenaMode.GuildWar] = [],
    };

    private readonly Dictionary<string, ArenaMatch> _activeMatches = new(StringComparer.Ordinal);
    private readonly Dictionary<Player, ArenaMatch> _matchByPlayer = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Player, ArenaMode> _queuedModeByPlayer = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Player, int> _queuedRatingByPlayer = new(ReferenceEqualityComparer.Instance);
    private readonly List<ArenaPendingMatchResult> _pendingResults = [];

    /// <summary>Initializes a new instance of the <see cref="ArenaBattleService"/> class.</summary>
    /// <param name="stateStore">Backing state store for ratings, Honor Points, and ledger.</param>
    /// <param name="fileName">State file key.</param>
    public ArenaBattleService(IHnmoStateStore? stateStore = null, string fileName = "../save/arena.json")
    {
        this.RankingStore = new ArenaRankingStore(stateStore ?? FileHnmoStateStore.Instance, fileName);
        this.LoadPendingResults();
    }

    /// <summary>Gets the ranking and Honor Points store.</summary>
    public ArenaRankingStore RankingStore { get; }

    /// <summary>Gets or sets a value indicating whether queue joins require <see cref="RealmKind.Arena"/>.</summary>
    public bool RequireArenaRealm { get; set; } = true;

    /// <summary>Gets or sets optional respawn gate selector per team.</summary>
    public Func<ArenaTeam, ExitGate?>? TeamSpawnGate { get; set; }

    /// <summary>Gets or sets the minimum players required to start a Battle Royale match.</summary>
    public int BattleRoyaleMinPlayers { get; set; } = 3;

    /// <summary>Gets or sets the maximum players allowed in a Battle Royale match.</summary>
    public int BattleRoyaleMaxPlayers { get; set; } = 20;

    /// <summary>Gets or sets the players per side required for 5v5 (default 5).</summary>
    public int Team5v5SideSize { get; set; } = 5;

    /// <summary>Gets or sets the minimum players per guild required for Guild War (default 1).</summary>
    public int GuildWarMinPerGuild { get; set; } = 1;

    /// <summary>Gets or sets the maximum players per guild allowed in a Guild War match (default 5).</summary>
    public int GuildWarMaxPerGuild { get; set; } = 5;

    /// <summary>Gets the number of finished match results awaiting retry after a failed store write.</summary>
    public int PendingResultCount
    {
        get
        {
            lock (this._lock)
            {
                return this._pendingResults.Count;
            }
        }
    }

    /// <summary>Enqueues <paramref name="player"/> into <paramref name="mode"/> and auto-starts a match when thresholds are met.</summary>
    /// <param name="player">The player joining.</param>
    /// <param name="mode">Requested Arena mode.</param>
    /// <param name="error">Error code when refused.</param>
    /// <param name="startedMatch">Match created immediately, if any.</param>
    /// <returns><c>true</c> if queued or placed in a match; otherwise <c>false</c>.</returns>
    public bool JoinQueue(Player player, ArenaMode mode, out string error, out ArenaMatch? startedMatch)
    {
        ArgumentNullException.ThrowIfNull(player);
        startedMatch = null;

        if (!Enum.IsDefined(mode) || mode == ArenaMode.None)
        {
            error = "invalid_mode";
            return false;
        }

        if (this.RequireArenaRealm && player.GameContext.Realm != RealmKind.Arena)
        {
            error = "wrong_realm";
            return false;
        }

        if (player.SelectedCharacter is null || player.Account is null)
        {
            error = "not_in_world";
            return false;
        }

        if (!player.IsAlive)
        {
            error = "dead";
            return false;
        }

        if (player.BackupInventory is not null || player.TradingPartner is not null)
        {
            error = "busy";
            return false;
        }

        if (mode == ArenaMode.GuildWar && player.GuildStatus is not { GuildId: > 0 })
        {
            error = "no_guild";
            return false;
        }

        // Read rating outside the matchmaking lock so ranking reads/IO never block queue matching.
        var queuedRating = mode == ArenaMode.Team5v5
            ? this.RankingStore.GetEntry(player.Account.LoginName).Rating
            : ArenaRankingEntry.DefaultRating;

        lock (this._lock)
        {
            if (this._matchByPlayer.ContainsKey(player))
            {
                error = "in_match";
                return false;
            }

            if (this._queuedModeByPlayer.ContainsKey(player))
            {
                error = "already_queued";
                return false;
            }

            this._queues[mode].Add(player);
            this._queuedModeByPlayer[player] = mode;
            this._queuedRatingByPlayer[player] = queuedRating;
            startedMatch = this.TryStartMatchLocked(mode, player.GameContext.Clock.UtcNow);
        }

        error = string.Empty;
        return true;
    }

    /// <summary>Removes <paramref name="player"/> from any Arena queue.</summary>
    /// <param name="player">The player leaving.</param>
    /// <returns><c>true</c> if removed from a queue; otherwise <c>false</c>.</returns>
    public bool LeaveQueue(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        lock (this._lock)
        {
            if (!this._queuedModeByPlayer.Remove(player, out var mode))
            {
                return false;
            }

            this._queues[mode].Remove(player);
            this._queuedRatingByPlayer.Remove(player);
            return true;
        }
    }

    /// <summary>Checks whether <paramref name="attacker"/> may attack <paramref name="target"/> under active Arena match rules.</summary>
    /// <param name="attacker">The attacking player.</param>
    /// <param name="target">The target player.</param>
    /// <returns><c>true</c> when no active match restricts combat or match rules allow it.</returns>
    public bool CanAttack(Player attacker, Player target)
    {
        lock (this._lock)
        {
            this._matchByPlayer.TryGetValue(attacker, out var attackerMatch);
            this._matchByPlayer.TryGetValue(target, out var targetMatch);
            if (attackerMatch is null && targetMatch is null)
            {
                return true;
            }

            if (!ReferenceEquals(attackerMatch, targetMatch))
            {
                return false;
            }

            return attackerMatch!.CanAttack(attacker, target);
        }
    }

    /// <summary>Gets the respawn gate for <paramref name="player"/> if inside an active match.</summary>
    /// <param name="player">The respawning player.</param>
    /// <returns>The team respawn gate, or <c>null</c>.</returns>
    public ExitGate? GetRespawnGate(Player player)
    {
        lock (this._lock)
        {
            if (!this._matchByPlayer.TryGetValue(player, out var match) || match.FindParticipant(player) is not { } participant)
            {
                return null;
            }

            return this.TeamSpawnGate?.Invoke(participant.Team);
        }
    }

    /// <summary>Records a player kill inside an active Arena match and persists results if the match ends.</summary>
    /// <param name="victim">The defeated player.</param>
    /// <param name="killer">The killing player.</param>
    /// <returns>The task.</returns>
    public ValueTask HandlePlayerKilledAsync(Player victim, Player killer)
    {
        ArenaMatch? finishedMatch = null;
        var now = victim.GameContext.Clock.UtcNow;
        lock (this._lock)
        {
            if (!this._matchByPlayer.TryGetValue(victim, out var match)
                || !ReferenceEquals(match, this._matchByPlayer.GetValueOrDefault(killer)))
            {
                return default;
            }

            if (match.RegisterKill(victim, killer, now))
            {
                this.DetachFinishedMatchLocked(match);
                finishedMatch = match;
            }
        }

        if (finishedMatch is { State: ArenaMatchState.Finished })
        {
            this.RecordOrQueueResult(finishedMatch, now);
        }

        return default;
    }

    /// <summary>Handles player forfeit from their active Arena match.</summary>
    /// <param name="player">The forfeiting player.</param>
    /// <returns><c>true</c> if the player was in an active match and forfeited.</returns>
    public ValueTask<bool> ForfeitAsync(Player player)
        => this.HandleDepartureAsync(player);

    /// <summary>Handles player disconnect cleanup across queues and active matches.</summary>
    /// <param name="player">The disconnecting player.</param>
    /// <returns>The task.</returns>
    public async ValueTask HandlePlayerDisconnectedAsync(Player player)
    {
        this.LeaveQueue(player);
        _ = await this.HandleDepartureAsync(player).ConfigureAwait(false);
    }

    /// <summary>Gets the queued mode for <paramref name="player"/>, if queued.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The queued mode or <see cref="ArenaMode.None"/>.</returns>
    public ArenaMode GetQueuedMode(Player player)
    {
        lock (this._lock)
        {
            return this._queuedModeByPlayer.GetValueOrDefault(player, ArenaMode.None);
        }
    }

    /// <summary>Gets the active match for <paramref name="player"/>, if any.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The active match or <c>null</c>.</returns>
    public ArenaMatch? GetActiveMatch(Player player)
    {
        lock (this._lock)
        {
            return this._matchByPlayer.GetValueOrDefault(player);
        }
    }

    /// <summary>Gets current queue counts keyed by mode name.</summary>
    /// <returns>Queue counts dictionary.</returns>
    public IReadOnlyDictionary<string, int> GetQueueCounts()
    {
        lock (this._lock)
        {
            return new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["duel1v1"] = this._queues[ArenaMode.Duel1v1].Count,
                ["team5v5"] = this._queues[ArenaMode.Team5v5].Count,
                ["battleRoyale"] = this._queues[ArenaMode.BattleRoyale].Count,
                ["guildWar"] = this._queues[ArenaMode.GuildWar].Count,
            };
        }
    }

    /// <summary>Gets signed-up Guild War member counts per guild ID from the active queue.</summary>
    /// <returns>Guild ID and signed-up member count pairs ordered by count descending then guild ID.</returns>
    public IReadOnlyList<(uint GuildId, int Count)> GetGuildWarSignups()
    {
        lock (this._lock)
        {
            return
            [
                .. this._queues[ArenaMode.GuildWar]
                    .Where(p => p.GuildStatus is { GuildId: > 0 })
                    .GroupBy(p => p.GuildStatus!.GuildId)
                    .Select(g => (g.Key, g.Count()))
                    .OrderByDescending(x => x.Item2)
                    .ThenBy(x => x.Key),
            ];
        }
    }

    /// <summary>Gets snapshots of all active matches.</summary>
    /// <returns>Active match list.</returns>
    public IReadOnlyList<ArenaMatch> GetActiveMatches()
    {
        lock (this._lock)
        {
            return [.. this._activeMatches.Values];
        }
    }

    /// <summary>Retries recording any finished match results whose previous write failed.</summary>
    /// <returns>The number of pending results flushed successfully.</returns>
    public int FlushPendingResults()
    {
        List<ArenaPendingMatchResult> snapshot;
        lock (this._lock)
        {
            if (this._pendingResults.Count == 0)
            {
                return 0;
            }

            snapshot = [.. this._pendingResults];
        }

        var flushed = 0;
        var flushedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in snapshot)
        {
            try
            {
                _ = this.RankingStore.TryRecordPendingMatchResult(item);
                flushedIds.Add(item.MatchId);
                flushed++;
            }
#pragma warning disable CA1031 // Failed writes remain queued for retry.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }

        if (flushed > 0)
        {
            List<ArenaPendingMatchResult> toPersist;
            lock (this._lock)
            {
                this._pendingResults.RemoveAll(x => flushedIds.Contains(x.MatchId));
                toPersist = [.. this._pendingResults];
            }

            this.PersistPendingResults(toPersist);
        }

        return flushed;
    }

    private void RecordOrQueueResult(ArenaMatch match, DateTime completedUtc)
    {
        _ = this.FlushPendingResults();
        try
        {
            _ = this.RankingStore.TryRecordMatchResult(match, completedUtc);
        }
#pragma warning disable CA1031 // Transient write failures are retained and retried safely via idempotent MatchId.
        catch (Exception)
#pragma warning restore CA1031
        {
            List<ArenaPendingMatchResult>? toPersist = null;
            lock (this._lock)
            {
                if (!this._pendingResults.Any(x => string.Equals(x.MatchId, match.MatchId, StringComparison.Ordinal)))
                {
                    this._pendingResults.Add(ArenaPendingMatchResult.FromMatch(match, completedUtc));
                    toPersist = [.. this._pendingResults];
                }
            }

            if (toPersist is not null)
            {
                this.PersistPendingResults(toPersist);
            }
        }
    }

    private void LoadPendingResults()
    {
        try
        {
            var loaded = this.RankingStore.ReadPendingResults();
            if (loaded.Count == 0)
            {
                return;
            }

            lock (this._lock)
            {
                foreach (var item in loaded)
                {
                    if (!string.IsNullOrWhiteSpace(item.MatchId)
                        && !this._pendingResults.Any(x => string.Equals(x.MatchId, item.MatchId, StringComparison.Ordinal)))
                    {
                        this._pendingResults.Add(item);
                    }
                }
            }
        }
#pragma warning disable CA1031 // Do not fail service construction on a transient pending-results read error.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    private void PersistPendingResults(IReadOnlyList<ArenaPendingMatchResult> snapshot)
    {
        try
        {
            this.RankingStore.SavePendingResults(snapshot);
        }
#pragma warning disable CA1031 // Keep pending results in memory if the secondary pending section also fails to write.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    private ValueTask<bool> HandleDepartureAsync(Player player)
    {
        ArenaMatch? finishedMatch = null;
        var hadMatch = false;
        var now = player.GameContext.Clock.UtcNow;
        lock (this._lock)
        {
            if (this._matchByPlayer.TryGetValue(player, out var match))
            {
                hadMatch = true;
                if (match.Forfeit(player, now))
                {
                    this.DetachFinishedMatchLocked(match);
                    finishedMatch = match;
                }
            }
        }

        if (finishedMatch is { State: ArenaMatchState.Finished })
        {
            this.RecordOrQueueResult(finishedMatch, now);
        }

        return ValueTask.FromResult(hadMatch);
    }

    private ArenaMatch? TryStartMatchLocked(ArenaMode mode, DateTime nowUtc)
    {
        var queue = this._queues[mode];
        List<ArenaParticipant>? participants = null;

        switch (mode)
        {
            case ArenaMode.Duel1v1:
                if (queue.Count >= 2)
                {
                    var selected = queue.Take(2).ToList();
                    this.RemoveFromQueueLocked(mode, selected);
                    participants =
                    [
                        new ArenaParticipant(selected[0], ArenaTeam.TeamA),
                        new ArenaParticipant(selected[1], ArenaTeam.TeamB),
                    ];
                }

                break;

            case ArenaMode.Team5v5:
                var required = Math.Max(2, this.Team5v5SideSize) * 2;
                if (queue.Count >= required)
                {
                    var selected = queue.Take(required).ToList();
                    this.RemoveFromQueueLocked(mode, selected);

                    // Balance teams by descending cached Elo rating using snake draft (A, B, B, A...).
                    var ordered = selected
                        .OrderByDescending(p => this._queuedRatingByPlayer.GetValueOrDefault(p, ArenaRankingEntry.DefaultRating))
                        .ToList();
                    participants = [];
                    for (var i = 0; i < ordered.Count; i++)
                    {
                        var pair = i / 2;
                        var team = (i % 2 == 0) == (pair % 2 == 0) ? ArenaTeam.TeamA : ArenaTeam.TeamB;
                        participants.Add(new ArenaParticipant(ordered[i], team));
                    }
                }

                break;

            case ArenaMode.BattleRoyale:
                if (queue.Count >= Math.Max(2, this.BattleRoyaleMinPlayers))
                {
                    var takeCount = Math.Min(queue.Count, Math.Max(2, this.BattleRoyaleMaxPlayers));
                    var selected = queue.Take(takeCount).ToList();
                    this.RemoveFromQueueLocked(mode, selected);
                    participants = [.. selected.Select(p => new ArenaParticipant(p, ArenaTeam.None))];
                }

                break;

            case ArenaMode.GuildWar:
                var minPerGuild = Math.Max(1, this.GuildWarMinPerGuild);
                var maxPerGuild = Math.Max(minPerGuild, this.GuildWarMaxPerGuild);
                var guilds = queue
                    .Where(p => p.GuildStatus is { GuildId: > 0 })
                    .GroupBy(p => p.GuildStatus!.GuildId)
                    .Select(g => (Players: g.Take(maxPerGuild).ToList(), CappedCount: Math.Min(maxPerGuild, g.Count())))
                    .Where(g => g.CappedCount >= minPerGuild)
                    .ToList();
                var matchedPair = guilds
                    .GroupBy(g => g.CappedCount)
                    .Select(group => group.Take(2).ToList())
                    .FirstOrDefault(pair => pair.Count == 2);
                if (matchedPair is { Count: 2 })
                {
                    var teamA = matchedPair[0].Players;
                    var teamB = matchedPair[1].Players;
                    this.RemoveFromQueueLocked(mode, [.. teamA, .. teamB]);
                    participants =
                    [
                        .. teamA.Select(p => new ArenaParticipant(p, ArenaTeam.TeamA)),
                        .. teamB.Select(p => new ArenaParticipant(p, ArenaTeam.TeamB)),
                    ];
                }

                break;
        }

        if (participants is null || participants.Count < 2)
        {
            return null;
        }

        var match = new ArenaMatch(mode, participants, nowUtc);
        this._activeMatches[match.MatchId] = match;
        foreach (var p in participants)
        {
            this._matchByPlayer[p.Player] = match;
        }

        return match;
    }

    private void RemoveFromQueueLocked(ArenaMode mode, IEnumerable<Player> players)
    {
        var queue = this._queues[mode];
        foreach (var p in players)
        {
            queue.Remove(p);
            this._queuedModeByPlayer.Remove(p);
            this._queuedRatingByPlayer.Remove(p);
        }
    }

    private void DetachFinishedMatchLocked(ArenaMatch match)
    {
        this._activeMatches.Remove(match.MatchId);
        foreach (var p in match.Participants)
        {
            if (this._matchByPlayer.TryGetValue(p.Player, out var current) && ReferenceEquals(current, match))
            {
                this._matchByPlayer.Remove(p.Player);
            }
        }
    }
}
