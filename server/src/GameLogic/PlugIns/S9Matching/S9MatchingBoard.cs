// <copyright file="S9MatchingBoard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S9Matching;

using System.Runtime.CompilerServices;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.Interfaces;

/// <summary>What a matching board lists: parties looking for members, or guilds looking for members.</summary>
public enum S9MatchingKind
{
    /// <summary>Party matching.</summary>
    Party,

    /// <summary>Guild matching.</summary>
    Guild,
}

/// <summary>Why a matching action didn't go through (the window shows the message).</summary>
public enum S9MatchingError
{
    /// <summary>It went through.</summary>
    None,

    /// <summary>The request was not understood.</summary>
    Invalid,

    /// <summary>No such listing, or the applicant left.</summary>
    NotFound,

    /// <summary>Party: in another party and not its master; guild: not a guild master.</summary>
    NotLeader,

    /// <summary>Party: already in a party; guild: already in a guild.</summary>
    AlreadyMember,

    /// <summary>The character's level is outside the listing's range.</summary>
    Level,

    /// <summary>The party is full.</summary>
    Full,

    /// <summary>One of the two is busy (not in the world, in an event which allows no party, ...).</summary>
    Busy,

    /// <summary>A rule of the server refuses it (e.g. different Gens).</summary>
    Denied,

    /// <summary>The own listing can't be joined.</summary>
    Own,

    /// <summary>Too many listings on the board.</summary>
    BoardFull,

    /// <summary>Guild: the character is below level 6 (as for a guild request by hand).</summary>
    GuildLevel,

    /// <summary>The player posts or joins too fast (1 per 3 seconds).</summary>
    TooFast,
}

/// <summary>A listing on the board.</summary>
/// <param name="Id">The listing's id.</param>
/// <param name="Kind">Party or guild.</param>
/// <param name="Leader">The player who posted it (party master or guild master).</param>
/// <param name="Title">The title.</param>
/// <param name="MinLevel">The lowest level which may join.</param>
/// <param name="MaxLevel">The highest level which may join.</param>
/// <param name="Guild">The guild's name (guild listings).</param>
public sealed record S9MatchingListing(int Id, S9MatchingKind Kind, Player Leader, string Title, int MinLevel, int MaxLevel, string? Guild)
{
    /// <summary>Gets the players who asked to join, oldest first.</summary>
    public List<Player> Applicants { get; } = [];
}

/// <summary>The outcome of a matching action, and the players to tell about it.</summary>
/// <param name="Error">Why it didn't go through, or <see cref="S9MatchingError.None"/>.</param>
/// <param name="Notices">Players to tell (event: applied, accepted, rejected, removed; and the other player's name).</param>
public sealed record S9MatchingResult(S9MatchingError Error, IReadOnlyList<(Player To, string Event, string Name)> Notices)
{
    /// <summary>Gets a result which went through and tells nobody.</summary>
    public static S9MatchingResult Ok { get; } = new(S9MatchingError.None, []);

    /// <summary>Gets whether it went through.</summary>
    public bool Success => this.Error == S9MatchingError.None;

    /// <summary>A result with an error.</summary>
    /// <param name="error">The error.</param>
    /// <returns>The result.</returns>
    public static S9MatchingResult Fail(S9MatchingError error) => new(error, []);
}

/// <summary>
/// Season 9 Party and Guild matching of one game server: listings and join requests in memory only. A player's
/// listings and requests go when the player leaves the world (logout, character selection) and with a restart.
/// </summary>
public sealed class S9MatchingBoard
{
    /// <summary>The longest title.</summary>
    public const int MaximumTitleLength = 40;

    /// <summary>The most listings shown in one answer.</summary>
    public const int MaximumShown = 50;

    /// <summary>The most listings on one board (party or guild).</summary>
    public const int MaximumListings = 500;

    /// <summary>The most applicants of one listing.</summary>
    public const int MaximumApplicants = 20;

    /// <summary>The lowest level which may join a guild (the same rule as a guild request by hand).</summary>
    public const int MinimumGuildLevel = 6;

    /// <summary>The time between two posts or joins of one player.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(3);

    private static readonly ConditionalWeakTable<IGameContext, S9MatchingBoard> Boards = new();
    private static readonly ConditionalWeakTable<Player, StrongBox<DateTime>> LastAction = new();

    private readonly object _lock = new();
    private readonly List<S9MatchingListing> _listings = [];
    private int _nextId;

    /// <summary>Gets or sets the clock (tests).</summary>
    public static Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>Gets the board of a game server.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The board.</returns>
    public static S9MatchingBoard Of(IGameContext context) => Boards.GetValue(context, _ => new S9MatchingBoard());

    /// <summary>Lists the listings of a kind whose title, leader or guild contains the keyword (at most 50).</summary>
    /// <param name="kind">Party or guild.</param>
    /// <param name="keyword">The keyword; empty lists all.</param>
    /// <returns>The listings, newest first.</returns>
    public IReadOnlyList<S9MatchingListing> Search(S9MatchingKind kind, string? keyword)
    {
        var q = Clean(keyword, MaximumTitleLength);
        lock (this._lock)
        {
            return this._listings
                .Where(l => l.Kind == kind)
                .Where(l => q.Length == 0
                    || l.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || l.Leader.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || (l.Guild?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
                .OrderByDescending(l => l.Id)
                .Take(MaximumShown)
                .ToList();
        }
    }

    /// <summary>Gets the player's own listing of a kind.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">Party or guild.</param>
    /// <returns>The listing, or <c>null</c>.</returns>
    public S9MatchingListing? ListingOf(Player player, S9MatchingKind kind)
    {
        lock (this._lock)
        {
            return this._listings.FirstOrDefault(l => l.Kind == kind && ReferenceEquals(l.Leader, player));
        }
    }

    /// <summary>Gets the listing which the player asked to join.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">Party or guild.</param>
    /// <returns>The listing, or <c>null</c>.</returns>
    public S9MatchingListing? ApplicationOf(Player player, S9MatchingKind kind)
    {
        lock (this._lock)
        {
            return this._listings.FirstOrDefault(l => l.Kind == kind && l.Applicants.Contains(player));
        }
    }

    /// <summary>Gets the applicants of the player's own listing.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">Party or guild.</param>
    /// <returns>The applicants.</returns>
    public IReadOnlyList<Player> ApplicantsOf(Player player, S9MatchingKind kind)
    {
        lock (this._lock)
        {
            return this.ListingOfLocked(player, kind)?.Applicants.ToList() ?? [];
        }
    }

    /// <summary>
    /// Posts (or replaces) the player's listing. Party: the player is the party master or in no party, and the party
    /// isn't full. Guild: the player is a guild master.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">Party or guild.</param>
    /// <param name="title">The title (cut to 40 characters).</param>
    /// <param name="minLevel">The lowest level.</param>
    /// <param name="maxLevel">The highest level.</param>
    /// <returns>The outcome.</returns>
    public async ValueTask<S9MatchingResult> PostAsync(Player player, S9MatchingKind kind, string? title, int minLevel, int maxLevel)
    {
        var text = Clean(title, MaximumTitleLength);
        if (text.Length == 0 || minLevel < 1 || maxLevel < minLevel || maxLevel > 1000)
        {
            return S9MatchingResult.Fail(S9MatchingError.Invalid);
        }

        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return S9MatchingResult.Fail(S9MatchingError.Busy);
        }

        if (!TryAct(player))
        {
            return S9MatchingResult.Fail(S9MatchingError.TooFast);
        }

        string? guild = null;
        if (kind == S9MatchingKind.Party)
        {
            if (player.Party is { } party && (!Equals(party.PartyMaster, player) || party.PartyList.Count >= party.MaxPartySize))
            {
                return S9MatchingResult.Fail(Equals(party.PartyMaster, player) ? S9MatchingError.Full : S9MatchingError.NotLeader);
            }
        }
        else
        {
            if (player.GuildStatus?.Position != GuildPosition.GuildMaster)
            {
                return S9MatchingResult.Fail(S9MatchingError.NotLeader);
            }

            if ((player.GameContext as IGameServerContext)?.GuildServer is { } guildServer)
            {
                guild = (await guildServer.GetGuildAsync(player.GuildStatus.GuildId).ConfigureAwait(false))?.Name;
            }
        }

        lock (this._lock)
        {
            var old = this.ListingOfLocked(player, kind);
            if (old is null && this._listings.Count(l => l.Kind == kind) >= MaximumListings)
            {
                return S9MatchingResult.Fail(S9MatchingError.BoardFull);
            }

            var listing = new S9MatchingListing(++this._nextId, kind, player, text, minLevel, maxLevel, guild);
            if (old is not null)
            {
                // The applicants keep their requests on the new listing.
                listing.Applicants.AddRange(old.Applicants);
                this._listings.Remove(old);
            }

            this._listings.Add(listing);
            return S9MatchingResult.Ok;
        }
    }

    /// <summary>Removes the player's listing; its applicants are told.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">Party or guild.</param>
    /// <returns>The outcome.</returns>
    public S9MatchingResult Remove(Player player, S9MatchingKind kind)
    {
        lock (this._lock)
        {
            if (this.ListingOfLocked(player, kind) is not { } listing)
            {
                return S9MatchingResult.Fail(S9MatchingError.NotFound);
            }

            this._listings.Remove(listing);
            return new(S9MatchingError.None, listing.Applicants.Select(a => (a, "removed", player.Name)).ToList());
        }
    }

    /// <summary>Asks to join a listing (replaces an earlier request of the same kind); the leader is told.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">Party or guild.</param>
    /// <param name="listingId">The listing.</param>
    /// <returns>The outcome.</returns>
    public S9MatchingResult Join(Player player, S9MatchingKind kind, int listingId)
    {
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return S9MatchingResult.Fail(S9MatchingError.Busy);
        }

        if (kind == S9MatchingKind.Party ? player.Party is not null : player.GuildStatus is not null)
        {
            return S9MatchingResult.Fail(S9MatchingError.AlreadyMember);
        }

        if (kind == S9MatchingKind.Guild && player.Level < MinimumGuildLevel)
        {
            return S9MatchingResult.Fail(S9MatchingError.GuildLevel);
        }

        if (!TryAct(player))
        {
            return S9MatchingResult.Fail(S9MatchingError.TooFast);
        }

        lock (this._lock)
        {
            var listing = this._listings.FirstOrDefault(l => l.Id == listingId && l.Kind == kind);
            if (listing is null)
            {
                return S9MatchingResult.Fail(S9MatchingError.NotFound);
            }

            if (ReferenceEquals(listing.Leader, player))
            {
                return S9MatchingResult.Fail(S9MatchingError.Own);
            }

            if (player.Level < listing.MinLevel || player.Level > listing.MaxLevel)
            {
                return S9MatchingResult.Fail(S9MatchingError.Level);
            }

            if (listing.Applicants.Contains(player))
            {
                return S9MatchingResult.Ok;
            }

            if (listing.Applicants.Count >= MaximumApplicants)
            {
                return S9MatchingResult.Fail(S9MatchingError.Full);
            }

            foreach (var other in this._listings.Where(l => l.Kind == kind))
            {
                other.Applicants.Remove(player);
            }

            listing.Applicants.Add(player);
            return new(S9MatchingError.None, [(listing.Leader, "applied", player.Name)]);
        }
    }

    /// <summary>Takes back the player's request of a kind.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">Party or guild.</param>
    /// <returns>The outcome.</returns>
    public S9MatchingResult Cancel(Player player, S9MatchingKind kind)
    {
        lock (this._lock)
        {
            var listing = this._listings.FirstOrDefault(l => l.Kind == kind && l.Applicants.Contains(player));
            if (listing is null)
            {
                return S9MatchingResult.Fail(S9MatchingError.NotFound);
            }

            listing.Applicants.Remove(player);
            return S9MatchingResult.Ok;
        }
    }

    /// <summary>Refuses an applicant of the player's listing; the applicant is told.</summary>
    /// <param name="player">The leader.</param>
    /// <param name="kind">Party or guild.</param>
    /// <param name="applicantName">The applicant's character name.</param>
    /// <returns>The outcome.</returns>
    public S9MatchingResult Reject(Player player, S9MatchingKind kind, string? applicantName)
    {
        lock (this._lock)
        {
            if (this.ListingOfLocked(player, kind) is not { } listing
                || listing.Applicants.FirstOrDefault(a => string.Equals(a.Name, applicantName, StringComparison.Ordinal)) is not { } applicant)
            {
                return S9MatchingResult.Fail(S9MatchingError.NotFound);
            }

            listing.Applicants.Remove(applicant);
            return new(S9MatchingError.None, [(applicant, "rejected", player.Name)]);
        }
    }

    /// <summary>
    /// Takes an applicant into the leader's party (made when there is none yet) or guild, with the same checks as a
    /// party or guild request. The applicant is told; a full party's listing goes.
    /// </summary>
    /// <param name="player">The leader.</param>
    /// <param name="kind">Party or guild.</param>
    /// <param name="applicantName">The applicant's character name.</param>
    /// <returns>The outcome.</returns>
    public async ValueTask<S9MatchingResult> AcceptAsync(Player player, S9MatchingKind kind, string? applicantName)
    {
        S9MatchingListing? listing;
        Player? applicant;
        lock (this._lock)
        {
            listing = this.ListingOfLocked(player, kind);
            applicant = listing?.Applicants.FirstOrDefault(a => string.Equals(a.Name, applicantName, StringComparison.Ordinal));
        }

        if (listing is null || applicant is null)
        {
            return S9MatchingResult.Fail(S9MatchingError.NotFound);
        }

        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld || applicant.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return S9MatchingResult.Fail(S9MatchingError.Busy);
        }

        var error = kind == S9MatchingKind.Party
            ? await AddToPartyAsync(player, applicant).ConfigureAwait(false)
            : await AddToGuildAsync(player, applicant).ConfigureAwait(false);
        if (error != S9MatchingError.None)
        {
            return S9MatchingResult.Fail(error);
        }

        var notices = new List<(Player, string, string)> { (applicant, "accepted", player.Name) };
        lock (this._lock)
        {
            listing.Applicants.Remove(applicant);
            foreach (var other in this._listings.Where(l => l.Kind == kind))
            {
                other.Applicants.Remove(applicant);
            }

            if (kind == S9MatchingKind.Party && player.Party is { } party && party.PartyList.Count >= party.MaxPartySize)
            {
                this._listings.Remove(listing);
                notices.AddRange(listing.Applicants.Select(a => (a, "removed", player.Name)));
            }
        }

        return new(S9MatchingError.None, notices);
    }

    /// <summary>Removes everything of a player who leaves the world; the players concerned are told.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The players to tell.</returns>
    public IReadOnlyList<(Player To, string Event, string Name)> Leave(Player player)
    {
        lock (this._lock)
        {
            var notices = new List<(Player, string, string)>();
            foreach (var listing in this._listings.Where(l => ReferenceEquals(l.Leader, player)).ToList())
            {
                this._listings.Remove(listing);
                notices.AddRange(listing.Applicants.Where(a => !ReferenceEquals(a, player)).Select(a => (a, "removed", player.Name)));
            }

            foreach (var listing in this._listings)
            {
                listing.Applicants.Remove(player);
            }

            return notices;
        }
    }

    /// <summary>Cleans a text: no control characters, trimmed, cut to a length.</summary>
    /// <param name="text">The text.</param>
    /// <param name="length">The longest length.</param>
    /// <returns>The clean text.</returns>
    internal static string Clean(string? text, int length)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var clean = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > length ? clean[..length].TrimEnd() : clean;
    }

    /// <summary>Starts a post or join of the player unless the last one was less than <see cref="Cooldown"/> ago.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> when the player may act now.</returns>
    internal static bool TryAct(Player player)
    {
        var now = UtcNow();
        var last = LastAction.GetValue(player, _ => new StrongBox<DateTime>(DateTime.MinValue));
        lock (last)
        {
            if (now - last.Value < Cooldown)
            {
                return false;
            }

            last.Value = now;
            return true;
        }
    }

    private static async ValueTask<S9MatchingError> AddToPartyAsync(Player leader, Player applicant)
    {
        if (applicant.Party is not null)
        {
            return S9MatchingError.AlreadyMember;
        }

        if (leader.Party is { } existing && !Equals(existing.PartyMaster, leader))
        {
            return S9MatchingError.NotLeader;
        }

        if (leader.CurrentMiniGame?.Definition.AllowParty is false || applicant.CurrentMiniGame?.Definition.AllowParty is false)
        {
            return S9MatchingError.Busy;
        }

        if (await PartyRequestAction.IsPartyDeniedAsync(leader, applicant).ConfigureAwait(false))
        {
            return S9MatchingError.Denied;
        }

        if (leader.Party is { } party)
        {
            return await party.AddAsync(applicant).ConfigureAwait(false) ? S9MatchingError.None : S9MatchingError.Full;
        }

        var created = leader.GameContext.PartyManager.CreateParty();
        await created.AddAsync(leader).ConfigureAwait(false);
        await created.AddAsync(applicant).ConfigureAwait(false);
        return S9MatchingError.None;
    }

    private static async ValueTask<S9MatchingError> AddToGuildAsync(Player master, Player applicant)
    {
        if (applicant.GuildStatus is not null)
        {
            return S9MatchingError.AlreadyMember;
        }

        if (applicant.Level < MinimumGuildLevel)
        {
            return S9MatchingError.GuildLevel;
        }

        if (master.GuildStatus?.Position != GuildPosition.GuildMaster || applicant.SelectedCharacter is null)
        {
            return S9MatchingError.NotLeader;
        }

        if ((master.GameContext as IGameServerContext)?.GuildServer is not { } guildServer)
        {
            return S9MatchingError.Busy;
        }

        if (await GuildRequestAction.IsGuildJoinDeniedAsync(applicant, master).ConfigureAwait(false))
        {
            return S9MatchingError.Denied;
        }

        var joined = await guildServer.CreateGuildMemberAsync(master.GuildStatus.GuildId, applicant.SelectedCharacter.Id, applicant.SelectedCharacter.Name, GuildPosition.NormalMember, ((IGameServerContext)master.GameContext).Id).ConfigureAwait(false);
        return joined ? S9MatchingError.None : S9MatchingError.Busy;
    }

    private S9MatchingListing? ListingOfLocked(Player player, S9MatchingKind kind)
        => this._listings.FirstOrDefault(l => l.Kind == kind && ReferenceEquals(l.Leader, player));
}
