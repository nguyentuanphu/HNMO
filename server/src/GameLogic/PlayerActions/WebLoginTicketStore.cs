// <copyright file="WebLoginTicketStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.Integrity;

/// <summary>
/// Issues and redeems short-lived, single-use login tickets for browser sessions signed in on the website.
/// Tickets are kept only in memory as SHA-256 hashes and are never written to disk or logs.
/// </summary>
public sealed class WebLoginTicketStore
{
    /// <summary>
    /// How long a newly issued login ticket remains valid.
    /// </summary>
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromSeconds(60);

    private const int TicketRandomBytes = 24; // 192 bits (>= 128 bits)

    private readonly ConcurrentDictionary<string, TicketEntry> _tickets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ScopedTicketEntry> _scopedTickets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ScopedTicketEntry> _watchTickets = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebLoginTicketStore"/> class using <see cref="TimeProvider.System"/>.
    /// </summary>
    public WebLoginTicketStore()
        : this(TimeProvider.System)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="WebLoginTicketStore"/> class with a custom <see cref="TimeProvider"/>.
    /// </summary>
    /// <param name="time">The time provider.</param>
    public WebLoginTicketStore(TimeProvider time)
    {
        this._time = time;
    }

    /// <summary>
    /// Gets the shared in-memory ticket store used by the website API and game server login.
    /// </summary>
    public static WebLoginTicketStore Shared { get; } = new();

    /// <summary>
    /// Issues a new single-use login ticket bound to <paramref name="loginName"/>.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <returns>The raw URL-safe ticket string and its UTC expiry time.</returns>
    public (string Ticket, DateTimeOffset ExpiresAtUtc) Issue(string loginName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loginName);

        var now = this._time.GetUtcNow();
        this.PruneExpired(now);

        Span<byte> rawBytes = stackalloc byte[TicketRandomBytes];
        RandomNumberGenerator.Fill(rawBytes);
        var ticket = Convert.ToBase64String(rawBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(ticket));
        var key = Convert.ToHexString(hash);
        var expiresAt = now.Add(TicketLifetime);
        this._tickets[key] = new TicketEntry(hash, loginName.Trim(), expiresAt);
        return (ticket, expiresAt);
    }

    /// <summary>
    /// Attempts to redeem <paramref name="ticket"/> for <paramref name="loginName"/>.
    /// Each ticket can be redeemed at most once.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="ticket">The raw ticket string.</param>
    /// <returns><c>true</c> if the ticket existed, matched the account, and was not expired; otherwise <c>false</c>.</returns>
    public bool TryRedeem(string loginName, string ticket)
    {
        if (string.IsNullOrWhiteSpace(loginName)
            || string.IsNullOrWhiteSpace(ticket)
            || HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(ticket, DeveloperHub.StateFile, out _))
        {
            return false;
        }

        var candidateHash = SHA256.HashData(Encoding.UTF8.GetBytes(ticket));
        var key = Convert.ToHexString(candidateHash);
        if (!this._tickets.TryRemove(key, out var entry))
        {
            return this.TryRedeemScopedDirect(loginName, ticket);
        }

        if (entry.ExpiresAtUtc <= this._time.GetUtcNow())
        {
            return false;
        }

        if (!CryptographicOperations.FixedTimeEquals(entry.Hash, candidateHash))
        {
            return false;
        }

        return string.Equals(entry.LoginName, loginName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Issues a ticket as <see cref="Issue"/> does, and also puts its hash in the shared store, so a Season 9 server
    /// program can redeem it too.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="shared">The shared store, or <c>null</c> for this program only.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The raw URL-safe ticket string and its UTC expiry time.</returns>
    public async ValueTask<(string Ticket, DateTimeOffset ExpiresAtUtc)> IssueAsync(string loginName, Persistence.ISharedLoginTicketStore? shared, CancellationToken cancellationToken = default)
    {
        var issued = this.Issue(loginName);
        if (shared is not null)
        {
            await shared.AddAsync(HashOf(issued.Ticket), loginName.Trim(), issued.ExpiresAtUtc, cancellationToken).ConfigureAwait(false);
        }

        return issued;
    }

    /// <summary>
    /// Redeems a ticket as <see cref="TryRedeem"/> does. With a shared store, the shared store decides (it's the one
    /// both seasons' programs take tickets from), and this program's copy is dropped, so a ticket works once in all.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="ticket">The raw ticket string.</param>
    /// <param name="shared">The shared store, or <c>null</c> for this program only.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if the ticket existed, matched the account and was not expired.</returns>
    public async ValueTask<bool> TryRedeemAsync(string loginName, string ticket, Persistence.ISharedLoginTicketStore? shared, CancellationToken cancellationToken = default)
    {
        if (shared is null)
        {
            return this.TryRedeem(loginName, ticket);
        }

        if (string.IsNullOrWhiteSpace(loginName)
            || string.IsNullOrWhiteSpace(ticket)
            || HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(ticket, DeveloperHub.StateFile, out _))
        {
            return false;
        }

        var key = HashOf(ticket);
        this._tickets.TryRemove(key, out _);
        var entry = await shared.TakeAsync(key, cancellationToken).ConfigureAwait(false);
        if (entry is { } found)
        {
            return found.ExpiresAtUtc > this._time.GetUtcNow()
                && string.Equals(found.LoginName, loginName.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        return this.TryRedeemScopedDirect(loginName, ticket);
    }

    /// <summary>
    /// Issues a single-use scoped ticket bound to <paramref name="loginName"/>, <paramref name="serverId"/>, and <paramref name="season"/>.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="serverId">The target host/server identifier.</param>
    /// <param name="season">The target season identifier (e.g. s6, s9).</param>
    /// <param name="lifetime">Optional ticket lifetime (30–60s; defaults to <see cref="TicketLifetime"/>).</param>
    /// <returns>The raw URL-safe ticket string and its UTC expiry time.</returns>
    public (string Ticket, DateTimeOffset ExpiresAtUtc) IssueScoped(string loginName, string serverId, string season, TimeSpan? lifetime = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loginName);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        ArgumentException.ThrowIfNullOrWhiteSpace(season);

        var now = this._time.GetUtcNow();
        this.PruneExpired(now);

        Span<byte> rawBytes = stackalloc byte[TicketRandomBytes];
        RandomNumberGenerator.Fill(rawBytes);
        var ticket = Convert.ToBase64String(rawBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(ticket));
        var key = Convert.ToHexString(hash);
        var ttl = lifetime ?? TicketLifetime;
        if (ttl < TimeSpan.FromSeconds(30))
        {
            ttl = TimeSpan.FromSeconds(30);
        }
        else if (ttl > TicketLifetime)
        {
            ttl = TicketLifetime;
        }

        var expiresAt = now.Add(ttl);
        this._scopedTickets[key] = new ScopedTicketEntry(hash, loginName.Trim(), serverId.Trim(), season.Trim(), expiresAt);
        return (ticket, expiresAt);
    }

    /// <summary>
    /// Issues a single-use scoped ticket and also registers its hash in <paramref name="shared"/> so a separate
    /// Season 9 game server process can redeem it directly via <see cref="TryRedeemAsync"/>.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="serverId">The target host/server identifier.</param>
    /// <param name="season">The target season identifier.</param>
    /// <param name="shared">Optional shared login ticket store.</param>
    /// <param name="lifetime">Optional ticket lifetime (30–60s).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The raw URL-safe ticket string and its UTC expiry time.</returns>
    public async ValueTask<(string Ticket, DateTimeOffset ExpiresAtUtc)> IssueScopedAsync(
        string loginName,
        string serverId,
        string season,
        Persistence.ISharedLoginTicketStore? shared,
        TimeSpan? lifetime = null,
        CancellationToken cancellationToken = default)
    {
        var issued = this.IssueScoped(loginName, serverId, season, lifetime);
        if (shared is not null)
        {
            await shared.AddAsync(HashOf(issued.Ticket), loginName.Trim(), issued.ExpiresAtUtc, cancellationToken).ConfigureAwait(false);
        }

        return issued;
    }

    private bool TryRedeemScopedDirect(string loginName, string ticket)
    {
        var candidateHash = SHA256.HashData(Encoding.UTF8.GetBytes(ticket));
        var key = Convert.ToHexString(candidateHash);
        if (!this._scopedTickets.TryGetValue(key, out var entry)
            || !CryptographicOperations.FixedTimeEquals(entry.Hash, candidateHash)
            || entry.ExpiresAtUtc <= this._time.GetUtcNow()
            || !string.Equals(entry.LoginName, loginName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return Interlocked.CompareExchange(ref entry.Used, 1, 0) == 0;
    }

    /// <summary>
    /// Issues a single-use watch-only ticket bound to <paramref name="loginName"/>, <paramref name="serverId"/>, and <paramref name="season"/>.
    /// Watch tickets live in a separate dictionary and are never added to <see cref="Persistence.ISharedLoginTicketStore"/>,
    /// so game sign-in (<c>LoginAction</c>) can never consume them.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="serverId">The target host/server identifier.</param>
    /// <param name="season">The target season identifier (e.g. s6, s9).</param>
    /// <param name="lifetime">Optional ticket lifetime (30–60s; defaults to <see cref="TicketLifetime"/>).</param>
    /// <returns>The raw URL-safe ticket string and its UTC expiry time.</returns>
    public (string Ticket, DateTimeOffset ExpiresAtUtc) IssueWatchTicket(string loginName, string serverId, string season, TimeSpan? lifetime = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loginName);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        ArgumentException.ThrowIfNullOrWhiteSpace(season);

        var now = this._time.GetUtcNow();
        this.PruneExpired(now);

        Span<byte> rawBytes = stackalloc byte[TicketRandomBytes];
        RandomNumberGenerator.Fill(rawBytes);
        var ticket = Convert.ToBase64String(rawBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(ticket));
        var key = Convert.ToHexString(hash);
        var ttl = lifetime ?? TicketLifetime;
        if (ttl < TimeSpan.FromSeconds(30))
        {
            ttl = TimeSpan.FromSeconds(30);
        }
        else if (ttl > TicketLifetime)
        {
            ttl = TicketLifetime;
        }

        var expiresAt = now.Add(ttl);
        this._watchTickets[key] = new ScopedTicketEntry(hash, loginName.Trim(), serverId.Trim(), season.Trim(), expiresAt);
        return (ticket, expiresAt);
    }

    /// <summary>
    /// Attempts to redeem a watch-only ticket, rejecting game sign-in tickets as well as expired, reused,
    /// wrong-account, wrong-server, or wrong-season attempts with EN/VI messages.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="ticket">The raw ticket string.</param>
    /// <param name="serverId">The server identifier.</param>
    /// <param name="season">The season identifier.</param>
    /// <returns>A <see cref="ScopedTicketRedeemResult"/> indicating success or the exact localized failure reason.</returns>
    public ScopedTicketRedeemResult TryRedeemWatchTicket(string? loginName, string? ticket, string? serverId, string? season) =>
        this.TryRedeemScopedEntry(this._watchTickets, loginName, ticket, serverId, season);

    /// <summary>
    /// Attempts to redeem a scoped desktop ticket, rejecting expired, reused, wrong-account, wrong-server, or wrong-season attempts with EN/VI messages.
    /// </summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="ticket">The raw ticket string.</param>
    /// <param name="serverId">The server identifier.</param>
    /// <param name="season">The season identifier.</param>
    /// <returns>A <see cref="ScopedTicketRedeemResult"/> indicating success or the exact localized failure reason.</returns>
    public ScopedTicketRedeemResult TryRedeemScoped(string? loginName, string? ticket, string? serverId, string? season) =>
        this.TryRedeemScopedEntry(this._scopedTickets, loginName, ticket, serverId, season);

    private ScopedTicketRedeemResult TryRedeemScopedEntry(
        ConcurrentDictionary<string, ScopedTicketEntry> targetStore,
        string? loginName,
        string? ticket,
        string? serverId,
        string? season)
    {
        if (string.IsNullOrWhiteSpace(ticket)
            || HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(ticket, DeveloperHub.StateFile, out _))
        {
            return ScopedTicketRedeemResult.Fail(
                "invalid_or_reused",
                "This sign-in link has already been used or is invalid. Please sign in again on the website.",
                "Liên kết đăng nhập này đã được sử dụng hoặc không hợp lệ. Vui lòng đăng nhập lại trên trang web.");
        }

        var candidateHash = SHA256.HashData(Encoding.UTF8.GetBytes(ticket));
        var key = Convert.ToHexString(candidateHash);
        if (!targetStore.TryGetValue(key, out var entry) || !CryptographicOperations.FixedTimeEquals(entry.Hash, candidateHash))
        {
            return ScopedTicketRedeemResult.Fail(
                "invalid_or_reused",
                "This sign-in link has already been used or is invalid. Please sign in again on the website.",
                "Liên kết đăng nhập này đã được sử dụng hoặc không hợp lệ. Vui lòng đăng nhập lại trên trang web.");
        }

        if (entry.ExpiresAtUtc <= this._time.GetUtcNow())
        {
            targetStore.TryRemove(key, out _);
            return ScopedTicketRedeemResult.Fail(
                "expired",
                "This sign-in link has expired. Please press Play on desktop again.",
                "Liên kết đăng nhập đã hết hạn. Vui lòng bấm Chơi trên máy tính lại.");
        }

        if (Volatile.Read(ref entry.Used) != 0)
        {
            return ScopedTicketRedeemResult.Fail(
                "invalid_or_reused",
                "This sign-in link has already been used or is invalid. Please sign in again on the website.",
                "Liên kết đăng nhập này đã được sử dụng hoặc không hợp lệ. Vui lòng đăng nhập lại trên trang web.");
        }

        if (string.IsNullOrWhiteSpace(loginName) || !string.Equals(entry.LoginName, loginName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return ScopedTicketRedeemResult.Fail(
                "wrong_account",
                "This sign-in link belongs to a different account.",
                "Liên kết đăng nhập này thuộc về tài khoản khác.");
        }

        if (string.IsNullOrWhiteSpace(serverId) || !string.Equals(entry.ServerId, serverId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return ScopedTicketRedeemResult.Fail(
                "wrong_server",
                "This sign-in link was issued for a different server.",
                "Liên kết đăng nhập này được cấp cho server khác.");
        }

        if (string.IsNullOrWhiteSpace(season) || !string.Equals(entry.Season, season.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return ScopedTicketRedeemResult.Fail(
                "wrong_season",
                "This sign-in link was issued for a different season.",
                "Liên kết đăng nhập này được cấp cho season khác.");
        }

        if (Interlocked.CompareExchange(ref entry.Used, 1, 0) != 0)
        {
            return ScopedTicketRedeemResult.Fail(
                "invalid_or_reused",
                "This sign-in link has already been used or is invalid. Please sign in again on the website.",
                "Liên kết đăng nhập này đã được sử dụng hoặc không hợp lệ. Vui lòng đăng nhập lại trên trang web.");
        }

        return ScopedTicketRedeemResult.Success;
    }

    private static string HashOf(string ticket) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ticket)));

    private void PruneExpired(DateTimeOffset now)
    {
        foreach (var pair in this._tickets)
        {
            if (pair.Value.ExpiresAtUtc <= now)
            {
                this._tickets.TryRemove(pair.Key, out _);
            }
        }

        foreach (var pair in this._scopedTickets)
        {
            if (pair.Value.ExpiresAtUtc <= now.AddMinutes(-2))
            {
                this._scopedTickets.TryRemove(pair.Key, out _);
            }
        }

        foreach (var pair in this._watchTickets)
        {
            if (pair.Value.ExpiresAtUtc <= now.AddMinutes(-2))
            {
                this._watchTickets.TryRemove(pair.Key, out _);
            }
        }
    }

    private sealed record TicketEntry(byte[] Hash, string LoginName, DateTimeOffset ExpiresAtUtc);

    private sealed class ScopedTicketEntry(byte[] hash, string loginName, string serverId, string season, DateTimeOffset expiresAtUtc)
    {
        public byte[] Hash { get; } = hash;

        public string LoginName { get; } = loginName;

        public string ServerId { get; } = serverId;

        public string Season { get; } = season;

        public DateTimeOffset ExpiresAtUtc { get; } = expiresAtUtc;

        public int Used;
    }
}

/// <summary>Result of redeeming a scoped desktop sign-in ticket.</summary>
/// <param name="Ok">Whether redemption succeeded.</param>
/// <param name="ErrorCode">Machine-readable failure code (<c>invalid_or_reused</c>, <c>expired</c>, <c>wrong_account</c>, <c>wrong_server</c>, <c>wrong_season</c>).</param>
/// <param name="MessageEn">English error message.</param>
/// <param name="MessageVi">Vietnamese error message.</param>
public sealed record ScopedTicketRedeemResult(bool Ok, string ErrorCode, string MessageEn, string MessageVi)
{
    /// <summary>Gets a successful redemption result.</summary>
    public static ScopedTicketRedeemResult Success { get; } = new(true, string.Empty, string.Empty, string.Empty);

    /// <summary>Creates a failed redemption result.</summary>
    /// <param name="errorCode">The error code.</param>
    /// <param name="messageEn">The English message.</param>
    /// <param name="messageVi">The Vietnamese message.</param>
    /// <returns>The failed result.</returns>
    public static ScopedTicketRedeemResult Fail(string errorCode, string messageEn, string messageVi) =>
        new(false, errorCode, messageEn, messageVi);
}
