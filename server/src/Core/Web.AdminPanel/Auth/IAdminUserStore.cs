// <copyright file="IAdminUserStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Abstraction for reading and persisting <see cref="AdminUser"/> accounts.</summary>
public interface IAdminUserStore
{
    /// <summary>Returns whether any admin user exists.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if at least one user exists.</returns>
    Task<bool> AnyExistsAsync(CancellationToken cancellationToken = default);

    /// <summary>Finds an admin user by ID.</summary>
    /// <param name="id">The user ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The user, or <c>null</c>.</returns>
    Task<AdminUser?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Finds an admin user by normalized login name.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The user, or <c>null</c>.</returns>
    Task<AdminUser?> FindByLoginNameAsync(string loginName, CancellationToken cancellationToken = default);

    /// <summary>Lists all admin users.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>All stored users.</returns>
    Task<IReadOnlyList<AdminUser>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves or updates <paramref name="user"/>.</summary>
    /// <param name="user">The user entity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task SaveAsync(AdminUser user, CancellationToken cancellationToken = default);

    /// <summary>Deletes <paramref name="userId"/>.</summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if deleted.</returns>
    Task<bool> DeleteAsync(Guid userId, CancellationToken cancellationToken = default);
}
