// <copyright file="HostAccountLinkState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>
/// Persisted signed Hub host-account link receipt stored inside <c>save/developer-hub.json</c>.
/// Contains only non-secret public claims and signature envelope; session tokens are stored separately
/// and never projected into UI DTOs or logs.
/// </summary>
public sealed class HostAccountLinkState
{
    /// <summary>Gets or sets the base64-encoded UTF-8 JSON claims payload signed by HNMO Hub.</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>Gets or sets the base64-encoded 64-byte Ed25519 signature over <c>"HNMO-HOST-LINK-V1\n" + payloadBytes</c>.</summary>
    public string Signature { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional 16-char lowercase hex SPKI SHA-256 key identifier.</summary>
    public string? KeyId { get; set; }

    /// <summary>
    /// Reserved legacy field previously used for runtime pinning metadata; NEVER trusted as a verification
    /// key root during offline or online verification.
    /// </summary>
    public string? PinnedPublicKeyPem { get; set; }

    /// <summary>Gets or sets the Hub account identifier bound by this receipt.</summary>
    public string AccountId { get; set; } = string.Empty;

    /// <summary>Gets or sets the masked email address for display.</summary>
    public string? MaskedEmail { get; set; }

    /// <summary>Gets or sets the authentication methods linked to the Hub account (e.g. <c>["google"]</c>).</summary>
    public List<string> AuthMethods { get; set; } = [];

    /// <summary>Gets or sets the primary machine identifier bound by the receipt.</summary>
    public string? Machine { get; set; }

    /// <summary>Gets or sets the legacy machine identifier bound by the receipt, if any.</summary>
    public string? LegacyMachine { get; set; }

    /// <summary>Gets or sets the save-folder identity code bound by the receipt, if any.</summary>
    public string? Folder { get; set; }

    /// <summary>Gets or sets the receipt issuing authentication method (<c>google-relay</c> or <c>account</c>).</summary>
    public string? AuthMethod { get; set; }

    /// <summary>Gets or sets the receipt purpose claim (<c>admin</c> or <c>account</c>).</summary>
    public string? Purpose { get; set; }

    /// <summary>Gets or sets the monotonic receipt revision from HNMO Hub.</summary>
    public long Revision { get; set; }

    /// <summary>Gets or sets the receipt issuance timestamp (UTC) from HNMO Hub.</summary>
    public DateTimeOffset? IssuedAtUtc { get; set; }

    /// <summary>Gets or sets the receipt expiration timestamp (UTC) from HNMO Hub.</summary>
    public DateTimeOffset? ExpiresAtUtc { get; set; }

    /// <summary>Gets or sets the local UTC timestamp when this host verified and stored the link.</summary>
    public DateTimeOffset? LinkedAtUtc { get; set; }

    /// <summary>Gets or sets the monotonic UTC high-water timestamp tracked for offline anti-rollback.</summary>
    public DateTimeOffset? ClockHighWaterUtc { get; set; }
}
