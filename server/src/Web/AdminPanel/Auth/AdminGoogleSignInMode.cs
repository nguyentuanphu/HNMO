// <copyright file="AdminGoogleSignInMode.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>
/// Controls how Google Sign-In operates for the AdminPanel.
/// </summary>
public enum AdminGoogleSignInMode
{
    /// <summary>
    /// Default mode: uses <see cref="HubRelay"/> when HNMO Hub is configured, falls back to <see cref="Direct"/>
    /// when Direct credentials are configured and Hub is disabled, or disables Google Sign-In otherwise.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Model A: OIDC relay through the configured HNMO Hub (<c>/api/admin-auth/*</c>), issuing signed admin
    /// assertions and Hub host-link receipts without requiring per-host Google Cloud credentials.
    /// </summary>
    HubRelay = 1,

    /// <summary>
    /// Model B: Per-host self-configured Google OAuth 2.0 OIDC with JWKS validation (explicit opt-in / advanced).
    /// </summary>
    Direct = 2,

    /// <summary>
    /// Disables Google Sign-In completely on the AdminPanel (Password + TOTP only).
    /// </summary>
    Disabled = 3,
}
