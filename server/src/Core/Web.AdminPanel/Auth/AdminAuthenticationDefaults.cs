// <copyright file="AdminAuthenticationDefaults.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>Cookie and authentication scheme constants for the Admin Panel (§2.4).</summary>
public static class AdminAuthenticationDefaults
{
    /// <summary>The Admin Panel cookie authentication scheme and cookie name.</summary>
    public const string AuthenticationScheme = "HNMO.AdminPanel.Auth";

    /// <summary>OAuth state correlation cookie name.</summary>
    public const string OAuthCookieName = "hnmo_admin_oauth";

    /// <summary>Pending external 2FA step-up cookie name.</summary>
    public const string ExternalTwoFactorCookieName = "hnmo_admin_ext_2fa";

    /// <summary>Data Protection purpose for stored TOTP secrets.</summary>
    public const string AdminUserSecretsPurpose = "HNMO.AdminPanel.AdminUserSecrets.v1";
}
