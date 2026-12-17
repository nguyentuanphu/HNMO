// <copyright file="IAdminUserExternalLoginRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

using System.Threading;

/// <summary>
/// Repository for isolated <see cref="AdminUserExternalLogin"/> records in <c>admin."AdminUserExternalLogin"</c>.
/// </summary>
public interface IAdminUserExternalLoginRepository
{
    /// <summary>Ensures that the underlying storage exists and is migrated.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if storage is ready; otherwise <c>false</c>.</returns>
    ValueTask<bool> EnsureStorageAsync(CancellationToken cancellationToken = default);

    /// <summary>Gets all external login records for the specified provider.</summary>
    /// <param name="provider">The provider identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>All external login records for <paramref name="provider"/>.</returns>
    ValueTask<IReadOnlyList<AdminUserExternalLogin>> GetAllAsync(string provider = ExternalLoginProviders.Google, CancellationToken cancellationToken = default);

    /// <summary>Gets the external login or pending invite for a specific <see cref="AdminUser"/>.</summary>
    /// <param name="adminUserId">The admin user identifier.</param>
    /// <param name="provider">The provider identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The record if found; otherwise <c>null</c>.</returns>
    ValueTask<AdminUserExternalLogin?> GetByUserIdAsync(Guid adminUserId, string provider = ExternalLoginProviders.Google, CancellationToken cancellationToken = default);

    /// <summary>Gets an external login record by immutable provider subject.</summary>
    /// <param name="provider">The provider identifier.</param>
    /// <param name="subject">The provider subject (<c>sub</c>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The record if found; otherwise <c>null</c>.</returns>
    ValueTask<AdminUserExternalLogin?> GetBySubjectAsync(string provider, string subject, CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves an existing external login by immutable <paramref name="subject"/>, or atomically claims a
    /// pending invitation matching <paramref name="verifiedEmail"/>. Never creates users and never matches <see cref="AdminUser.Email"/>.
    /// </summary>
    /// <param name="provider">The provider identifier.</param>
    /// <param name="subject">The immutable verified provider subject.</param>
    /// <param name="verifiedEmail">The verified email returned by the provider.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The resolution outcome.</returns>
    ValueTask<AdminExternalLoginResolveResult> ResolveOrClaimForLoginAsync(
        string provider,
        string subject,
        string verifiedEmail,
        CancellationToken cancellationToken = default);

    /// <summary>Directly binds a verified external identity to an authenticated <see cref="AdminUser"/>.</summary>
    /// <param name="adminUserId">The target admin user identifier.</param>
    /// <param name="provider">The provider identifier.</param>
    /// <param name="subject">The immutable verified provider subject.</param>
    /// <param name="verifiedEmail">The verified email returned by the provider.</param>
    /// <param name="actorUserId">The authenticated user who initiated the link.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The mutation outcome.</returns>
    ValueTask<AdminExternalLoginMutationResult> BindDirectAsync(
        Guid adminUserId,
        string provider,
        string subject,
        string verifiedEmail,
        Guid? actorUserId,
        CancellationToken cancellationToken = default);

    /// <summary>Creates or updates a pending external login invitation for an existing <see cref="AdminUser"/>.</summary>
    /// <param name="adminUserId">The target admin user identifier.</param>
    /// <param name="provider">The provider identifier.</param>
    /// <param name="email">The invited external email address.</param>
    /// <param name="actorUserId">The acting administrator identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The mutation outcome.</returns>
    ValueTask<AdminExternalLoginMutationResult> CreateInviteAsync(
        Guid adminUserId,
        string provider,
        string email,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    /// <summary>Removes any external login or pending invite for <paramref name="adminUserId"/>, rotates its security stamp, and optionally records an unlink notice.</summary>
    /// <param name="adminUserId">The target admin user identifier.</param>
    /// <param name="provider">The provider identifier.</param>
    /// <param name="actorLoginName">Optional acting administrator login name to include in the user's security notice.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if a record was removed; otherwise <c>false</c>.</returns>
    ValueTask<bool> UnlinkAsync(
        Guid adminUserId,
        string provider = ExternalLoginProviders.Google,
        string? actorLoginName = null,
        CancellationToken cancellationToken = default);

    /// <summary>Updates <see cref="AdminUserExternalLogin.LastLoginAtUtc"/> after a login completes.</summary>
    /// <param name="loginId">The external login identifier.</param>
    /// <param name="utcNow">The UTC login timestamp.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask RecordLoginTimestampAsync(Guid loginId, DateTime utcNow, CancellationToken cancellationToken = default);
}
