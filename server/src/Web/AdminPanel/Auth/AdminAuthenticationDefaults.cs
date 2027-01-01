// <copyright file="AdminAuthenticationDefaults.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>
/// Constants of the admin panel authentication.
/// </summary>
public static class AdminAuthenticationDefaults
{
    /// <summary>
    /// Gets the name of the authentication cookie.
    /// </summary>
    public static string CookieName => "HNMO.AdminPanel.Auth";

    /// <summary>
    /// Gets the path of the login page.
    /// </summary>
    public static string LoginPath => "/login";

    /// <summary>
    /// Gets the path of the page which shows that the user is missing a permission.
    /// </summary>
    public static string AccessDeniedPath => "/access-denied";

    /// <summary>
    /// Gets the path of the page at which a user manages its own second factor.
    /// </summary>
    public static string SecurityPath => "/account/security";

    /// <summary>
    /// Gets the endpoint which turns a one time sign in ticket into an authentication cookie.
    /// </summary>
    public static string SignInEndpointPath => "/auth/complete";

    /// <summary>
    /// Gets the endpoint which initiates Google OAuth sign-in or linking.
    /// </summary>
    public static string GoogleStartEndpointPath => "/auth/google/start";

    /// <summary>
    /// Gets the loopback host-setup endpoint which initiates Hub-relay Google sign-up for the first host account.
    /// </summary>
    public static string GoogleFirstHostStartEndpointPath => "/auth/google/first-host/start";

    /// <summary>
    /// Gets the endpoint which completes the Google OAuth / Hub relay callback.
    /// </summary>
    public static string GoogleCallbackEndpointPath => "/auth/google/callback";

    /// <summary>
    /// Gets the endpoint which removes the authentication cookie.
    /// </summary>
    public static string SignOutEndpointPath => "/auth/logout";

    /// <summary>
    /// Gets the cookie name holding the encrypted OAuth correlation payload.
    /// </summary>
    public static string OAuthStateCookieName => "hnmo_admin_oauth";

    /// <summary>
    /// Gets the cookie name holding a pending external 2FA step-up token.
    /// </summary>
    public static string PendingExternalTwoFactorCookieName => "hnmo_admin_ext_2fa";

    /// <summary>
    /// Gets the cookie name holding a short-lived, single-use, browser-bound pending Google link proof.
    /// </summary>
    public static string PendingGoogleLinkCookieName => "hnmo_admin_google_link";

    /// <summary>
    /// Gets the endpoint which answers the authentication requests of a reverse proxy.
    /// </summary>
    /// <seealso cref="ReverseProxyAuthenticationService"/>
    public static string ReverseProxyAuthenticationEndpointPath => "/auth/proxy";

    /// <summary>
    /// Gets the path of the javascript module which talks to the sign in and sign out endpoints.
    /// </summary>
    public static string AuthScriptPath => "./_content/HNMO.Web.AdminPanel/js/auth.js";

    /// <summary>
    /// Gets the claim type which holds the security stamp of the user, so sessions can be invalidated.
    /// </summary>
    public static string SecurityStampClaimType => "hnmo:security-stamp";

    /// <summary>
    /// Gets the claim type which describes how the user authenticated itself.
    /// </summary>
    public static string AuthenticationMethodClaimType => "amr";

    /// <summary>
    /// Gets the value of the <see cref="AuthenticationMethodClaimType"/> when a second factor was used.
    /// </summary>
    public static string MultiFactorAuthenticationMethod => "mfa";

    /// <summary>
    /// Gets the value of the <see cref="AuthenticationMethodClaimType"/> when only a password was used.
    /// </summary>
    public static string PasswordAuthenticationMethod => "pwd";

    /// <summary>
    /// Gets the value of the <see cref="AuthenticationMethodClaimType"/> when Google OAuth was used.
    /// </summary>
    public static string GoogleAuthenticationMethod => "google";

    /// <summary>
    /// Gets the claim type recording the UTC Unix-seconds timestamp when the user last proved their password in this session.
    /// </summary>
    public static string PasswordVerifiedAtClaimType => "hnmo:pw-verified-utc";
}
