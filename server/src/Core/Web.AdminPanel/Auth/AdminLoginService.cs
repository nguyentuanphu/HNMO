// <copyright file="AdminLoginService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Security.Claims;
using HNMO.Persistence.AdminAuth;

/// <summary>Builds authentication claims and issues single-use sign-in tickets (§2.4, §2.6).</summary>
public sealed class AdminLoginService(SignInTicketService tickets)
{
    /// <summary>Claim type storing the user's security stamp.</summary>
    public const string SecurityStampClaimType = "hnmo:security-stamp";

    /// <summary>Claim type storing authentication methods (<c>pwd</c>, <c>mfa</c>, <c>google</c>).</summary>
    public const string AmrClaimType = "amr";

    /// <summary>Gets or sets the login name awaiting two-factor verification.</summary>
    public string? PendingTwoFactorLoginName { get; set; }

    /// <summary>Creates the claim set for <paramref name="user"/> with the given authentication methods.</summary>
    /// <param name="user">The authenticated admin user.</param>
    /// <param name="amrValues">The <c>amr</c> claim values.</param>
    /// <returns>The claims list.</returns>
    public static IReadOnlyList<Claim> CreateClaims(AdminUser user, params string[] amrValues)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.LoginName),
            new(SecurityStampClaimType, user.SecurityStamp),
        };

        foreach (var role in AdminRoles.GetEffectiveRoles(user.Role))
        {
            claims.Add(new(ClaimTypes.Role, role));
        }

        foreach (var amr in amrValues.Distinct(StringComparer.Ordinal))
        {
            claims.Add(new(AmrClaimType, amr));
        }

        return claims;
    }

    /// <summary>Issues a single-use session ticket for <paramref name="claims"/>.</summary>
    /// <param name="claims">The principal claims.</param>
    /// <param name="isPersistent">Whether the session persists.</param>
    /// <param name="trustToken">Optional trusted-browser token.</param>
    /// <returns>The opaque ticket token.</returns>
    public string IssueSessionTicket(IReadOnlyList<Claim> claims, bool isPersistent, string? trustToken = null)
        => tickets.Issue(claims, isPersistent, trustToken);
}
