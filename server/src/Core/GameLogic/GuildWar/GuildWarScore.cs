// <copyright file="GuildWarScore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GuildWar;

using System.Threading;

/// <summary>The points of a war between two guilds.</summary>
/// <param name="maximumScore">The points with which a guild wins.</param>
public sealed class GuildWarScore(int maximumScore)
{
    private readonly Lock _lock = new();
    private int _first;
    private int _second;
    private GuildWarTeam? _winners;

    /// <summary>Gets the points with which a guild wins.</summary>
    public int MaximumScore { get; } = maximumScore;

    /// <summary>Gets the points of the first guild.</summary>
    public int FirstGuildScore => this.Read(() => this._first);

    /// <summary>Gets the points of the second guild.</summary>
    public int SecondGuildScore => this.Read(() => this._second);

    /// <summary>Gets the guild which has won; <c>null</c> as long as none has enough points.</summary>
    public GuildWarTeam? Winners => this.Read(() => this._winners);

    /// <summary>Gets a value indicating whether a guild has won.</summary>
    public bool HasEnded => this.Winners is not null;

    /// <summary>Adds points. The last ones can lead to more than the maximum.</summary>
    /// <param name="team">The guild.</param>
    /// <param name="points">The points.</param>
    /// <returns><c>false</c> if a guild has already won.</returns>
    public bool AddPoints(GuildWarTeam team, int points)
    {
        lock (this._lock)
        {
            if (this._winners is not null)
            {
                return false;
            }

            var score = team == GuildWarTeam.First ? this._first += points : this._second += points;
            if (score >= this.MaximumScore)
            {
                this._winners = team;
            }

            return true;
        }
    }

    private T Read<T>(Func<T> read)
    {
        lock (this._lock)
        {
            return read();
        }
    }
}
