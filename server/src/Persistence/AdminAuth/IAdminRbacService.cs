// <copyright file="IAdminRbacService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

using System.Threading;

/// <summary>Outcome of an RBAC mutation.</summary>
public enum RbacMutationStatus
{
    /// <summary>Succeeded and audited atomically.</summary>
    Succeeded,

    /// <summary>Target role, user, or key was not found.</summary>
    NotFound,

    /// <summary>Operation refused (built-in role, last Administrator, or delegation rule).</summary>
    Forbidden,

    /// <summary>Duplicate role name.</summary>
    Conflict,
}

/// <summary>Result of an RBAC mutation.</summary>
/// <param name="Status">Outcome status.</param>
/// <param name="Error">Optional human-readable error message.</param>
/// <param name="RoleId">Created/updated role id, if any.</param>
public sealed record RbacMutationResult(RbacMutationStatus Status, string? Error = null, Guid? RoleId = null);

/// <summary>Role summary with grant map and member count.</summary>
/// <param name="Role">The role.</param>
/// <param name="Grants">Permission grants.</param>
/// <param name="MemberCount">Assigned user count.</param>
public sealed record AdminRbacRoleSummary(
    AdminRbacRole Role,
    IReadOnlyDictionary<string, AdminPermissionLevel> Grants,
    int MemberCount);

/// <summary>Resolved roles and effective additive permissions for a user or API key.</summary>
/// <param name="Roles">Effective role names.</param>
/// <param name="Permissions">Effective additive permission grants.</param>
public sealed record EffectiveRbacState(
    IReadOnlyList<string> Roles,
    IReadOnlyDictionary<string, AdminPermissionLevel> Permissions);

/// <summary>Service managing RBAC roles, assignments, effective permissions, and atomic audit logs.</summary>
public interface IAdminRbacService
{
    /// <summary>Gets all roles with their grants and assigned user counts.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Role summaries.</returns>
    ValueTask<IReadOnlyList<AdminRbacRoleSummary>> GetRolesAsync(CancellationToken cancellationToken = default);

    /// <summary>Gets all user-role links.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>User-role pairs.</returns>
    ValueTask<IReadOnlyList<AdminUserRole>> GetUserRolesAsync(CancellationToken cancellationToken = default);

    /// <summary>Gets all key-role links.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Key-role pairs.</returns>
    ValueTask<IReadOnlyList<AdminKeyRole>> GetKeyRolesAsync(CancellationToken cancellationToken = default);

    /// <summary>Resolves effective additive permissions for an admin user.</summary>
    /// <param name="userId">User id.</param>
    /// <param name="fallbackCsvRoles">Fallback CSV roles when DB RBAC has no rows.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Effective permission map.</returns>
    ValueTask<IReadOnlyDictionary<string, AdminPermissionLevel>> GetUserPermissionsAsync(
        Guid userId,
        string? fallbackCsvRoles = null,
        CancellationToken cancellationToken = default);

    /// <summary>Resolves effective additive permissions for an API key.</summary>
    /// <param name="keyId">Key id.</param>
    /// <param name="fallbackCsvRoles">Fallback CSV roles when DB RBAC has no rows.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Effective permission map.</returns>
    ValueTask<IReadOnlyDictionary<string, AdminPermissionLevel>> GetKeyPermissionsAsync(
        Guid keyId,
        string? fallbackCsvRoles = null,
        CancellationToken cancellationToken = default);

    /// <summary>Resolves both role names and effective permissions for an admin user.</summary>
    /// <param name="userId">User id.</param>
    /// <param name="fallbackCsvRoles">Fallback CSV roles when DB RBAC has no rows.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Effective roles and permissions.</returns>
    ValueTask<EffectiveRbacState> GetUserEffectiveStateAsync(
        Guid userId,
        string? fallbackCsvRoles = null,
        CancellationToken cancellationToken = default);

    /// <summary>Resolves both role names and effective permissions for an API key.</summary>
    /// <param name="keyId">Key id.</param>
    /// <param name="fallbackCsvRoles">Fallback CSV roles when DB RBAC has no rows.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Effective roles and permissions.</returns>
    ValueTask<EffectiveRbacState> GetKeyEffectiveStateAsync(
        Guid keyId,
        string? fallbackCsvRoles = null,
        CancellationToken cancellationToken = default);

    /// <summary>Creates a custom role with grants and an atomic audit entry.</summary>
    /// <param name="name">Role name.</param>
    /// <param name="description">Description.</param>
    /// <param name="grants">Permission grants.</param>
    /// <param name="actorId">Acting user id.</param>
    /// <param name="actorName">Acting user name.</param>
    /// <param name="actorIsAdmin">Whether actor is an Administrator.</param>
    /// <param name="actorPermissions">Actor's effective permissions.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Mutation result.</returns>
    ValueTask<RbacMutationResult> CreateRoleAsync(
        string name,
        string description,
        IReadOnlyDictionary<string, AdminPermissionLevel> grants,
        string actorId,
        string actorName,
        bool actorIsAdmin,
        IReadOnlyDictionary<string, AdminPermissionLevel> actorPermissions,
        CancellationToken cancellationToken = default);

    /// <summary>Updates a role's grants, bumps affected users' security stamps, and audits atomically.</summary>
    /// <param name="roleId">Role id.</param>
    /// <param name="grants">New grants.</param>
    /// <param name="actorId">Actor id.</param>
    /// <param name="actorName">Actor name.</param>
    /// <param name="actorIsAdmin">Whether actor is Administrator.</param>
    /// <param name="actorPermissions">Actor permissions.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Mutation result.</returns>
    ValueTask<RbacMutationResult> UpdateRoleGrantsAsync(
        Guid roleId,
        IReadOnlyDictionary<string, AdminPermissionLevel> grants,
        string actorId,
        string actorName,
        bool actorIsAdmin,
        IReadOnlyDictionary<string, AdminPermissionLevel> actorPermissions,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes a non-built-in role and audits atomically.</summary>
    /// <param name="roleId">Role id.</param>
    /// <param name="actorId">Actor id.</param>
    /// <param name="actorName">Actor name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Mutation result.</returns>
    ValueTask<RbacMutationResult> DeleteRoleAsync(
        Guid roleId,
        string actorId,
        string actorName,
        CancellationToken cancellationToken = default);

    /// <summary>Assigns roles to a user, enforcing delegation and last-admin rules, bumping security stamp, and auditing atomically.</summary>
    /// <param name="targetUserId">Target user id.</param>
    /// <param name="roleIds">Assigned role ids.</param>
    /// <param name="actorId">Actor id.</param>
    /// <param name="actorName">Actor name.</param>
    /// <param name="actorIsAdmin">Whether actor is Administrator.</param>
    /// <param name="actorPermissions">Actor permissions.</param>
    /// <param name="adminChangeAuthorized">Whether the actor re-authenticated with password or TOTP for Administrator changes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Mutation result.</returns>
    ValueTask<RbacMutationResult> AssignUserRolesAsync(
        Guid targetUserId,
        IReadOnlyList<Guid> roleIds,
        string actorId,
        string actorName,
        bool actorIsAdmin,
        IReadOnlyDictionary<string, AdminPermissionLevel> actorPermissions,
        bool adminChangeAuthorized = true,
        CancellationToken cancellationToken = default);

    /// <summary>Assigns roles to an API key and audits atomically.</summary>
    /// <param name="keyId">Key id.</param>
    /// <param name="roleIds">Role ids.</param>
    /// <param name="actorId">Actor id.</param>
    /// <param name="actorName">Actor name.</param>
    /// <param name="actorIsAdmin">Whether actor is Administrator.</param>
    /// <param name="actorPermissions">Actor permissions.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Mutation result.</returns>
    ValueTask<RbacMutationResult> AssignKeyRolesAsync(
        Guid keyId,
        IReadOnlyList<Guid> roleIds,
        string actorId,
        string actorName,
        bool actorIsAdmin,
        IReadOnlyDictionary<string, AdminPermissionLevel> actorPermissions,
        CancellationToken cancellationToken = default);
}
