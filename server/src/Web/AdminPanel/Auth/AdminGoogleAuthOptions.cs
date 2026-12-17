// <copyright file="AdminGoogleAuthOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>
/// Configuration options for AdminPanel Google Sign-In (<c>AdminPanel:Auth:Google</c>).
/// </summary>
public sealed class AdminGoogleAuthOptions
{
    /// <summary>Gets or sets the configured Google sign-in mode.</summary>
    public AdminGoogleSignInMode Mode { get; set; } = AdminGoogleSignInMode.Auto;

    /// <summary>Gets or sets the AdminPanel's own Google OAuth Web Client ID (Model B only; never shared with player website).</summary>
    public string? ClientId { get; set; }

    /// <summary>Gets or sets an explicit plaintext client secret (primarily for configuration/test binding).</summary>
    public string? ClientSecret { get; set; }

    /// <summary>Gets or sets a DataProtection-encrypted client secret.</summary>
    public string? ProtectedClientSecret { get; set; }

    /// <summary>Gets or sets an optional explicit public HTTPS origin allowed for OAuth callbacks.</summary>
    public string? AllowedPublicOrigin { get; set; }

    /// <summary>Gets or sets additional allowed public origins for OAuth callbacks behind reverse proxies.</summary>
    public List<string> AllowedOrigins { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether remote Google sign-in may succeed without local TOTP (<c>amr == "mfa"</c>).
    /// Default is <see langword="false"/>.
    /// </summary>
    public bool AllowGoogleWithoutLocalTotpFromAfar { get; set; }

    /// <summary>Gets or sets an optional Hub Ed25519 public key PEM override (tests).</summary>
    public string? HubEd25519PublicKeyPem { get; set; }

    /// <summary>Gets or sets the Google OAuth 2.0 authorization endpoint (Model B).</summary>
    public string DirectAuthorizeEndpoint { get; set; } = "https://accounts.google.com/o/oauth2/v2/auth";

    /// <summary>Gets or sets the Google OAuth 2.0 token endpoint (Model B).</summary>
    public string DirectTokenEndpoint { get; set; } = "https://oauth2.googleapis.com/token";

    /// <summary>Gets or sets the Google OIDC JWKS endpoint (Model B).</summary>
    public string DirectJwksEndpoint { get; set; } = "https://www.googleapis.com/oauth2/v3/certs";
}
