// <copyright file="S9MatchingBoard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S9Matching;

using System.Runtime.CompilerServices;

/// <summary>In-memory per-game-context party and guild matching board for Season 9.</summary>
public sealed class S9MatchingBoard
{
    private static readonly ConditionalWeakTable<IGameContext, S9MatchingBoard> Boards = [];

    private readonly object _gate = new();
    private readonly List<MatchingListing> _listings = [];

    /// <summary>Gets the number of active listings on the board.</summary>
    public int ListingCount
    {
        get
        {
            lock (this._gate)
            {
                return this._listings.Count;
            }
        }
    }

    internal object SyncRoot => this._gate;

    internal List<MatchingListing> Listings => this._listings;

    /// <summary>Gets the <see cref="S9MatchingBoard"/> associated with <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The board instance.</returns>
    public static S9MatchingBoard Of(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Boards.GetValue(context, _ => new S9MatchingBoard());
    }

    internal sealed class MatchingListing
    {
        public string Id { get; init; } = Guid.NewGuid().ToString("N")[..10];

        public string Kind { get; init; } = "party";

        public required Player LeaderPlayer { get; init; }

        public string LeaderName { get; init; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public int MinLevel { get; set; } = 1;

        public int MaxLevel { get; set; } = 400;

        public int MaxMembers { get; set; } = 5;

        public string GuildName { get; init; } = string.Empty;

        public List<MatchingApplicant> Applicants { get; } = [];
    }

    internal sealed class MatchingApplicant
    {
        public required Player Player { get; init; }

        public string Name { get; init; } = string.Empty;

        public int Level { get; init; }

        public string ClassName { get; init; } = string.Empty;
    }
}
