// <copyright file="AdminExternalLoginResults.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

/// <summary>
/// Outcome of resolving or claiming an external login link during authentication.
/// </summary>
public enum AdminExternalLoginResolveStatus
{
    /// <summary>An already-bound external subject matched an active <see cref="AdminUser"/>.</summary>
    Succeeded,

    /// <summary>A pending invite matched the verified email and was atomically claimed by the external subject.</summary>
    ClaimedInvite,

    /// <summary>No linked subject or pending invite matched the external identity.</summary>
    NotLinked,

    /// <summary>The matched <see cref="AdminUser"/> is disabled.</summary>
    UserDisabled,

    /// <summary>The matched <see cref="AdminUser"/> is currently locked out.</summary>
    UserLockedOut,

    /// <summary>The admin storage is unavailable.</summary>
    StorageUnavailable,
}

/// <summary>
/// Outcome of binding, inviting, or mutating an <see cref="AdminUserExternalLogin"/>.
/// </summary>
public enum AdminExternalLoginMutationStatus
{
    /// <summary>The mutation succeeded.</summary>
    Succeeded,

    /// <summary>The target <see cref="AdminUser"/> does not exist.</summary>
    NotFound,

    /// <summary>The in-memory bootstrap user cannot store external login links.</summary>
    BootstrapUserNotSupported,

    /// <summary>The target <see cref="AdminUser"/> is already linked to a different external account.</summary>
    AlreadyLinked,

    /// <summary>The external subject is already linked to a different <see cref="AdminUser"/>.</summary>
    SubjectInUse,

    /// <summary>The normalized email is already bound or invited for a different <see cref="AdminUser"/>.</summary>
    EmailInUse,

    /// <summary>The email or subject is invalid.</summary>
    InvalidEmail,

    /// <summary>The admin storage is unavailable.</summary>
    StorageUnavailable,
}

/// <summary>
/// Result of resolving or claiming an <see cref="AdminUserExternalLogin"/> during sign-in.
/// </summary>
/// <param name="Status">The resolution status.</param>
/// <param name="Login">The matched external login record, if any.</param>
/// <param name="User">The associated <see cref="AdminUser"/>, if resolved.</param>
/// <param name="EmailUpdated">Whether the stored verified email changed on an existing <c>sub</c> binding.</param>
public sealed record AdminExternalLoginResolveResult(
    AdminExternalLoginResolveStatus Status,
    AdminUserExternalLogin? Login = null,
    AdminUser? User = null,
    bool EmailUpdated = false);

/// <summary>
/// Result of creating an invite or binding an external login.
/// </summary>
/// <param name="Status">The mutation status.</param>
/// <param name="Login">The resulting external login record when succeeded.</param>
public sealed record AdminExternalLoginMutationResult(
    AdminExternalLoginMutationStatus Status,
    AdminUserExternalLogin? Login = null);
