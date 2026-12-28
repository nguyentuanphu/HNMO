// <copyright file="AdminUserManagementService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;

/// <summary>Enforces user-management invariants for admin accounts (§6).</summary>
public static class AdminUserManagementService
{
    /// <summary>Validates that <paramref name="actingAdminId"/> can delete <paramref name="targetUser"/>.</summary>
    /// <param name="actingAdminId">The acting administrator's ID.</param>
    /// <param name="targetUser">The user to delete.</param>
    /// <param name="allUsers">All existing admin users.</param>
    public static void ValidateDelete(Guid actingAdminId, AdminUser targetUser, IReadOnlyList<AdminUser> allUsers)
    {
        ArgumentNullException.ThrowIfNull(targetUser);
        ArgumentNullException.ThrowIfNull(allUsers);

        if (targetUser.Id == actingAdminId)
        {
            throw new AdminOperationException("You cannot delete your own admin account.", AdminOperationErrorKind.Conflict);
        }

        if (IsAdministrator(targetUser) && CountActiveAdministrators(allUsers, excludeUserId: targetUser.Id) == 0)
        {
            throw new AdminOperationException("Cannot delete the last Administrator.", AdminOperationErrorKind.Conflict);
        }
    }

    /// <summary>Validates role changes and disabling for <paramref name="targetUser"/> (§6).</summary>
    /// <param name="targetUser">The target user.</param>
    /// <param name="newRole">The proposed new role.</param>
    /// <param name="newIsDisabled">The proposed disabled state.</param>
    /// <param name="allUsers">All existing admin users.</param>
    /// <param name="reauthenticated">Whether the acting administrator re-authenticated for Administrator role changes.</param>
    public static void ValidateUpdate(
        AdminUser targetUser,
        string newRole,
        bool newIsDisabled,
        IReadOnlyList<AdminUser> allUsers,
        bool reauthenticated)
    {
        ArgumentNullException.ThrowIfNull(targetUser);
        ArgumentNullException.ThrowIfNull(allUsers);

        var wasAdmin = IsAdministrator(targetUser);
        var willBeAdmin = string.Equals(newRole, nameof(AdminRole.Administrator), StringComparison.OrdinalIgnoreCase);

        if ((wasAdmin || willBeAdmin) && !string.Equals(targetUser.Role, newRole, StringComparison.OrdinalIgnoreCase) && !reauthenticated)
        {
            throw new AdminOperationException("Changing the Administrator role requires re-authentication.", AdminOperationErrorKind.Forbidden);
        }

        if (wasAdmin && (!willBeAdmin || newIsDisabled) && CountActiveAdministrators(allUsers, excludeUserId: targetUser.Id) == 0)
        {
            throw new AdminOperationException("Cannot demote or disable the last Administrator.", AdminOperationErrorKind.Conflict);
        }
    }

    private static bool IsAdministrator(AdminUser user)
        => !user.IsDisabled && string.Equals(user.Role, nameof(AdminRole.Administrator), StringComparison.OrdinalIgnoreCase);

    private static int CountActiveAdministrators(IReadOnlyList<AdminUser> allUsers, Guid excludeUserId)
        => allUsers.Count(u => u.Id != excludeUserId && IsAdministrator(u));
}
