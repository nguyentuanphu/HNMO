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
    /// Uses Hub Relay (Model A) whenever the Developer Hub URL is active, or falls back to Direct OIDC (Model B) if configured.
    /// </summary>
    Auto,

    /// <summary>
    /// Model A: Hub-brokered OIDC/PKCE relay with Ed25519 signed assertions.
    /// </summary>
    HubRelay,

    /// <summary>
    /// Model B: Per-host self-configured Google OAuth 2.0 OIDC with JWKS validation.
    /// </summary>
    Direct,

    /// <summary>
    /// Disables Google Sign-In on the AdminPanel (Password + TOTP only).
    /// </summary>
    Disabled,
}
