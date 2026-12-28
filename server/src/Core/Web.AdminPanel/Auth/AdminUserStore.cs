// <copyright file="AdminUserStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>In-memory <see cref="AdminUser"/> store for Admin Panel authentication and setup checks (§2.6).</summary>
public sealed class AdminUserStore : IAdminUserStore
{
    private readonly ConcurrentDictionary<Guid, AdminUser> _users = new();

    /// <summary>Returns whether any admin user exists.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if at least one user exists.</returns>
    public Task<bool> AnyExistsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(!this._users.IsEmpty);

    /// <summary>Finds an admin user by ID.</summary>
    /// <param name="id">The user ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The user, or <c>null</c>.</returns>
    public Task<AdminUser?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default)
        => Task.FromResult(this._users.GetValueOrDefault(id));

    /// <summary>Finds an admin user by normalized login name.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The user, or <c>null</c>.</returns>
    public Task<AdminUser?> FindByLoginNameAsync(string loginName, CancellationToken cancellationToken = default)
    {
        var normalized = loginName.Trim().ToUpperInvariant();
        return Task.FromResult(this._users.Values.FirstOrDefault(u => string.Equals(u.NormalizedLoginName, normalized, StringComparison.Ordinal)));
    }

    /// <summary>Lists all admin users.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>All stored users.</returns>
    public Task<IReadOnlyList<AdminUser>> ListAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<AdminUser>>(this._users.Values.ToList());

    /// <summary>Saves or updates <paramref name="user"/>.</summary>
    /// <param name="user">The user entity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public Task SaveAsync(AdminUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Id == Guid.Empty)
        {
            user.Id = Guid.NewGuid();
        }

        user.NormalizedLoginName = user.LoginName.Trim().ToUpperInvariant();
        this._users[user.Id] = user;
        return Task.CompletedTask;
    }

    /// <summary>Deletes <paramref name="userId"/>.</summary>
    /// <param name="userId">The user ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if deleted.</returns>
    public Task<bool> DeleteAsync(Guid userId, CancellationToken cancellationToken = default)
        => Task.FromResult(this._users.TryRemove(userId, out _));
}
