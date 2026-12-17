// <copyright file="AdminUserExternalLogin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

/// <summary>
/// An explicit verified binding or pending Admin invitation linking an external identity provider
/// (such as Google) to an existing <see cref="AdminUser"/>.
/// </summary>
/// <remarks>
/// Google sign-in never auto-creates <see cref="AdminUser"/> rows and never matches against the
/// unverified <see cref="AdminUser.Email"/> password-reset memo field.
/// </remarks>
public sealed class AdminUserExternalLogin
{
    /// <summary>Gets or sets the primary identifier of this external login link.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the foreign key to <see cref="AdminUser.Id"/> (cascade delete).</summary>
    public Guid AdminUserId { get; set; }

    /// <summary>Gets or sets the external provider identifier (e.g. <see cref="ExternalLoginProviders.Google"/>).</summary>
    public string Provider { get; set; } = ExternalLoginProviders.Google;

    /// <summary>Gets or sets the immutable provider subject identifier (Google <c>sub</c>); <c>null</c> only while an invite is pending.</summary>
    public string? ProviderSubject { get; set; }

    /// <summary>Gets or sets the trimmed lowercase invariant email address for this link or pending invite.</summary>
    public string NormalizedEmail { get; set; } = string.Empty;

    /// <summary>Gets or sets the verified email returned by the external provider once bound or claimed.</summary>
    public string? VerifiedEmail { get; set; }

    /// <summary>Gets or sets a value indicating whether this entry represents an unaccepted admin invitation.</summary>
    public bool InvitePending { get; set; }

    /// <summary>Gets or sets the UTC timestamp when this row was created.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the external subject was bound or claimed.</summary>
    public DateTime? LinkedAtUtc { get; set; }

    /// <summary>Gets or sets the optional identifier of the admin user who created or approved the link.</summary>
    public Guid? LinkedByUserId { get; set; }

    /// <summary>Gets or sets the UTC timestamp of the most recent successful external login.</summary>
    public DateTime? LastLoginAtUtc { get; set; }

    /// <summary>Gets or sets the UTC expiration timestamp for a pending invitation (24-hour TTL).</summary>
    public DateTime? ExpiresUtc { get; set; }

    /// <summary>Gets or sets the UTC timestamp when a pending invitation was claimed (one-time use).</summary>
    public DateTime? ConsumedAtUtc { get; set; }
}
