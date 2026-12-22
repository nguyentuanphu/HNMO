// <copyright file="IAdminUserRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

using System.Threading;

/// <summary>Stores the users of the administration.</summary>
/// <remarks>
/// Unconfirmed: the parameters and results. Left out until it's known which interface has them: <c>GetByNormalizedLoginNameAsync</c>,
/// <c>GetCountAsync</c>, <c>TryAdvanceTotpStepAsync</c>, <c>TryAcquireRecoveryLockAsync</c> and <c>RecordLoginTimestampAsync</c>.
/// </remarks>
public interface IAdminUserRepository
{
    /// <summary>Gets all users.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The users.</returns>
    ValueTask<IReadOnlyList<AdminUser>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Gets a user.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The user, or <c>null</c>.</returns>
    ValueTask<AdminUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Adds a user.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask AddAsync(AdminUser user, CancellationToken cancellationToken = default);

    /// <summary>Saves the changes of a user.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateAsync(AdminUser user, CancellationToken cancellationToken = default);

    /// <summary>Deletes a user.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Changes the roles of a user, unless nobody could administrate the server anymore. Older sessions of the user end.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="role">The names of the new roles, separated by commas.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    /// <remarks>
    /// Two changes at the same time aren't separated here. A store which can do that has its own method.
    /// Unconfirmed: each text is accepted as a role, and the sessions also end if it's the same one as before.
    /// </remarks>
    async ValueTask<AdminUserMutationResult> TrySetRoleAsync(Guid id, string role, CancellationToken cancellationToken = default)
    {
        if (await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false) is not { } user)
        {
            return AdminUserMutationResult.NotFound;
        }

        if (!AdminRoles.HasAdministrator(role) && await IsLastAdministratorAsync(this, user, cancellationToken).ConfigureAwait(false))
        {
            return AdminUserMutationResult.LastAdministrator;
        }

        user.Role = role;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await this.UpdateAsync(user, cancellationToken).ConfigureAwait(false);
        return AdminUserMutationResult.Succeeded;
    }

    /// <summary>Deletes a user, unless it's an active administrator who does that, or the last one.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="actorId">The identifier of the user who deletes.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    /// <remarks>Unconfirmed: the result for the last administrator who deletes the own user.</remarks>
    async ValueTask<AdminUserMutationResult> TryDeleteAsync(Guid id, Guid actorId, CancellationToken cancellationToken = default)
    {
        if (await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false) is not { } user)
        {
            return AdminUserMutationResult.NotFound;
        }

        if (id == actorId && IsActiveAdministrator(user))
        {
            return AdminUserMutationResult.CannotDeleteSelf;
        }

        if (await IsLastAdministratorAsync(this, user, cancellationToken).ConfigureAwait(false))
        {
            return AdminUserMutationResult.LastAdministrator;
        }

        await this.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
        return AdminUserMutationResult.Succeeded;
    }

    /// <summary>Determines whether a user counts as an active administrator.</summary>
    /// <param name="user">The user.</param>
    /// <returns><c>true</c>, if so.</returns>
    /// <remarks>Unconfirmed: a user who is only locked out for a while counts, too.</remarks>
    private static bool IsActiveAdministrator(AdminUser user)
        => !user.IsDisabled && user.Id != AdminRoles.BootstrapUserId && AdminRoles.HasAdministrator(user.Role);

    private static async ValueTask<bool> IsLastAdministratorAsync(IAdminUserRepository repository, AdminUser user, CancellationToken cancellationToken)
        => IsActiveAdministrator(user)
           && !(await repository.GetAllAsync(cancellationToken).ConfigureAwait(false)).Any(x => x.Id != user.Id && IsActiveAdministrator(x));
}
