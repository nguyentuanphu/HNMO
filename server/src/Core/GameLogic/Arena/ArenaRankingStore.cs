// <copyright file="ArenaRankingStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

using HNMO.GameLogic.PlugIns;

/// <summary>Persists Arena ladder ratings, Honor Points, guild rankings, pending purchases, and the per-account ledger via <see cref="IHnmoStateStore"/>.</summary>
public sealed class ArenaRankingStore
{
    /// <summary>Default section key inside the state store document.</summary>
    public const string SectionKey = "arenaRankings";

    /// <summary>Section key used to persist finished match results awaiting retry after a ranking write failure.</summary>
    public const string PendingResultsSectionKey = "arenaPendingResults";

    private const int EloKFactor = 32;

    private readonly IHnmoStateStore _stateStore;
    private readonly string _fileName;
    private volatile ArenaRankingSnapshot? _snapshot;

    /// <summary>Initializes a new instance of the <see cref="ArenaRankingStore"/> class.</summary>
    /// <param name="stateStore">The backing state store.</param>
    /// <param name="fileName">State file key.</param>
    public ArenaRankingStore(IHnmoStateStore stateStore, string fileName = "../save/arena.json")
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        this._stateStore = stateStore;
        this._fileName = fileName;
    }

    /// <summary>Gets or sets the maximum Honor Points ledger entries retained per account.</summary>
    public int MaxLedgerEntriesPerAccount { get; set; } = 50;

    /// <summary>Gets or sets the maximum finished match IDs retained for idempotency.</summary>
    public int MaxRecordedMatchIds { get; set; } = 5000;

    /// <summary>Refreshes the lock-free read snapshot from the backing state store.</summary>
    public void RefreshSnapshot()
        => this._snapshot = ArenaRankingSnapshot.FromState(this._stateStore.Read<ArenaRankingState>(this._fileName, SectionKey));

    /// <summary>Gets the current ranking entry for <paramref name="login"/> (returning defaults if absent) without blocking on store updates.</summary>
    /// <param name="login">The account login name.</param>
    /// <returns>A copy of the ranking entry.</returns>
    public ArenaRankingEntry GetEntry(string login)
    {
        if (string.IsNullOrWhiteSpace(login))
        {
            return new ArenaRankingEntry();
        }

        var trimmed = login.Trim();
        var snapshot = this.GetOrLoadSnapshot();
        return snapshot.Rankings.TryGetValue(trimmed, out var entry)
            ? ArenaRankingSnapshot.Clone(entry)
            : new ArenaRankingEntry { LoginName = trimmed };
    }

    /// <summary>Gets the current spendable Honor Points balance for <paramref name="login"/>.</summary>
    /// <param name="login">The account login name.</param>
    /// <returns>Current points balance.</returns>
    public int GetPoints(string login) => this.GetEntry(login).Points;

    /// <summary>Adds Honor Points and appends a ledger entry.</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="characterName">The character name.</param>
    /// <param name="amount">Positive point amount to add.</param>
    /// <param name="reason">Reason code.</param>
    /// <param name="mode">Battle mode.</param>
    /// <param name="matchId">Associated match id.</param>
    /// <param name="atUtc">Timestamp in UTC.</param>
    public void AddPoints(string login, string characterName, int amount, string reason, ArenaMode mode, string matchId, DateTime atUtc)
    {
        if (string.IsNullOrWhiteSpace(login) || amount <= 0)
        {
            return;
        }

        this.UpdateState(state =>
        {
            var entry = GetOrCreateEntry(state, login, characterName);
            entry.Points += amount;
            this.AppendLedger(state, login, amount, reason, mode, matchId, atUtc);
            return state;
        });
    }

    /// <summary>Atomically spends Honor Points if sufficient balance is available.</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="amount">Positive amount to spend.</param>
    /// <param name="reason">Reason code.</param>
    /// <param name="atUtc">Optional UTC timestamp.</param>
    /// <returns><c>true</c> if deducted; otherwise <c>false</c>.</returns>
    public bool TrySpendPoints(string login, int amount, string reason = "arena_shop", DateTime? atUtc = null)
    {
        if (string.IsNullOrWhiteSpace(login) || amount <= 0)
        {
            return false;
        }

        var spent = false;
        this.UpdateState(state =>
        {
            if (!state.Rankings.TryGetValue(login.Trim(), out var entry) || entry.Points < amount)
            {
                return state;
            }

            entry.Points -= amount;
            this.AppendLedger(state, login, -amount, reason, ArenaMode.None, string.Empty, atUtc ?? DateTime.UtcNow);
            spent = true;
            return state;
        });

        return spent;
    }

    /// <summary>Atomically deducts Honor Points and persists a pending purchase reference for crash/stop recovery.</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="amount">Positive price to reserve.</param>
    /// <param name="itemKey">Shop item key.</param>
    /// <param name="atUtc">UTC timestamp.</param>
    /// <param name="referenceId">Unique reference identifier assigned to the purchase.</param>
    /// <returns><c>true</c> if reserved; otherwise <c>false</c>.</returns>
    public bool TryReservePurchase(string login, int amount, string itemKey, DateTime atUtc, out string referenceId)
    {
        referenceId = string.Empty;
        if (string.IsNullOrWhiteSpace(login) || amount <= 0)
        {
            return false;
        }

        var trimmedLogin = login.Trim();
        var pendingRef = Guid.NewGuid().ToString("N");
        var reserved = false;
        this.UpdateState(state =>
        {
            if (!state.Rankings.TryGetValue(trimmedLogin, out var entry) || entry.Points < amount)
            {
                return state;
            }

            entry.Points -= amount;
            state.PendingPurchases.Add(new ArenaPendingPurchase
            {
                ReferenceId = pendingRef,
                LoginName = trimmedLogin,
                ItemKey = itemKey,
                Price = amount,
                CreatedAtUtc = atUtc.ToUniversalTime(),
            });
            this.AppendLedger(state, trimmedLogin, -amount, $"arena_shop:{itemKey}", ArenaMode.None, pendingRef, atUtc);
            reserved = true;
            return state;
        });

        if (reserved)
        {
            referenceId = pendingRef;
        }

        return reserved;
    }

    /// <summary>Marks a pending Honor Points purchase as completed after the player's item has been durably saved.</summary>
    /// <param name="referenceId">The purchase reference identifier.</param>
    /// <returns><c>true</c> if the pending record was removed; otherwise <c>false</c>.</returns>
    public bool CompletePurchase(string referenceId)
    {
        if (string.IsNullOrWhiteSpace(referenceId))
        {
            return false;
        }

        var removed = false;
        this.UpdateState(state =>
        {
            removed = state.PendingPurchases.RemoveAll(p => string.Equals(p.ReferenceId, referenceId, StringComparison.Ordinal)) > 0;
            return state;
        });

        return removed;
    }

    /// <summary>Idempotently refunds a still-pending Honor Points purchase.</summary>
    /// <param name="referenceId">The purchase reference identifier.</param>
    /// <param name="atUtc">UTC timestamp.</param>
    /// <returns><c>true</c> if refunded; <c>false</c> if already completed or refunded.</returns>
    public bool RefundPendingPurchase(string referenceId, DateTime atUtc)
    {
        if (string.IsNullOrWhiteSpace(referenceId))
        {
            return false;
        }

        var refunded = false;
        this.UpdateState(state =>
        {
            var index = state.PendingPurchases.FindIndex(p => string.Equals(p.ReferenceId, referenceId, StringComparison.Ordinal));
            if (index < 0)
            {
                return state;
            }

            var pending = state.PendingPurchases[index];
            state.PendingPurchases.RemoveAt(index);
            var entry = GetOrCreateEntry(state, pending.LoginName, string.Empty);
            entry.Points += pending.Price;
            this.AppendLedger(state, pending.LoginName, pending.Price, $"arena_shop_refund:{pending.ItemKey}", ArenaMode.None, pending.ReferenceId, atUtc);
            refunded = true;
            return state;
        });

        return refunded;
    }

    /// <summary>Refunds all unresolved pending purchases for <paramref name="login"/> (for example after an unexpected stop).</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="atUtc">UTC timestamp.</param>
    /// <returns>The number of pending purchases refunded.</returns>
    public int RefundPendingPurchasesForLogin(string login, DateTime atUtc)
    {
        if (string.IsNullOrWhiteSpace(login))
        {
            return 0;
        }

        var trimmed = login.Trim();
        var refunded = 0;
        this.UpdateState(state =>
        {
            var matching = state.PendingPurchases
                .Where(p => string.Equals(p.LoginName, trimmed, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matching.Count == 0)
            {
                return state;
            }

            state.PendingPurchases.RemoveAll(p => string.Equals(p.LoginName, trimmed, StringComparison.OrdinalIgnoreCase));
            var entry = GetOrCreateEntry(state, trimmed, string.Empty);
            foreach (var pending in matching)
            {
                entry.Points += pending.Price;
                this.AppendLedger(state, trimmed, pending.Price, $"arena_shop_refund:{pending.ItemKey}", ArenaMode.None, pending.ReferenceId, atUtc);
                refunded++;
            }

            return state;
        });

        return refunded;
    }

    /// <summary>Refunds all unresolved pending purchases across all accounts (for example at server startup after an unexpected stop).</summary>
    /// <param name="atUtc">UTC timestamp.</param>
    /// <returns>The number of pending purchases refunded.</returns>
    public int RefundAllPendingPurchases(DateTime atUtc)
    {
        var refunded = 0;
        this.UpdateState(state =>
        {
            if (state.PendingPurchases.Count == 0)
            {
                return state;
            }

            var all = state.PendingPurchases.ToList();
            state.PendingPurchases.Clear();
            foreach (var pending in all)
            {
                var entry = GetOrCreateEntry(state, pending.LoginName, string.Empty);
                entry.Points += pending.Price;
                this.AppendLedger(state, pending.LoginName, pending.Price, $"arena_shop_refund:{pending.ItemKey}", ArenaMode.None, pending.ReferenceId, atUtc);
                refunded++;
            }

            return state;
        });

        return refunded;
    }

    /// <summary>Refunds Honor Points after a failed shop purchase.</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="amount">Positive amount to refund.</param>
    /// <param name="reason">Reason code.</param>
    /// <param name="atUtc">Optional UTC timestamp.</param>
    public void RefundPoints(string login, int amount, string reason = "arena_shop_refund", DateTime? atUtc = null)
        => this.AddPoints(login, string.Empty, amount, reason, ArenaMode.None, string.Empty, atUtc ?? DateTime.UtcNow);

    /// <summary>Records a finished Arena match result once, keyed by <see cref="ArenaMatch.MatchId"/>.</summary>
    /// <param name="match">The completed match.</param>
    /// <param name="completedUtc">UTC completion time.</param>
    public void RecordMatchResult(ArenaMatch match, DateTime completedUtc)
        => _ = this.TryRecordMatchResult(match, completedUtc);

    /// <summary>Records a finished Arena match result if it has not already been recorded.</summary>
    /// <param name="match">The completed match.</param>
    /// <param name="completedUtc">UTC completion time.</param>
    /// <returns><c>true</c> if newly recorded; <c>false</c> if unfinished or already recorded.</returns>
    public bool TryRecordMatchResult(ArenaMatch match, DateTime completedUtc)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (match.State != ArenaMatchState.Finished)
        {
            return false;
        }

        return this.TryRecordPendingMatchResult(ArenaPendingMatchResult.FromMatch(match, completedUtc));
    }

    /// <summary>Records a persisted finished Arena match snapshot if its <see cref="ArenaPendingMatchResult.MatchId"/> has not already been recorded.</summary>
    /// <param name="result">The finished match snapshot.</param>
    /// <returns><c>true</c> if newly recorded; <c>false</c> if invalid or already recorded.</returns>
    public bool TryRecordPendingMatchResult(ArenaPendingMatchResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (string.IsNullOrWhiteSpace(result.MatchId))
        {
            return false;
        }

        var (winPoints, lossPoints) = GetPointsForMode(result.Mode);
        var isDraw = result.IsDraw;
        var newlyRecorded = false;

        this.UpdateState(state =>
        {
            if (state.RecordedMatchIds.Contains(result.MatchId, StringComparer.Ordinal))
            {
                return state;
            }

            if (isDraw)
            {
                foreach (var p in result.Participants)
                {
                    if (string.IsNullOrWhiteSpace(p.LoginName))
                    {
                        continue;
                    }

                    var entry = GetOrCreateEntry(state, p.LoginName, p.CharacterName);
                    entry.Kills += p.Kills;
                    entry.Deaths += p.Deaths;
                }
            }
            else
            {
                var winners = result.Participants.Where(result.IsWinner).ToList();
                var losers = result.Participants.Where(p => !result.IsWinner(p)).ToList();

                var winnerAvgRating = winners.Count > 0
                    ? winners.Average(p => GetOrCreateEntry(state, p.LoginName, p.CharacterName).Rating)
                    : ArenaRankingEntry.DefaultRating;
                var loserAvgRating = losers.Count > 0
                    ? losers.Average(p => GetOrCreateEntry(state, p.LoginName, p.CharacterName).Rating)
                    : ArenaRankingEntry.DefaultRating;

                foreach (var p in result.Participants)
                {
                    if (string.IsNullOrWhiteSpace(p.LoginName))
                    {
                        continue;
                    }

                    var entry = GetOrCreateEntry(state, p.LoginName, p.CharacterName);
                    var won = result.IsWinner(p);
                    entry.Kills += p.Kills;
                    entry.Deaths += p.Deaths;
                    if (won)
                    {
                        entry.Wins++;
                        var delta = ComputeEloDelta(entry.Rating, loserAvgRating, 1.0);
                        entry.Rating = Math.Max(100, entry.Rating + delta);
                        if (winPoints > 0)
                        {
                            entry.Points += winPoints;
                            this.AppendLedger(state, p.LoginName, winPoints, "match_win", result.Mode, result.MatchId, result.CompletedUtc);
                        }
                    }
                    else
                    {
                        entry.Losses++;
                        var delta = ComputeEloDelta(entry.Rating, winnerAvgRating, 0.0);
                        entry.Rating = Math.Max(100, entry.Rating + delta);
                        if (lossPoints > 0 && !p.Forfeited)
                        {
                            entry.Points += lossPoints;
                            this.AppendLedger(state, p.LoginName, lossPoints, "match_participation", result.Mode, result.MatchId, result.CompletedUtc);
                        }
                    }
                }

                if (result.Mode == ArenaMode.GuildWar && result.TeamAGuildId > 0 && result.TeamBGuildId > 0)
                {
                    var guildA = GetOrCreateGuild(state, result.TeamAGuildId);
                    var guildB = GetOrCreateGuild(state, result.TeamBGuildId);
                    var aWon = result.WinningTeam == ArenaTeam.TeamA;
                    var deltaA = ComputeEloDelta(guildA.Rating, guildB.Rating, aWon ? 1.0 : 0.0);
                    var deltaB = ComputeEloDelta(guildB.Rating, guildA.Rating, aWon ? 0.0 : 1.0);
                    guildA.Rating = Math.Max(100, guildA.Rating + deltaA);
                    guildB.Rating = Math.Max(100, guildB.Rating + deltaB);
                    if (aWon)
                    {
                        guildA.Wins++;
                        guildB.Losses++;
                    }
                    else if (result.WinningTeam == ArenaTeam.TeamB)
                    {
                        guildB.Wins++;
                        guildA.Losses++;
                    }
                }
            }

            state.RecordedMatchIds.Add(result.MatchId);
            var maxMatches = Math.Max(1, this.MaxRecordedMatchIds);
            if (state.RecordedMatchIds.Count > maxMatches)
            {
                state.RecordedMatchIds.RemoveRange(0, state.RecordedMatchIds.Count - maxMatches);
            }

            newlyRecorded = true;
            return state;
        });

        return newlyRecorded;
    }

    /// <summary>Loads persisted pending match results awaiting retry.</summary>
    /// <returns>The persisted list of pending match results.</returns>
    public List<ArenaPendingMatchResult> ReadPendingResults()
        => this._stateStore.Read<List<ArenaPendingMatchResult>>(this._fileName, PendingResultsSectionKey) ?? [];

    /// <summary>Persists the current pending match results awaiting retry.</summary>
    /// <param name="pendingResults">The pending results snapshot.</param>
    public void SavePendingResults(IReadOnlyList<ArenaPendingMatchResult> pendingResults)
    {
        ArgumentNullException.ThrowIfNull(pendingResults);
        var copy = pendingResults.ToList();
        _ = this._stateStore.Update<List<ArenaPendingMatchResult>>(this._fileName, PendingResultsSectionKey, _ => copy);
    }

    /// <summary>Gets the top player ladder entries from the lock-free snapshot ordered by rating descending, then wins and kills.</summary>
    /// <param name="limit">Maximum rows to return.</param>
    /// <returns>Sorted leaderboard entries.</returns>
    public IReadOnlyList<ArenaRankingEntry> GetTopPlayers(int limit = 20)
    {
        var count = Math.Clamp(limit, 1, 100);
        var snapshot = this.GetOrLoadSnapshot();
        return snapshot.TopPlayers.Count == 0 ? [] : [.. snapshot.TopPlayers.Take(count)];
    }

    /// <summary>Gets the top Guild War ladder entries from the lock-free snapshot ordered by rating descending.</summary>
    /// <param name="limit">Maximum rows to return.</param>
    /// <returns>Sorted guild leaderboard entries.</returns>
    public IReadOnlyList<ArenaGuildRankingEntry> GetTopGuilds(int limit = 20)
    {
        var count = Math.Clamp(limit, 1, 100);
        var snapshot = this.GetOrLoadSnapshot();
        return snapshot.TopGuilds.Count == 0 ? [] : [.. snapshot.TopGuilds.Take(count)];
    }

    /// <summary>Gets recent Honor Points ledger entries for <paramref name="login"/> from the lock-free snapshot.</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="limit">Maximum entries to return.</param>
    /// <returns>Ledger entries newest first.</returns>
    public IReadOnlyList<ArenaPointsLedgerEntry> GetLedger(string login, int limit = 20)
    {
        var snapshot = this.GetOrLoadSnapshot();
        if (snapshot.Ledger.Count == 0)
        {
            return [];
        }

        return
        [
            .. snapshot.Ledger
                .Where(e => string.Equals(e.LoginName, login, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.AtUtc)
                .Take(Math.Clamp(limit, 1, 100)),
        ];
    }

    private static (int WinPoints, int LossPoints) GetPointsForMode(ArenaMode mode) => mode switch
    {
        ArenaMode.Duel1v1 => (25, 5),
        ArenaMode.Team5v5 => (40, 10),
        ArenaMode.BattleRoyale => (60, 10),
        ArenaMode.GuildWar => (50, 10),
        _ => (0, 0),
    };

    private static int ComputeEloDelta(double rating, double opponentRating, double actualScore)
    {
        var expected = 1.0 / (1.0 + Math.Pow(10.0, (opponentRating - rating) / 400.0));
        return (int)Math.Round(EloKFactor * (actualScore - expected));
    }

    private static ArenaRankingEntry GetOrCreateEntry(ArenaRankingState state, string login, string characterName)
    {
        var key = login.Trim();
        if (!state.Rankings.TryGetValue(key, out var entry))
        {
            entry = new ArenaRankingEntry { LoginName = key };
            state.Rankings[key] = entry;
        }

        if (!string.IsNullOrWhiteSpace(characterName))
        {
            entry.CharacterName = characterName;
        }

        return entry;
    }

    private static ArenaGuildRankingEntry GetOrCreateGuild(ArenaRankingState state, uint guildId)
    {
        var key = guildId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!state.GuildRankings.TryGetValue(key, out var entry))
        {
            entry = new ArenaGuildRankingEntry { GuildId = guildId };
            state.GuildRankings[key] = entry;
        }

        return entry;
    }

    private ArenaRankingSnapshot GetOrLoadSnapshot()
    {
        var snapshot = this._snapshot;
        if (snapshot is not null)
        {
            return snapshot;
        }

        snapshot = ArenaRankingSnapshot.FromState(this._stateStore.Read<ArenaRankingState>(this._fileName, SectionKey));
        this._snapshot = snapshot;
        return snapshot;
    }

    private void UpdateState(Func<ArenaRankingState, ArenaRankingState> update)
    {
        var updated = this._stateStore.Update<ArenaRankingState>(this._fileName, SectionKey, existing => update(existing ?? new ArenaRankingState()));
        this._snapshot = ArenaRankingSnapshot.FromState(updated);
    }

    private void AppendLedger(ArenaRankingState state, string login, int delta, string reason, ArenaMode mode, string matchId, DateTime atUtc)
    {
        var normalizedLogin = login.Trim();
        state.Ledger.Add(new ArenaPointsLedgerEntry
        {
            LoginName = normalizedLogin,
            Delta = delta,
            Reason = reason,
            Mode = mode,
            MatchId = matchId,
            AtUtc = atUtc.ToUniversalTime(),
        });

        var maxPerAccount = Math.Max(1, this.MaxLedgerEntriesPerAccount);
        var accountIndices = new List<int>();
        for (var i = 0; i < state.Ledger.Count; i++)
        {
            if (string.Equals(state.Ledger[i].LoginName, normalizedLogin, StringComparison.OrdinalIgnoreCase))
            {
                accountIndices.Add(i);
            }
        }

        var overflow = accountIndices.Count - maxPerAccount;
        if (overflow <= 0)
        {
            return;
        }

        // Remove only this account's oldest entries so other (quiet) accounts retain their full history.
        var toRemove = accountIndices
            .OrderBy(i => state.Ledger[i].AtUtc)
            .ThenBy(i => i)
            .Take(overflow)
            .OrderByDescending(i => i)
            .ToList();
        foreach (var index in toRemove)
        {
            state.Ledger.RemoveAt(index);
        }
    }
}
