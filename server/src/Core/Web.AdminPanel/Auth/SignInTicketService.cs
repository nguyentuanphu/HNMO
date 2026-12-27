// <copyright file="SignInTicketService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;

/// <summary>Issues and redeems single-use Blazor sign-in tickets for <c>POST /auth/complete</c> (§2.6).</summary>
public sealed class SignInTicketService(TimeProvider? time = null)
{
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(2);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Ticket> _tickets = new(StringComparer.Ordinal);

    /// <summary>Issues a single-use sign-in ticket.</summary>
    /// <param name="claims">The principal claims.</param>
    /// <param name="isPersistent">Whether the cookie should persist.</param>
    /// <param name="trustToken">Optional trusted-browser token.</param>
    /// <returns>The opaque ticket token.</returns>
    public string Issue(IReadOnlyList<Claim> claims, bool isPersistent, string? trustToken = null)
    {
        var now = this._time.GetUtcNow();
        foreach (var key in this._tickets.Where(kvp => kvp.Value.ExpiresAt <= now).Select(kvp => kvp.Key).ToList())
        {
            this._tickets.TryRemove(key, out _);
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        this._tickets[token] = new Ticket(claims, isPersistent, now.Add(TicketLifetime), trustToken);
        return token;
    }

    /// <summary>Attempts to redeem <paramref name="token"/> once before expiration.</summary>
    /// <param name="token">The ticket token.</param>
    /// <param name="ticket">Outputs the redeemed ticket.</param>
    /// <returns><c>true</c> if valid and redeemed.</returns>
    public bool TryRedeem(string? token, out Ticket? ticket)
    {
        ticket = null;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        if (!this._tickets.TryRemove(token.Trim(), out var found))
        {
            return false;
        }

        if (found.ExpiresAt <= this._time.GetUtcNow())
        {
            return false;
        }

        ticket = found;
        return true;
    }

    /// <summary>Redeemed sign-in ticket payload.</summary>
    /// <param name="Claims">The principal claims.</param>
    /// <param name="IsPersistent">Whether the session is persistent.</param>
    /// <param name="ExpiresAt">Ticket expiration UTC timestamp.</param>
    /// <param name="TrustToken">Optional trusted-browser token.</param>
    public sealed record Ticket(
        IReadOnlyList<Claim> Claims,
        bool IsPersistent,
        DateTimeOffset ExpiresAt,
        string? TrustToken);
}
