// <copyright file="AdminRbacService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.AdminAuth;

using System.Text.Json;
using System.Threading;
using HNMO.Persistence.AdminAuth;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// EF Core implementation of <see cref="IAdminRbacService"/> storing RBAC roles, grants,
/// assignments, security-stamp bumps, and <see cref="AdminAuditEntry"/> in a single transaction.
/// </summary>
public sealed class AdminRbacService : IAdminRbacService
{
    private readonly Func<AdminPanelContext> _contextFactory;

    /// <summary>Initializes a new instance of the <see cref="AdminRbacService"/> class.</summary>
    public AdminRbacService()
        : this(() => new AdminPanelContext())
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AdminRbacService"/> class with a custom context factory (tests).</summary>
    /// <param name="contextFactory">The context factory.</param>
    public AdminRbacService(Func<AdminPanelContext> contextFactory)
    {
        this._contextFactory = contextFactory;
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<AdminRbacRoleSummary>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        await using var ctx = this._contextFactory();
        var roles = await ctx.Roles.AsNoTracking().OrderByDescending(r => r.IsBuiltIn).ThenBy(r => r.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
        var grants = await ctx.RoleGrants.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var userRoles = await ctx.UserRoles.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);

        return roles.Select(role =>
        {
            var map = grants.Where(g => g.RoleId == role.Id).ToDictionary(g => g.PermissionId, g => g.Level, StringComparer.Ordinal);
            var count = userRoles.Count(ur => ur.RoleId == role.Id);
            return new AdminRbacRoleSummary(role, map, count);
        }).ToList();
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<AdminUserRole>> GetUserRolesAsync(CancellationToken cancellationToken = default)
    {
        await using var ctx = this._contextFactory();
        return await ctx.UserRoles.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<AdminKeyRole>> GetKeyRolesAsync(CancellationToken cancellationToken = default)
    {
        await using var ctx = this._contextFactory();
        return await ctx.KeyRoles.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<string, AdminPermissionLevel>> GetUserPermissionsAsync(
        Guid userId,
        string? fallbackCsvRoles = null,
        CancellationToken cancellationToken = default)
    {
        await using var ctx = this._contextFactory();
        var roleIds = await ctx.UserRoles.AsNoTracking().Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (roleIds.Count == 0)
        {
            return AdminPermissionRegistry.FromCsvRoles(fallbackCsvRoles);
        }

        var grants = await ctx.RoleGrants.AsNoTracking().Where(g => roleIds.Contains(g.RoleId)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var merged = new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal);
        foreach (var g in grants)
        {
            if (!merged.TryGetValue(g.PermissionId, out var cur) || g.Level > cur)
            {
                merged[g.PermissionId] = g.Level;
            }
        }

        return merged;
    }

    /// <inheritdoc />
    public async ValueTask<RbacMutationResult> CreateRoleAsync(
        string name,
        string description,
        IReadOnlyDictionary<string, AdminPermissionLevel> grants,
        string actorId,
        string actorName,
        bool actorIsAdmin,
        IReadOnlyDictionary<string, AdminPermissionLevel> actorPermissions,
        CancellationToken cancellationToken = default)
    {
        var trimmed = name.Trim();
        if (trimmed.Length is < 2 or > 64)
        {
            return new(RbacMutationStatus.Forbidden, "Role name must be 2–64 characters.");
        }

        if (!actorIsAdmin && ExceedsPermissions(grants, actorPermissions))
        {
            return new(RbacMutationStatus.Forbidden, "You cannot grant permissions you do not hold.");
        }

        await using var ctx = this._contextFactory();
        await using var tx = await BeginSerializableAsync(ctx, cancellationToken).ConfigureAwait(false);
        if (await ctx.Roles.AnyAsync(r => r.Name.ToLower() == trimmed.ToLower(), cancellationToken).ConfigureAwait(false))
        {
            return new(RbacMutationStatus.Conflict, "A role with this name already exists.");
        }

        var role = new AdminRbacRole
        {
            Id = Guid.NewGuid(),
            Name = trimmed,
            Description = description.Trim(),
            IsBuiltIn = false,
            CreatedAt = DateTime.UtcNow,
        };
        ctx.Roles.Add(role);
        foreach (var (permId, level) in grants.Where(kv => kv.Value != AdminPermissionLevel.None))
        {
            ctx.RoleGrants.Add(new AdminRoleGrant { RoleId = role.Id, PermissionId = permId, Level = level });
        }

        AddAudit(ctx, actorId, actorName, "rbac_role_create", new { role.Id, role.Name, grants });
        await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await CommitAsync(tx, cancellationToken).ConfigureAwait(false);
        return new(RbacMutationStatus.Succeeded, RoleId: role.Id);
    }

    /// <inheritdoc />
    public async ValueTask<RbacMutationResult> UpdateRoleGrantsAsync(
        Guid roleId,
        IReadOnlyDictionary<string, AdminPermissionLevel> grants,
        string actorId,
        string actorName,
        bool actorIsAdmin,
        IReadOnlyDictionary<string, AdminPermissionLevel> actorPermissions,
        CancellationToken cancellationToken = default)
    {
        if (!actorIsAdmin && ExceedsPermissions(grants, actorPermissions))
        {
            return new(RbacMutationStatus.Forbidden, "You cannot grant permissions you do not hold.");
        }

        await using var ctx = this._contextFactory();
        await using var tx = await BeginSerializableAsync(ctx, cancellationToken).ConfigureAwait(false);
        var role = await ctx.Roles.FirstOrDefaultAsync(r => r.Id == roleId, cancellationToken).ConfigureAwait(false);
        if (role is null)
        {
            return new(RbacMutationStatus.NotFound, "Role not found.");
        }

        if (role.IsBuiltIn && string.Equals(role.Name, AdminRoles.Administrator, StringComparison.OrdinalIgnoreCase))
        {
            return new(RbacMutationStatus.Forbidden, "The built-in Administrator role cannot be edited.");
        }

        var existingGrants = await ctx.RoleGrants.Where(g => g.RoleId == roleId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var before = existingGrants.ToDictionary(g => g.PermissionId, g => g.Level);
        ctx.RoleGrants.RemoveRange(existingGrants);
        foreach (var (permId, level) in grants.Where(kv => kv.Value != AdminPermissionLevel.None))
        {
            ctx.RoleGrants.Add(new AdminRoleGrant { RoleId = roleId, PermissionId = permId, Level = level });
        }

        var affectedUserIds = await ctx.UserRoles.Where(ur => ur.RoleId == roleId).Select(ur => ur.UserId).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (affectedUserIds.Count > 0)
        {
            var users = await ctx.AdminUsers.Where(u => affectedUserIds.Contains(u.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var u in users)
            {
                u.SecurityStamp = Guid.NewGuid().ToString("N");
            }
        }

        AddAudit(ctx, actorId, actorName, "rbac_role_update", new { roleId, role.Name, before, after = grants });
        await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await CommitAsync(tx, cancellationToken).ConfigureAwait(false);
        return new(RbacMutationStatus.Succeeded, RoleId: roleId);
    }

    /// <inheritdoc />
    public async ValueTask<RbacMutationResult> DeleteRoleAsync(
        Guid roleId,
        string actorId,
        string actorName,
        CancellationToken cancellationToken = default)
    {
        await using var ctx = this._contextFactory();
        await using var tx = await BeginSerializableAsync(ctx, cancellationToken).ConfigureAwait(false);
        var role = await ctx.Roles.FirstOrDefaultAsync(r => r.Id == roleId, cancellationToken).ConfigureAwait(false);
        if (role is null)
        {
            return new(RbacMutationStatus.NotFound, "Role not found.");
        }

        if (role.IsBuiltIn)
        {
            return new(RbacMutationStatus.Forbidden, "Built-in roles cannot be deleted.");
        }

        ctx.Roles.Remove(role);
        AddAudit(ctx, actorId, actorName, "rbac_role_delete", new { roleId, role.Name });
        await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await CommitAsync(tx, cancellationToken).ConfigureAwait(false);
        return new(RbacMutationStatus.Succeeded, RoleId: roleId);
    }

    /// <inheritdoc />
    public async ValueTask<RbacMutationResult> AssignUserRolesAsync(
        Guid targetUserId,
        IReadOnlyList<Guid> roleIds,
        string actorId,
        string actorName,
        bool actorIsAdmin,
        IReadOnlyDictionary<string, AdminPermissionLevel> actorPermissions,
        CancellationToken cancellationToken = default)
    {
        if (!actorIsAdmin && string.Equals(actorId, targetUserId.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return new(RbacMutationStatus.Forbidden, "Non-Administrators cannot edit their own role assignments.");
        }

        await using var ctx = this._contextFactory();
        await using var tx = await BeginSerializableAsync(ctx, cancellationToken).ConfigureAwait(false);
        var user = await ctx.AdminUsers.FirstOrDefaultAsync(u => u.Id == targetUserId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return new(RbacMutationStatus.NotFound, "User not found.");
        }

        var roles = await ctx.Roles.Where(r => roleIds.Contains(r.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (!actorIsAdmin)
        {
            var grants = await ctx.RoleGrants.Where(g => roleIds.Contains(g.RoleId)).ToListAsync(cancellationToken).ConfigureAwait(false);
            var map = grants.GroupBy(g => g.PermissionId).ToDictionary(g => g.Key, g => g.Max(x => x.Level));
            if (ExceedsPermissions(map, actorPermissions))
            {
                return new(RbacMutationStatus.Forbidden, "You cannot assign roles with permissions you do not hold.");
            }
        }

        var wasAdmin = !user.IsDisabled && AdminRoles.HasAdministrator(user.Roles);
        var willBeAdmin = !user.IsDisabled && roles.Any(r => string.Equals(r.Name, AdminRoles.Administrator, StringComparison.OrdinalIgnoreCase));
        if (wasAdmin && !willBeAdmin)
        {
            var allUsers = await ctx.AdminUsers.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
            var activeAdmins = allUsers.Count(u => !u.IsDisabled && u.Id != AdminRoles.BootstrapUserId && AdminRoles.HasAdministrator(u.Roles));
            if (activeAdmins <= 1)
            {
                return new(RbacMutationStatus.Forbidden, "Cannot remove the last active Administrator.");
            }
        }

        var existing = await ctx.UserRoles.Where(ur => ur.UserId == targetUserId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var beforeCsv = user.Roles;
        ctx.UserRoles.RemoveRange(existing);
        foreach (var rid in roles.Select(r => r.Id).Distinct())
        {
            ctx.UserRoles.Add(new AdminUserRole { UserId = targetUserId, RoleId = rid });
        }

        user.Roles = string.Join(',', roles.Select(r => r.Name));
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        AddAudit(ctx, actorId, actorName, "rbac_user_roles", new { targetUserId, user.LoginName, before = beforeCsv, after = user.Roles });
        await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await CommitAsync(tx, cancellationToken).ConfigureAwait(false);
        return new(RbacMutationStatus.Succeeded);
    }

    /// <inheritdoc />
    public async ValueTask<RbacMutationResult> AssignKeyRolesAsync(
        Guid keyId,
        IReadOnlyList<Guid> roleIds,
        string actorId,
        string actorName,
        bool actorIsAdmin,
        IReadOnlyDictionary<string, AdminPermissionLevel> actorPermissions,
        CancellationToken cancellationToken = default)
    {
        await using var ctx = this._contextFactory();
        await using var tx = await BeginSerializableAsync(ctx, cancellationToken).ConfigureAwait(false);
        var key = await ctx.ApiKeys.FirstOrDefaultAsync(k => k.Id == keyId, cancellationToken).ConfigureAwait(false);
        if (key is null)
        {
            return new(RbacMutationStatus.NotFound, "API key not found.");
        }

        var roles = await ctx.Roles.Where(r => roleIds.Contains(r.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (!actorIsAdmin)
        {
            var grants = await ctx.RoleGrants.Where(g => roleIds.Contains(g.RoleId)).ToListAsync(cancellationToken).ConfigureAwait(false);
            var map = grants.GroupBy(g => g.PermissionId).ToDictionary(g => g.Key, g => g.Max(x => x.Level));
            if (ExceedsPermissions(map, actorPermissions))
            {
                return new(RbacMutationStatus.Forbidden, "You cannot assign roles with permissions you do not hold.");
            }
        }

        var existing = await ctx.KeyRoles.Where(kr => kr.KeyId == keyId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var beforeCsv = key.Roles;
        ctx.KeyRoles.RemoveRange(existing);
        foreach (var rid in roles.Select(r => r.Id).Distinct())
        {
            ctx.KeyRoles.Add(new AdminKeyRole { KeyId = keyId, RoleId = rid });
        }

        key.Roles = string.Join(',', roles.Select(r => r.Name));
        AddAudit(ctx, actorId, actorName, "rbac_key_roles", new { keyId, key.Name, before = beforeCsv, after = key.Roles });
        await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await CommitAsync(tx, cancellationToken).ConfigureAwait(false);
        return new(RbacMutationStatus.Succeeded);
    }

    private static bool ExceedsPermissions(
        IReadOnlyDictionary<string, AdminPermissionLevel> requested,
        IReadOnlyDictionary<string, AdminPermissionLevel> held) =>
        requested.Any(kv => kv.Value > held.GetValueOrDefault(kv.Key, AdminPermissionLevel.None));

    private static void AddAudit(AdminPanelContext ctx, string actorId, string actorName, string operation, object details)
    {
        var now = DateTime.UtcNow;
        ctx.AdminAuditEntries.Add(new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = now,
            CompletedAt = now,
            PrincipalId = actorId,
            PrincipalName = actorName,
            Frontend = "panel",
            Operation = operation,
            ArgumentsJson = JsonSerializer.Serialize(details),
            ResultJson = "{\"status\":\"Succeeded\"}",
            Outcome = "Succeeded",
        });
    }

    private static async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction?> BeginSerializableAsync(AdminPanelContext ctx, CancellationToken cancellationToken)
    {
        if (!ctx.Database.IsNpgsql())
        {
            return null;
        }

        var tx = await ctx.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        await ctx.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(728391045)", cancellationToken).ConfigureAwait(false);
        return tx;
    }

    private static Task CommitAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? tx, CancellationToken cancellationToken) =>
        tx is null ? Task.CompletedTask : tx.CommitAsync(cancellationToken);
}
