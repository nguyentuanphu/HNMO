// <copyright file="IAdminUserRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

using System.Threading;

/// <summary>Outcome of an atomic admin-user role update or deletion.</summary>
public enum AdminUserMutationResult
{
    /// <summary>The change succeeded.</summary>
    Succeeded,

    /// <summary>The target user no longer exists.</summary>
    NotFound,

    /// <summary>The change would leave zero active Administrators.</summary>
    LastAdministrator,

    /// <summary>An Administrator cannot delete their own account.</summary>
    CannotDeleteSelf,
}

/// <summary>
/// A repository for the <see cref="AdminUser"/>s of the admin panel.
/// </summary>
/// <remarks>
/// The implementation must be usable independently of the game database:
/// The admin panel is the tool which creates the game database in the first place,
/// so its users can't be stored within it.
/// </remarks>
public interface IAdminUserRepository
{
    /// <summary>
    /// Ensures that the underlying storage exists and is up to date.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    ///   <c>true</c>, if the storage is available; otherwise, <c>false</c>, e.g. when no database server is reachable.
    /// </returns>
    ValueTask<bool> EnsureStorageAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the number of stored users.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of stored users.</returns>
    ValueTask<int> GetCountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets all stored users, ordered by their login name.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>All stored users.</returns>
    ValueTask<IList<AdminUser>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the user with the specified identifier.
    /// </summary>
    /// <param name="id">The identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The user, if found; otherwise, <c>null</c>.</returns>
    ValueTask<AdminUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the user with the specified normalized login name.
    /// </summary>
    /// <param name="normalizedLoginName">The normalized login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The user, if found; otherwise, <c>null</c>.</returns>
    ValueTask<AdminUser?> GetByNormalizedLoginNameAsync(string normalizedLoginName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds the specified user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask AddAsync(AdminUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the specified user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <remarks>
    /// <see cref="AdminUser.LastAcceptedTotpStep"/> is not written here, because a concurrently loaded
    /// user could set it back. Use <see cref="TryAdvanceTotpStepAsync"/> instead.
    /// </remarks>
    ValueTask UpdateAsync(AdminUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores the time step of an accepted authenticator code, if it is newer than the last accepted one.
    /// </summary>
    /// <param name="userId">The identifier of the user.</param>
    /// <param name="step">The time step of the accepted code.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// <c>true</c>, if the step was newer and is stored now;
    /// <c>false</c>, if it or a newer step was accepted before, or the user doesn't exist.
    /// </returns>
    /// <remarks>
    /// The comparison and the update have to be one atomic operation, so that concurrent logins can't
    /// accept the same code twice.
    /// </remarks>
    ValueTask<bool> TryAdvanceTotpStepAsync(Guid userId, long step, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the specified user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask DeleteAsync(AdminUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically updates a user's roles, refusing if it would leave zero active Administrators.
    /// </summary>
    /// <param name="userId">The target user identifier.</param>
    /// <param name="roles">The new comma-separated roles.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The mutation outcome.</returns>
    async ValueTask<AdminUserMutationResult> TrySetRoleAsync(Guid userId, string roles, CancellationToken cancellationToken = default)
    {
        var user = await this.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return AdminUserMutationResult.NotFound;
        }

        var wasActiveAdmin = !user.IsDisabled && AdminRoles.HasAdministrator(user.Roles);
        var willBeActiveAdmin = !user.IsDisabled && AdminRoles.HasAdministrator(roles);
        if (wasActiveAdmin && !willBeActiveAdmin)
        {
            var all = await this.GetAllAsync(cancellationToken).ConfigureAwait(false);
            var activeAdmins = all.Count(u => !u.IsDisabled && u.Id != AdminRoles.BootstrapUserId && AdminRoles.HasAdministrator(u.Roles));
            if (activeAdmins <= 1)
            {
                return AdminUserMutationResult.LastAdministrator;
            }
        }

        user.Roles = roles;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await this.UpdateAsync(user, cancellationToken).ConfigureAwait(false);
        return AdminUserMutationResult.Succeeded;
    }

    /// <summary>
    /// Atomically deletes a user, refusing if it would leave zero active Administrators or delete the acting Administrator's own account.
    /// </summary>
    /// <param name="userId">The target user identifier.</param>
    /// <param name="actingUserId">The acting user identifier, if known.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The mutation outcome.</returns>
    async ValueTask<AdminUserMutationResult> TryDeleteAsync(Guid userId, Guid? actingUserId, CancellationToken cancellationToken = default)
    {
        var user = await this.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return AdminUserMutationResult.NotFound;
        }

        var isActiveAdmin = !user.IsDisabled && AdminRoles.HasAdministrator(user.Roles);
        if (isActiveAdmin)
        {
            var all = await this.GetAllAsync(cancellationToken).ConfigureAwait(false);
            var activeAdmins = all.Count(u => !u.IsDisabled && u.Id != AdminRoles.BootstrapUserId && AdminRoles.HasAdministrator(u.Roles));
            if (activeAdmins <= 1)
            {
                return AdminUserMutationResult.LastAdministrator;
            }

            if (actingUserId == userId)
            {
                return AdminUserMutationResult.CannotDeleteSelf;
            }
        }

        await this.DeleteAsync(user, cancellationToken).ConfigureAwait(false);
        return AdminUserMutationResult.Succeeded;
    }
}
