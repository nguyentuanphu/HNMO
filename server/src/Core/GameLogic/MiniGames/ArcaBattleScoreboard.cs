// <copyright file="ArcaBattleScoreboard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;

/// <summary>
/// Thread-safe guild scoreboard and obelisk ownership tracker for an Arca Battle instance.
/// </summary>
public sealed class ArcaBattleScoreboard
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, int> _scores = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, string> _obelisks = [];

    /// <summary>Adds points to a guild score (ignoring non-positive deltas or blank guild names).</summary>
    /// <param name="guildName">The guild name.</param>
    /// <param name="points">Points to add (must be &gt; 0).</param>
    /// <returns>The updated score for the guild, or 0 if ignored.</returns>
    public int AddPoints(string guildName, int points)
    {
        if (string.IsNullOrWhiteSpace(guildName) || points <= 0)
        {
            return 0;
        }

        lock (this._gate)
        {
            var next = this._scores.GetValueOrDefault(guildName) + points;
            this._scores[guildName] = next;
            return next;
        }
    }

    /// <summary>Records ownership of an obelisk by a guild.</summary>
    /// <param name="obeliskId">The obelisk identifier.</param>
    /// <param name="guildName">The capturing guild name.</param>
    /// <returns><c>true</c> if ownership changed.</returns>
    public bool CaptureObelisk(int obeliskId, string guildName)
    {
        if (string.IsNullOrWhiteSpace(guildName))
        {
            return false;
        }

        lock (this._gate)
        {
            if (this._obelisks.TryGetValue(obeliskId, out var current)
                && string.Equals(current, guildName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            this._obelisks[obeliskId] = guildName;
            return true;
        }
    }

    /// <summary>Gets the guild currently controlling an obelisk, if any.</summary>
    /// <param name="obeliskId">The obelisk identifier.</param>
    /// <returns>The guild name, or <c>null</c> if uncaptured.</returns>
    public string? GetObeliskOwner(int obeliskId)
    {
        lock (this._gate)
        {
            return this._obelisks.GetValueOrDefault(obeliskId);
        }
    }

    /// <summary>Gets the current score of a guild.</summary>
    /// <param name="guildName">The guild name.</param>
    /// <returns>The score, or 0 if none recorded.</returns>
    public int GetScore(string guildName)
    {
        if (string.IsNullOrWhiteSpace(guildName))
        {
            return 0;
        }

        lock (this._gate)
        {
            return this._scores.GetValueOrDefault(guildName);
        }
    }

    /// <summary>Determines the winning guild (highest score, then most obelisks, then ordinal-ignore-case name).</summary>
    /// <returns>The winning guild name, or <c>null</c> when no guilds scored or captured an obelisk.</returns>
    public string? GetWinner()
    {
        lock (this._gate)
        {
            if (this._scores.Count == 0 && this._obelisks.Count == 0)
            {
                return null;
            }

            var obeliskCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var owner in this._obelisks.Values)
            {
                obeliskCounts[owner] = obeliskCounts.GetValueOrDefault(owner) + 1;
            }

            var guilds = new HashSet<string>(this._scores.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var owner in obeliskCounts.Keys)
            {
                guilds.Add(owner);
            }

            string? best = null;
            var bestScore = -1;
            var bestObelisks = -1;
            foreach (var guild in guilds)
            {
                var score = this._scores.GetValueOrDefault(guild);
                var count = obeliskCounts.GetValueOrDefault(guild);
                if (best is null
                    || score > bestScore
                    || (score == bestScore && count > bestObelisks)
                    || (score == bestScore && count == bestObelisks && string.Compare(guild, best, StringComparison.OrdinalIgnoreCase) < 0))
                {
                    best = guild;
                    bestScore = score;
                    bestObelisks = count;
                }
            }

            return best;
        }
    }

    /// <summary>Clears all scores and obelisk ownership.</summary>
    public void Reset()
    {
        lock (this._gate)
        {
            this._scores.Clear();
            this._obelisks.Clear();
        }
    }
}
