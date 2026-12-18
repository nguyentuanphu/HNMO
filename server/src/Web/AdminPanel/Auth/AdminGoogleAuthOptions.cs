// <copyright file="AdminGoogleAuthOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>
/// Configuration options for AdminPanel Google Sign-In (<c>AdminPanel:Auth:Google</c>).
/// </summary>
public sealed class AdminGoogleAuthOptions
{
    /// <summary>Gets or sets the configured Google sign-in mode (defaults to <see cref="AdminGoogleSignInMode.Auto"/>).</summary>
    public AdminGoogleSignInMode Mode { get; set; } = AdminGoogleSignInMode.Auto;

    /// <summary>Gets or sets an optional HNMO Hub base URL override; empty resolves from <c>DeveloperHubAddress.Url</c>.</summary>
    public string? HubBaseUrlOverride { get; set; }

    /// <summary>
    /// Gets or sets an optional PEM-encoded Ed25519 public key override for verifying Hub admin-auth relay assertions
    /// (<c>purpose: "admin"</c>) in isolated tests or pinned deployments.
    /// </summary>
    public string? HubEd25519PublicKeyPem { get; set; }

    /// <summary>
    /// Gets or sets an optional PEM-encoded Ed25519 public key override for verifying Hub host-link receipts
    /// (<c>purpose: "hnmo-host-link"</c>) in isolated tests.
    /// </summary>
    public string? HubLinkEd25519PublicKeyPem { get; set; }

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

    /// <summary>Gets or sets the Google OAuth 2.0 authorization endpoint (Model B).</summary>
    public string DirectAuthorizeEndpoint { get; set; } = "https://accounts.google.com/o/oauth2/v2/auth";

    /// <summary>Gets or sets the Google OAuth 2.0 token endpoint (Model B).</summary>
    public string DirectTokenEndpoint { get; set; } = "https://oauth2.googleapis.com/token";

    /// <summary>Gets or sets the Google OIDC JWKS endpoint (Model B).</summary>
    public string DirectJwksEndpoint { get; set; } = "https://www.googleapis.com/oauth2/v3/certs";

    /// <summary>
    /// Gets or sets a value indicating whether isolated unit/integration tests may supply custom Hub origins
    /// or verification public key overrides in Release builds. Never bound from configuration, JSON, or environment variables.
    /// </summary>
    internal bool AllowTestOverrides { get; set; }

    /// <summary>Test-only callback overriding Hub host-link receipt verification in <c>HNMO.Web.Tests</c>.</summary>
    internal Func<string?, string?, string?, string?, string?, string?, DateTimeOffset, byte[]?, HNMO.Integrity.HostLinkValidationResult>? VerifyHostLinkWithTestKey { get; set; }

    /// <summary>Test-only callback persisting a verified host-link receipt in <c>HNMO.Web.Tests</c>.</summary>
    internal Func<AdminGoogleAuthStateStore.PendingHostLinkReceipt, HNMO.Integrity.HostLinkValidationResult>? SaveHostLinkWithTestKey { get; set; }
}
