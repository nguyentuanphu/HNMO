// <copyright file="ArenaRankingStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

using HNMO.GameLogic.PlugIns;

/// <summary>Persists Arena ladder ratings, Honor Points, guild rankings, and the points ledger via <see cref="IHnmoStateStore"/>.</summary>
public sealed class ArenaRankingStore
{
    /// <summary>Default section key inside the state store document.</summary>
    public const string SectionKey = "arenaRankings";

    private const int EloKFactor = 32;
    private const int MaxLedgerEntries = 500;

    private readonly IHnmoStateStore _stateStore;
    private readonly string _fileName;

    /// <summary>Initializes a new instance of the <see cref="ArenaRankingStore"/> class.</summary>
    /// <param name="stateStore">The backing state store.</param>
    /// <param name="fileName">State file key.</param>
    public ArenaRankingStore(IHnmoStateStore stateStore, string fileName = "../save/arena.json")
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        this._stateStore = stateStore;
        this._fileName = fileName;
    }

    /// <summary>Gets the current ranking entry for <paramref name="login"/> (returning defaults if absent).</summary>
    /// <param name="login">The account login name.</param>
    /// <returns>A copy of the ranking entry.</returns>
    public ArenaRankingEntry GetEntry(string login)
    {
        if (string.IsNullOrWhiteSpace(login))
        {
            return new ArenaRankingEntry();
        }

        var state = this._stateStore.Read<ArenaRankingState>(this._fileName, SectionKey);
        if (state is not null && state.Rankings.TryGetValue(login.Trim(), out var entry))
        {
            return new ArenaRankingEntry
            {
                LoginName = entry.LoginName,
                CharacterName = entry.CharacterName,
                Rating = entry.Rating,
                Points = entry.Points,
                Wins = entry.Wins,
                Losses = entry.Losses,
                Kills = entry.Kills,
                Deaths = entry.Deaths,
            };
        }

        return new ArenaRankingEntry { LoginName = login.Trim() };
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

        this._stateStore.Update<ArenaRankingState>(this._fileName, SectionKey, existing =>
        {
            var state = existing ?? new ArenaRankingState();
            var entry = GetOrCreateEntry(state, login, characterName);
            entry.Points += amount;
            AppendLedger(state, login, amount, reason, mode, matchId, atUtc);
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
        this._stateStore.Update<ArenaRankingState>(this._fileName, SectionKey, existing =>
        {
            var state = existing ?? new ArenaRankingState();
            if (!state.Rankings.TryGetValue(login.Trim(), out var entry) || entry.Points < amount)
            {
                return state;
            }

            entry.Points -= amount;
            AppendLedger(state, login, -amount, reason, ArenaMode.None, string.Empty, atUtc ?? DateTime.UtcNow);
            spent = true;
            return state;
        });

        return spent;
    }

    /// <summary>Refunds Honor Points after a failed shop purchase.</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="amount">Positive amount to refund.</param>
    /// <param name="reason">Reason code.</param>
    /// <param name="atUtc">Optional UTC timestamp.</param>
    public void RefundPoints(string login, int amount, string reason = "arena_shop_refund", DateTime? atUtc = null)
        => this.AddPoints(login, string.Empty, amount, reason, ArenaMode.None, string.Empty, atUtc ?? DateTime.UtcNow);

    /// <summary>Records a finished Arena match result, updating Elo ratings, wins/losses, K/D, guild ratings, and Honor Points.</summary>
    /// <param name="match">The completed match.</param>
    /// <param name="completedUtc">UTC completion time.</param>
    public void RecordMatchResult(ArenaMatch match, DateTime completedUtc)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (match.State != ArenaMatchState.Finished)
        {
            return;
        }

        var (winPoints, lossPoints) = GetPointsForMode(match.Mode);
        this._stateStore.Update<ArenaRankingState>(this._fileName, SectionKey, existing =>
        {
            var state = existing ?? new ArenaRankingState();
            var winners = match.Participants.Where(match.IsWinner).ToList();
            var losers = match.Participants.Where(p => !match.IsWinner(p)).ToList();

            var winnerAvgRating = winners.Count > 0
                ? winners.Average(p => GetOrCreateEntry(state, p.LoginName, p.CharacterName).Rating)
                : ArenaRankingEntry.DefaultRating;
            var loserAvgRating = losers.Count > 0
                ? losers.Average(p => GetOrCreateEntry(state, p.LoginName, p.CharacterName).Rating)
                : ArenaRankingEntry.DefaultRating;

            foreach (var p in match.Participants)
            {
                if (string.IsNullOrWhiteSpace(p.LoginName))
                {
                    continue;
                }

                var entry = GetOrCreateEntry(state, p.LoginName, p.CharacterName);
                var won = match.IsWinner(p);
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
                        AppendLedger(state, p.LoginName, winPoints, "match_win", match.Mode, match.MatchId, completedUtc);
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
                        AppendLedger(state, p.LoginName, lossPoints, "match_participation", match.Mode, match.MatchId, completedUtc);
                    }
                }
            }

            if (match.Mode == ArenaMode.GuildWar && match.TeamAGuildId > 0 && match.TeamBGuildId > 0)
            {
                var guildA = GetOrCreateGuild(state, match.TeamAGuildId);
                var guildB = GetOrCreateGuild(state, match.TeamBGuildId);
                var aWon = match.WinningTeam == ArenaTeam.TeamA;
                var deltaA = ComputeEloDelta(guildA.Rating, guildB.Rating, aWon ? 1.0 : 0.0);
                var deltaB = ComputeEloDelta(guildB.Rating, guildA.Rating, aWon ? 0.0 : 1.0);
                guildA.Rating = Math.Max(100, guildA.Rating + deltaA);
                guildB.Rating = Math.Max(100, guildB.Rating + deltaB);
                if (aWon)
                {
                    guildA.Wins++;
                    guildB.Losses++;
                }
                else if (match.WinningTeam == ArenaTeam.TeamB)
                {
                    guildB.Wins++;
                    guildA.Losses++;
                }
            }

            return state;
        });
    }

    /// <summary>Gets the top player ladder entries ordered by rating descending, then wins and kills.</summary>
    /// <param name="limit">Maximum rows to return.</param>
    /// <returns>Sorted leaderboard entries.</returns>
    public IReadOnlyList<ArenaRankingEntry> GetTopPlayers(int limit = 20)
    {
        var count = Math.Clamp(limit, 1, 100);
        var state = this._stateStore.Read<ArenaRankingState>(this._fileName, SectionKey);
        if (state is null || state.Rankings.Count == 0)
        {
            return [];
        }

        return
        [
            .. state.Rankings.Values
                .OrderByDescending(e => e.Rating)
                .ThenByDescending(e => e.Wins)
                .ThenByDescending(e => e.Kills)
                .ThenBy(e => e.LoginName, StringComparer.OrdinalIgnoreCase)
                .Take(count),
        ];
    }

    /// <summary>Gets the top Guild War ladder entries ordered by rating descending.</summary>
    /// <param name="limit">Maximum rows to return.</param>
    /// <returns>Sorted guild leaderboard entries.</returns>
    public IReadOnlyList<ArenaGuildRankingEntry> GetTopGuilds(int limit = 20)
    {
        var count = Math.Clamp(limit, 1, 100);
        var state = this._stateStore.Read<ArenaRankingState>(this._fileName, SectionKey);
        if (state is null || state.GuildRankings.Count == 0)
        {
            return [];
        }

        return
        [
            .. state.GuildRankings.Values
                .OrderByDescending(e => e.Rating)
                .ThenByDescending(e => e.Wins)
                .ThenBy(e => e.GuildId)
                .Take(count),
        ];
    }

    /// <summary>Gets recent Honor Points ledger entries for <paramref name="login"/>.</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="limit">Maximum entries to return.</param>
    /// <returns>Ledger entries newest first.</returns>
    public IReadOnlyList<ArenaPointsLedgerEntry> GetLedger(string login, int limit = 20)
    {
        var state = this._stateStore.Read<ArenaRankingState>(this._fileName, SectionKey);
        if (state is null || state.Ledger.Count == 0)
        {
            return [];
        }

        return
        [
            .. state.Ledger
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

    private static void AppendLedger(ArenaRankingState state, string login, int delta, string reason, ArenaMode mode, string matchId, DateTime atUtc)
    {
        state.Ledger.Add(new ArenaPointsLedgerEntry
        {
            LoginName = login.Trim(),
            Delta = delta,
            Reason = reason,
            Mode = mode,
            MatchId = matchId,
            AtUtc = atUtc.ToUniversalTime(),
        });

        if (state.Ledger.Count > MaxLedgerEntries)
        {
            state.Ledger.RemoveRange(0, state.Ledger.Count - MaxLedgerEntries);
        }
    }
}
