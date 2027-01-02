// <copyright file="IArenaShared.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Result of claiming a shared per-season login slot.</summary>
public enum SeasonLoginClaimResult
{
    /// <summary>The account was claimed for this season.</summary>
    Claimed,

    /// <summary>Another live season currently holds the account.</summary>
    HeldByOtherSeason,

    /// <summary>The shared database could not be reached or read.</summary>
    Unavailable,
}

/// <summary>
/// What the HNMO Arena shares with the players' home servers, in the shared (Season 6.3) database: each account's arena
/// points (earned in the Arena, spent in the Arena points shop at home) and ranked rating (for the arena titles).
/// </summary>
public interface IArenaShared
{
    /// <summary>Adds points to an account, within a daily cap (Sydney day).</summary>
    /// <param name="login">The login name.</param>
    /// <param name="points">The points to add.</param>
    /// <param name="dailyCap">The most an account earns a day (0: no cap).</param>
    /// <param name="dayKey">The day, e.g. "2026-11-20".</param>
    /// <returns>The points actually added.</returns>
    int AddPoints(string login, int points, int dailyCap, string dayKey);

    /// <summary>Takes points from an account when it has enough.</summary>
    /// <param name="login">The login name.</param>
    /// <param name="points">The points to take.</param>
    /// <returns><c>true</c>, if they were taken.</returns>
    bool TrySpendPoints(string login, int points);

    /// <summary>Gives points back (a purchase that couldn't be delivered).</summary>
    /// <param name="login">The login name.</param>
    /// <param name="points">The points.</param>
    void RefundPoints(string login, int points);

    /// <summary>
    /// Atomically takes <paramref name="points"/> from <paramref name="login"/> and records an open purchase
    /// (<paramref name="reference"/>) so a crash before the character DB saves can either complete or refund it once.
    /// </summary>
    /// <param name="reference">The unique purchase reference.</param>
    /// <param name="login">The login name.</param>
    /// <param name="characterId">The buying character's id.</param>
    /// <param name="points">The points to take.</param>
    /// <returns><c>true</c>, if the points were taken and the open purchase was recorded.</returns>
    bool TryBeginPurchase(string reference, string login, Guid characterId, int points) => this.TrySpendPoints(login, points);

    /// <summary>Marks an open Arena shop purchase as completed (the item and proof were saved in the character DB).</summary>
    /// <param name="reference">The unique purchase reference.</param>
    void CompletePurchase(string reference)
    {
    }

    /// <summary>
    /// Atomically closes an open Arena shop purchase and refunds <paramref name="points"/> to <paramref name="login"/>.
    /// Calling it twice for the same <paramref name="reference"/> refunds only once.
    /// </summary>
    /// <param name="reference">The unique purchase reference.</param>
    /// <param name="login">The login name.</param>
    /// <param name="points">The points to refund.</param>
    void CancelPurchase(string reference, string login, int points) => this.RefundPoints(login, points);

    /// <summary>Gets the open Arena shop purchases recorded for <paramref name="login"/> and <paramref name="characterId"/>.</summary>
    /// <param name="login">The login name.</param>
    /// <param name="characterId">The character id.</param>
    /// <returns>The open purchases ordered oldest first.</returns>
    IReadOnlyList<ArenaPendingPurchase> PendingPurchases(string login, Guid characterId) => [];

    /// <summary>Gets an account's points.</summary>
    /// <param name="login">The login name.</param>
    /// <returns>The points.</returns>
    int GetPoints(string login);

    /// <summary>Records an account's ranked rating.</summary>
    /// <param name="login">The login name.</param>
    /// <param name="rating">The rating.</param>
    void SetRating(string login, int rating);

    /// <summary>Gets an account's ranked rating (from a copy refreshed every minute), or <c>null</c> without one.</summary>
    /// <param name="login">The login name.</param>
    /// <returns>The rating.</returns>
    int? GetRating(string login);

    /// <summary>
    /// Gets the guild an account's characters belong to on Season 6.3 (the guild war in the Arena fights for it): the one
    /// where the account holds the highest rank, or <c>null</c> without a guild.
    /// </summary>
    /// <param name="login">The login name.</param>
    /// <returns>The guild's id and name.</returns>
    (Guid Id, string Name)? GuildOf(string login) => null;

    /// <summary>Publishes one Season 6.3 account's guild membership to the shared lookup table (or removes it when <paramref name="guildId"/> is <c>null</c>).</summary>
    /// <param name="login">The login name.</param>
    /// <param name="guildId">The guild id, or <c>null</c> if the account has no guild.</param>
    /// <param name="guildName">The guild name.</param>
    void PublishGuildMember(string login, Guid? guildId, string? guildName)
    {
    }

    /// <summary>Replaces the shared guild membership snapshot published by Season 6.3.</summary>
    /// <param name="members">The current <c>(Login, GuildId, GuildName)</c> entries.</param>
    void ReplaceGuildMembers(IReadOnlyList<(string Login, Guid GuildId, string GuildName)> members)
    {
    }

    /// <summary>Publishes one of the Arena's scheduled battles, so that the home servers can show and announce it.</summary>
    /// <param name="kind">The battle ("royale" or "guildwar").</param>
    /// <param name="days">The days (empty: every day).</param>
    /// <param name="times">The Sydney times.</param>
    /// <param name="nextStartUtc">The next start, if one is planned.</param>
    void PublishSchedule(string kind, string days, string times, DateTime? nextStartUtc)
    {
    }

    /// <summary>Gets the Arena's scheduled battles as last published (only those published in the last ten minutes: the Arena runs).</summary>
    /// <returns>The battles.</returns>
    IReadOnlyList<ArenaScheduleEntry> Schedules() => [];

    /// <summary>Owes guild experience to a Season 6.3 guild (the guild war); kept once per reference.</summary>
    /// <param name="reference">The reference (paid once).</param>
    /// <param name="guildId">The guild.</param>
    /// <param name="guildName">The guild's name.</param>
    /// <param name="xp">The experience.</param>
    /// <param name="reason">Why (shown in the logs).</param>
    void OweGuildXp(string reference, Guid guildId, string guildName, int xp, string reason)
    {
    }

    /// <summary>Takes the guild experience owed and not taken yet (each row is taken once, by one program).</summary>
    /// <param name="max">The most rows to take.</param>
    /// <returns>The rows taken.</returns>
    IReadOnlyList<(string Reference, Guid GuildId, string GuildName, int Xp, string Reason)> ClaimGuildXp(int max) => [];

    /// <summary>Publishes who plays on one game server of this program (the rows of that server not in the list are removed).</summary>
    /// <param name="season">This program ("s6", "s9" or "arena").</param>
    /// <param name="serverId">The game server.</param>
    /// <param name="online">The accounts' login names and their characters.</param>
    void PublishOnline(string season, int serverId, IReadOnlyList<(string Login, string Character)> online)
    {
    }

    /// <summary>
    /// Publishes the accounts which hold a place of the licence's player limit in this program (owner, 2026-11-21: one
    /// limit for the whole folder, whatever the season); the rows of this program not in the list are removed.
    /// </summary>
    /// <param name="season">This program ("s6", "s9" or "arena").</param>
    /// <param name="logins">The accounts' login names.</param>
    void PublishLicensed(string season, IReadOnlyCollection<string> logins)
    {
    }

    /// <summary>Gets the accounts holding a place of the player limit in the other programs (published in the last two minutes).</summary>
    /// <param name="season">This program.</param>
    /// <returns>The login names.</returns>
    IReadOnlyList<string> LicensedElsewhere(string season) => [];

    /// <summary>Gets who plays in the other programs (published in the last two minutes).</summary>
    /// <param name="season">This program.</param>
    /// <returns>The accounts playing elsewhere.</returns>
    IReadOnlyList<OnlinePresence> OnlineElsewhere(string season) => [];

    /// <summary>Leaves a whisper for a character playing in another program.</summary>
    /// <param name="from">The sender's character.</param>
    /// <param name="fromSeason">The sender's program.</param>
    /// <param name="toSeason">The receiver's program.</param>
    /// <param name="toCharacter">The receiver's character.</param>
    /// <param name="text">The text.</param>
    void SendCrossWhisper(string from, string fromSeason, string toSeason, string toCharacter, string text)
    {
    }

    /// <summary>Takes the whispers waiting for this program (each once; older than five minutes are dropped).</summary>
    /// <param name="season">This program.</param>
    /// <returns>The whispers.</returns>
    IReadOnlyList<CrossWhisper> TakeCrossWhispers(string season) => [];

    /// <summary>
    /// Atomically checks that no other live season holds <paramref name="login"/> and claims the row for
    /// <paramref name="season"/>.
    /// </summary>
    /// <param name="login">The account login name.</param>
    /// <param name="season">This program ("s6", "s9", "arena", "classic").</param>
    /// <param name="holder">Unique token identifying the running program.</param>
    /// <param name="ttl">How long the claim stays valid without a heartbeat.</param>
    /// <returns>Whether the claim succeeded, was refused by another season, or could not be checked.</returns>
    SeasonLoginClaimResult TryClaimSeasonLogin(string login, string season, string holder, TimeSpan ttl) => SeasonLoginClaimResult.Claimed;

    /// <summary>Records that <paramref name="login"/> is signed in to <paramref name="season"/> (when multi-season sign-in is allowed).</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="season">This program ("s6", "s9", "arena", "classic").</param>
    /// <param name="holder">Unique token identifying the running program.</param>
    /// <param name="ttl">How long the record stays valid without a heartbeat.</param>
    void RecordSeasonLogin(string login, string season, string holder, TimeSpan ttl)
    {
    }

    /// <summary>Releases a shared season login claim owned by <paramref name="season"/> and <paramref name="holder"/>.</summary>
    /// <param name="login">The account login name.</param>
    /// <param name="season">This program ("s6", "s9", "arena", "classic").</param>
    /// <param name="holder">Unique token identifying the running program.</param>
    void ReleaseSeasonLogin(string login, string season, string holder)
    {
    }

    /// <summary>
    /// Renews only the currently signed-in <paramref name="logins"/> for <paramref name="season"/> and
    /// <paramref name="holder"/>, and removes any stale rows for that holder not in <paramref name="logins"/>.
    /// </summary>
    /// <param name="season">This program ("s6", "s9", "arena", "classic").</param>
    /// <param name="holder">Unique token identifying the running program.</param>
    /// <param name="logins">The accounts currently signed in to this program.</param>
    /// <param name="ttl">The renewed lifetime from database <c>now()</c>.</param>
    void RenewSeasonLogins(string season, string holder, IReadOnlyCollection<string> logins, TimeSpan ttl)
    {
    }
}
