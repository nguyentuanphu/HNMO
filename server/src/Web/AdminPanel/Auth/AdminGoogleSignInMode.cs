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
    /// Default mode: disables Google Sign-In on the AdminPanel (Password + TOTP only).
    /// </summary>
    Disabled = 0,

    /// <summary>
    /// Model B: Per-host self-configured Google OAuth 2.0 OIDC with JWKS validation (explicit opt-in).
    /// </summary>
    Direct = 1,
}
