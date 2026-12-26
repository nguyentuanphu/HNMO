// <copyright file="TrustedBrowserService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Security.Cryptography;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;

/// <summary>
/// Trusted browsers of the admin panel (owner, 2026-11-21): after the 6-digit code was right once, the browser is trusted
/// for <see cref="TrustDays"/> days and the code isn't asked there again; the password always is. The trust is a protected
/// cookie bound to the user and its security stamp, so changing the password, resetting the authenticator or "forget
/// trusted browsers" (which renews the stamp) ends it everywhere.
/// </summary>
public class TrustedBrowserService
{
    /// <summary>The cookie's name.</summary>
    public const string CookieName = "hnmo_admin_trusted";

    /// <summary>The days a browser stays trusted.</summary>
    public const int TrustDays = 30;

    /// <summary>Maximum accepted protected cookie string length.</summary>
    internal const int MaxCookieValueLength = 4096;

    /// <summary>Data protection purpose shared with <see cref="AdminGoogleAuthStateStore"/> for format checks.</summary>
    internal const string ProtectorPurpose = "HNMO.AdminPanel.TrustedBrowser";

    private readonly ITimeLimitedDataProtector _protector;

    /// <summary>Initializes a new instance of the <see cref="TrustedBrowserService"/> class.</summary>
    /// <param name="dataProtectionProvider">The data protection provider (its keys are shared by every HNMO program).</param>
    public TrustedBrowserService(IDataProtectionProvider dataProtectionProvider)
    {
        this._protector = dataProtectionProvider.CreateProtector(ProtectorPurpose).ToTimeLimitedDataProtector();
    }

    /// <summary>Sets the trust cookie on a response.</summary>
    /// <param name="context">The request.</param>
    /// <param name="value">The value from <see cref="Issue"/>.</param>
    public static void SetCookie(HttpContext context, string value)
        => SetCookie(context, value, trustedProxyEntries: null);

    /// <summary>Sets the trust cookie on a response using the provided or configured trusted proxy allowlist.</summary>
    /// <param name="context">The request.</param>
    /// <param name="value">The value from <see cref="Issue"/>.</param>
    /// <param name="trustedProxyEntries">Optional trusted private-link proxy IP/CIDR entries.</param>
    public static void SetCookie(HttpContext context, string value, IEnumerable<string>? trustedProxyEntries)
    {
        ArgumentNullException.ThrowIfNull(context);
        var pathBase = AdminRequestOrigin.EffectivePathBase(context);
        var trustedProxies = trustedProxyEntries ?? AdminPanelEdgeProtection.ResolveTrustedControlProxies(context.RequestServices);
        context.Response.Cookies.Append(CookieName, value, new CookieOptions
        {
            HttpOnly = true,
            Secure = AdminRequestOrigin.IsEffectiveHttps(context, trustedProxies),
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            Path = string.IsNullOrEmpty(pathBase) ? "/" : pathBase,
            Expires = DateTimeOffset.UtcNow.AddDays(TrustDays),
        });
    }

    /// <summary>Makes the trust of a browser for a user.</summary>
    /// <param name="user">The user, who just gave the right code.</param>
    /// <returns>The cookie's value.</returns>
    public string Issue(AdminUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return this._protector.Protect($"{user.Id}|{user.SecurityStamp}", TimeSpan.FromDays(TrustDays));
    }

    /// <summary>Whether a browser's cookie trusts it for a user.</summary>
    /// <param name="value">The cookie's value, if any.</param>
    /// <param name="user">The user signing in.</param>
    /// <returns><c>true</c>, if the code needn't be asked.</returns>
    public bool Trusts(string? value, AdminUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrEmpty(value) || value.Length > MaxCookieValueLength)
        {
            return false;
        }

        try
        {
            return TryParsePayload(this._protector.Unprotect(value), out var userId, out var stamp)
                && userId == user.Id
                && string.Equals(stamp, user.SecurityStamp, StringComparison.Ordinal);
        }
        catch (CryptographicException)
        {
            // Changed, expired or made with keys this computer no longer has.
            return false;
        }
    }

    /// <summary>Parses a decrypted trusted-browser payload (<c>{Guid}|{SecurityStamp}</c>).</summary>
    /// <param name="payload">The unprotected payload string.</param>
    /// <param name="userId">Parsed non-empty user ID.</param>
    /// <param name="securityStamp">Parsed non-blank security stamp.</param>
    /// <returns><see langword="true"/> if the payload matches the expected format.</returns>
    internal static bool TryParsePayload(string? payload, out Guid userId, out string securityStamp)
    {
        userId = Guid.Empty;
        securityStamp = string.Empty;
        if (string.IsNullOrEmpty(payload))
        {
            return false;
        }

        var separator = payload.IndexOf('|', StringComparison.Ordinal);
        if (separator <= 0 || separator == payload.Length - 1)
        {
            return false;
        }

        var stamp = payload[(separator + 1)..];
        if (string.IsNullOrWhiteSpace(stamp) || stamp.Contains('|', StringComparison.Ordinal))
        {
            return false;
        }

        if (!Guid.TryParse(payload.AsSpan(0, separator), out userId) || userId == Guid.Empty)
        {
            userId = Guid.Empty;
            return false;
        }

        securityStamp = stamp;
        return true;
    }
}
