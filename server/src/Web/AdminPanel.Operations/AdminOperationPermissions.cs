// <copyright file="AdminOperationPermissions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using HNMO.Persistence.AdminAuth;

/// <summary>Decides by the rights of a caller. A role's name only counts for the Administrator, whose rights can't be changed, or when no rights are known.</summary>
public static class AdminOperationPermissions
{
    /// <summary>Gets the permission category of an operation or tool.</summary>
    /// <param name="operation">The invariant operation or tool name.</param>
    /// <returns>The permission id from <see cref="AdminPermissionRegistry"/>.</returns>
    public static string CategoryOf(string operation)
    {
        bool Has(params string[] parts) => parts.Any(part => operation.Contains(part, StringComparison.Ordinal));
        return operation switch
        {
            _ when operation.StartsWith("player", StringComparison.Ordinal) || operation.StartsWith("moderation_", StringComparison.Ordinal) || operation.StartsWith("chat_", StringComparison.Ordinal) => AdminPermissionRegistry.Players,
            _ when Has("cash_shop", "cashshop") => AdminPermissionRegistry.CashShop,
            _ when Has("bank_topup", "market", "escrow", "vip") => AdminPermissionRegistry.Economy,
            _ when Has("account", "character", "guild") => AdminPermissionRegistry.Players,
            _ when Has("log", "audit") => AdminPermissionRegistry.Logs,
            _ when Has("control", "backup") => AdminPermissionRegistry.Control,
            _ when Has("team", "api_key") => AdminPermissionRegistry.Team,
            _ => AdminPermissionRegistry.Server,
        };
    }

    /// <summary>Checks whether a tool may be listed and called with these rights.</summary>
    /// <param name="permissions">The caller's rights.</param>
    /// <param name="tool">The tool name.</param>
    /// <param name="isReadOnly">Whether the tool only reads.</param>
    /// <returns><see langword="true"/> when the tool is allowed.</returns>
    public static bool AllowsTool(IReadOnlyDictionary<string, AdminPermissionLevel> permissions, string tool, bool isReadOnly)
        => AdminPermissionRegistry.HasPermission(permissions, CategoryOf(tool), isReadOnly ? AdminPermissionLevel.View : AdminPermissionLevel.Change);

    /// <summary>Checks whether a caller meets a role.</summary>
    /// <param name="actor">The caller.</param>
    /// <param name="role">The required role.</param>
    /// <returns><see langword="true"/> when the caller's rights are enough for the role.</returns>
    public static bool HasRole(AdminActor actor, string role)
    {
        if (actor.Permissions is not { } permissions || IsAdministrator(actor))
        {
            return actor.Roles.SelectMany(AdminRoles.GetEffectiveRoles).Contains(role, StringComparer.Ordinal);
        }

        if (role == AdminRoles.Viewer)
        {
            return permissions.Values.Any(level => level >= AdminPermissionLevel.View);
        }

        if (role == AdminRoles.Operator)
        {
            return AdminPermissionRegistry.HasPermission(permissions, AdminPermissionRegistry.Server, AdminPermissionLevel.Change)
                || AdminPermissionRegistry.HasPermission(permissions, AdminPermissionRegistry.Players, AdminPermissionLevel.Change);
        }

        return role == AdminRoles.CashShop
            && AdminPermissionRegistry.HasPermission(permissions, AdminPermissionRegistry.CashShop, AdminPermissionLevel.Change);
    }

    /// <summary>Checks whether a caller may run an operation. An operation for operators also needs the change right of its own category.</summary>
    /// <param name="actor">The caller.</param>
    /// <param name="role">The required role.</param>
    /// <param name="operation">The operation name.</param>
    /// <returns><see langword="true"/> when the operation is allowed.</returns>
    public static bool AllowsOperation(AdminActor actor, string role, string operation)
        => HasRole(actor, role)
            && (role != AdminRoles.Operator
                || actor.Permissions is not { } permissions
                || IsAdministrator(actor)
                || AdminPermissionRegistry.HasPermission(permissions, CategoryOf(operation), AdminPermissionLevel.Change));

    private static bool IsAdministrator(AdminActor actor) => actor.Roles.Contains(AdminRoles.Administrator, StringComparer.Ordinal);
}
