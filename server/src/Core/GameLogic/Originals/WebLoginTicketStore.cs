// <copyright file="WebLoginTicketStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

/// <summary>Stands in for the original store of the tickets with which the website and the launcher log players in. Each ticket counts once.</summary>
/// <remarks>Missing: tickets which several servers share. Only a hash of a ticket is kept.</remarks>
public sealed class WebLoginTicketStore
{
    /// <summary>How long a ticket is valid, at most.</summary>
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromSeconds(60);

    private const int SweepAbove = 10000;

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;

    /// <summary>Initializes a new instance of the <see cref="WebLoginTicketStore"/> class.</summary>
    public WebLoginTicketStore()
        : this(TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="WebLoginTicketStore"/> class.</summary>
    /// <param name="time">Gives the time.</param>
    public WebLoginTicketStore(TimeProvider time) => this._time = time;

    /// <summary>Gets the store of this process.</summary>
    public static WebLoginTicketStore Shared { get; } = new();

    /// <summary>Makes a ticket for this server.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns>The ticket and when it ends.</returns>
    public (string Ticket, DateTimeOffset ExpiresAtUtc) Issue(string loginName) => this.Add(loginName, null, null, TicketLifetime);

    /// <summary>Makes a ticket which counts on one server only.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="serverId">The server.</param>
    /// <param name="season">The season.</param>
    /// <param name="lifetime">How long it's valid: from 1 to 60 seconds.</param>
    /// <returns>The ticket and when it ends.</returns>
    public (string Ticket, DateTimeOffset ExpiresAtUtc) IssueScoped(string loginName, string serverId, string season, TimeSpan? lifetime = null)
        => this.Add(loginName, serverId, season, TimeSpan.FromSeconds(Math.Clamp((lifetime ?? TicketLifetime).TotalSeconds, 1, TicketLifetime.TotalSeconds)));

    /// <summary>Uses a ticket for this server.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="ticket">The ticket.</param>
    /// <returns><c>true</c>, if it's valid. Unconfirmed: a ticket for one server isn't, and it's used up too.</returns>
    public bool TryRedeem(string loginName, string ticket)
        => this.TryTake(ticket) is { ServerId: null } entry && string.Equals(entry.LoginName, loginName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Uses a ticket for one server.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="ticket">The ticket.</param>
    /// <param name="serverId">The server where it's used.</param>
    /// <param name="season">The season of the server.</param>
    /// <returns>The result. The ticket is used up, even if it was for another server.</returns>
    public ScopedTicketRedeemResult TryRedeemScoped(string? loginName, string? ticket, string? serverId, string? season)
    {
        if (string.IsNullOrWhiteSpace(ticket))
        {
            return new(null, "TicketEmpty");
        }

        if (this.TryTake(ticket) is not { } entry || !string.Equals(entry.LoginName, loginName, StringComparison.OrdinalIgnoreCase))
        {
            return new(null, "TicketInvalidOrExpired");
        }

        return string.Equals(entry.ServerId, serverId, StringComparison.OrdinalIgnoreCase) && string.Equals(entry.Season, season, StringComparison.OrdinalIgnoreCase)
            ? new(entry.LoginName, null)
            : new(null, "ServerNotAllowed");
    }

    private static string GetKey(string ticket) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ticket)));

    private (string Ticket, DateTimeOffset ExpiresAtUtc) Add(string loginName, string? serverId, string? season, TimeSpan lifetime)
    {
        var now = this._time.GetUtcNow();
        if (this._entries.Count > SweepAbove)
        {
            foreach (var old in this._entries.Where(x => x.Value.End <= now).ToList())
            {
                this._entries.TryRemove(old);
            }
        }

        var ticket = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        this._entries[GetKey(ticket)] = new(loginName, serverId, season, now + lifetime);
        return (ticket, now + lifetime);
    }

    private Entry? TryTake(string? ticket)
        => !string.IsNullOrWhiteSpace(ticket) && this._entries.TryRemove(GetKey(ticket), out var entry) && entry.End > this._time.GetUtcNow() ? entry : null;

    private sealed record Entry(string LoginName, string? ServerId, string? Season, DateTimeOffset End);
}
