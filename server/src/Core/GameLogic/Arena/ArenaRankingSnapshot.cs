// <copyright file="ArenaRankingSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

/// <summary>Immutable read snapshot of Arena rankings and ledger entries for lock-free reads.</summary>
internal sealed class ArenaRankingSnapshot
{
    private ArenaRankingSnapshot(
        Dictionary<string, ArenaRankingEntry> rankings,
        IReadOnlyList<ArenaRankingEntry> topPlayers,
        IReadOnlyList<ArenaGuildRankingEntry> topGuilds,
        IReadOnlyList<ArenaPointsLedgerEntry> ledger)
    {
        this.Rankings = rankings;
        this.TopPlayers = topPlayers;
        this.TopGuilds = topGuilds;
        this.Ledger = ledger;
    }

    /// <summary>Gets the empty snapshot.</summary>
    public static ArenaRankingSnapshot Empty { get; } = new(
        new Dictionary<string, ArenaRankingEntry>(StringComparer.OrdinalIgnoreCase),
        [],
        [],
        []);

    /// <summary>Gets copied per-account ranking entries keyed by login name.</summary>
    public Dictionary<string, ArenaRankingEntry> Rankings { get; }

    /// <summary>Gets player entries sorted by rating descending, wins descending, kills descending, login ascending.</summary>
    public IReadOnlyList<ArenaRankingEntry> TopPlayers { get; }

    /// <summary>Gets guild entries sorted by rating descending, wins descending, guild ID ascending.</summary>
    public IReadOnlyList<ArenaGuildRankingEntry> TopGuilds { get; }

    /// <summary>Gets copied ledger entries.</summary>
    public IReadOnlyList<ArenaPointsLedgerEntry> Ledger { get; }

    /// <summary>Builds an immutable snapshot from a mutable <see cref="ArenaRankingState"/>.</summary>
    /// <param name="state">The source state, or <c>null</c>.</param>
    /// <returns>The constructed snapshot.</returns>
    public static ArenaRankingSnapshot FromState(ArenaRankingState? state)
    {
        if (state is null)
        {
            return Empty;
        }

        var rankings = new Dictionary<string, ArenaRankingEntry>(state.Rankings.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, entry) in state.Rankings)
        {
            rankings[key] = Clone(entry);
        }

        var topPlayers = rankings.Values
            .OrderByDescending(e => e.Rating)
            .ThenByDescending(e => e.Wins)
            .ThenByDescending(e => e.Kills)
            .ThenBy(e => e.LoginName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var topGuilds = state.GuildRankings.Values
            .Select(Clone)
            .OrderByDescending(e => e.Rating)
            .ThenByDescending(e => e.Wins)
            .ThenBy(e => e.GuildId)
            .ToArray();

        var ledger = state.Ledger.Select(Clone).ToArray();
        return new ArenaRankingSnapshot(rankings, topPlayers, topGuilds, ledger);
    }

    /// <summary>Clones a player ranking entry.</summary>
    /// <param name="entry">The entry to clone.</param>
    /// <returns>A copy of <paramref name="entry"/>.</returns>
    public static ArenaRankingEntry Clone(ArenaRankingEntry entry) => new()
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

    private static ArenaGuildRankingEntry Clone(ArenaGuildRankingEntry entry) => new()
    {
        GuildId = entry.GuildId,
        Rating = entry.Rating,
        Wins = entry.Wins,
        Losses = entry.Losses,
    };

    private static ArenaPointsLedgerEntry Clone(ArenaPointsLedgerEntry entry) => new()
    {
        Id = entry.Id,
        LoginName = entry.LoginName,
        Delta = entry.Delta,
        Reason = entry.Reason,
        Mode = entry.Mode,
        MatchId = entry.MatchId,
        AtUtc = entry.AtUtc,
    };
}
