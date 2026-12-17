// <copyright file="UnavailableAdminUserExternalLoginRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>
/// Fallback <see cref="IAdminUserExternalLoginRepository"/> used when database persistence is not configured.
/// Always fails closed.
/// </summary>
public sealed class UnavailableAdminUserExternalLoginRepository : IAdminUserExternalLoginRepository
{
    /// <inheritdoc />
    public ValueTask<bool> EnsureStorageAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<AdminUserExternalLogin>> GetAllAsync(string provider = ExternalLoginProviders.Google, CancellationToken cancellationToken = default)
        => ValueTask.FromResult<IReadOnlyList<AdminUserExternalLogin>>([]);

    /// <inheritdoc />
    public ValueTask<AdminUserExternalLogin?> GetByUserIdAsync(Guid adminUserId, string provider = ExternalLoginProviders.Google, CancellationToken cancellationToken = default)
        => ValueTask.FromResult<AdminUserExternalLogin?>(null);

    /// <inheritdoc />
    public ValueTask<AdminUserExternalLogin?> GetBySubjectAsync(string provider, string subject, CancellationToken cancellationToken = default)
        => ValueTask.FromResult<AdminUserExternalLogin?>(null);

    /// <inheritdoc />
    public ValueTask<AdminExternalLoginResolveResult> ResolveOrClaimForLoginAsync(
        string provider,
        string subject,
        string verifiedEmail,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(new AdminExternalLoginResolveResult(AdminExternalLoginResolveStatus.StorageUnavailable));

    /// <inheritdoc />
    public ValueTask<AdminExternalLoginMutationResult> BindDirectAsync(
        Guid adminUserId,
        string provider,
        string subject,
        string verifiedEmail,
        Guid? actorUserId,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.StorageUnavailable));

    /// <inheritdoc />
    public ValueTask<AdminExternalLoginMutationResult> CreateInviteAsync(
        Guid adminUserId,
        string provider,
        string email,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(new AdminExternalLoginMutationResult(AdminExternalLoginMutationStatus.StorageUnavailable));

    /// <inheritdoc />
    public ValueTask<bool> UnlinkAsync(
        Guid adminUserId,
        string provider = ExternalLoginProviders.Google,
        string? actorLoginName = null,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(false);

    /// <inheritdoc />
    public ValueTask RecordLoginTimestampAsync(Guid loginId, DateTime utcNow, CancellationToken cancellationToken = default)
        => ValueTask.CompletedTask;
}
