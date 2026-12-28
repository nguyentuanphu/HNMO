// <copyright file="AdminRbacMigration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.AdminAuth;

using System.Threading;
using HNMO.Persistence.AdminAuth;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// Ensures the <c>admin</c> RBAC tables (<c>Role</c>, <c>RoleGrant</c>, <c>UserRole</c>, <c>KeyRole</c>)
/// exist and idempotently imports legacy CSV roles from <see cref="AdminUser"/> and <see cref="ApiKey"/>.
/// </summary>
public static class AdminRbacMigration
{
    /// <summary>DDL for the <c>admin</c> RBAC tables (<c>Role</c>, <c>RoleGrant</c>, <c>UserRole</c>, <c>KeyRole</c>).</summary>
    internal const string SchemaSql = """
        CREATE SCHEMA IF NOT EXISTS admin;
        CREATE TABLE IF NOT EXISTS admin."Role" (
            "Id" uuid PRIMARY KEY,
            "Name" character varying(64) NOT NULL,
            "Description" character varying(256) NOT NULL DEFAULT '',
            "IsBuiltIn" boolean NOT NULL DEFAULT false,
            "CreatedAt" timestamp with time zone NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_Role_Name" ON admin."Role" ("Name");
        CREATE TABLE IF NOT EXISTS admin."RoleGrant" (
            "RoleId" uuid NOT NULL REFERENCES admin."Role"("Id") ON DELETE CASCADE,
            "PermissionId" character varying(64) NOT NULL,
            "Level" integer NOT NULL,
            PRIMARY KEY ("RoleId", "PermissionId")
        );
        CREATE TABLE IF NOT EXISTS admin."UserRole" (
            "UserId" uuid NOT NULL,
            "RoleId" uuid NOT NULL REFERENCES admin."Role"("Id") ON DELETE CASCADE,
            PRIMARY KEY ("UserId", "RoleId")
        );
        CREATE TABLE IF NOT EXISTS admin."KeyRole" (
            "KeyId" uuid NOT NULL,
            "RoleId" uuid NOT NULL REFERENCES admin."Role"("Id") ON DELETE CASCADE,
            PRIMARY KEY ("KeyId", "RoleId")
        );
        """;

    /// <summary>Creates the RBAC tables if missing, seeds built-in roles, and imports legacy CSV roles once.</summary>
    /// <param name="context">The admin panel database context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public static async Task EnsureReadyAndMigratedAsync(AdminPanelContext context, CancellationToken cancellationToken = default)
    {
        if (context.Database.IsNpgsql())
        {
            var connString = context.Database.GetConnectionString();
            var tablesReady = false;
            if (!string.IsNullOrWhiteSpace(connString))
            {
                await using var probeConn = new Npgsql.NpgsqlConnection(connString);
                await probeConn.OpenAsync(cancellationToken).ConfigureAwait(false);
                tablesReady = await PostgresBootstrap.AreTablesPresentAsync(
                    probeConn,
                    cancellationToken,
                    "admin.\"Role\"",
                    "admin.\"RoleGrant\"",
                    "admin.\"UserRole\"",
                    "admin.\"KeyRole\"").ConfigureAwait(false);
            }

            if (!tablesReady)
            {
                await context.Database.ExecuteSqlRawAsync(SchemaSql, cancellationToken).ConfigureAwait(false);
            }
        }

        await SeedAndMigrateDataAsync(context, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Idempotently seeds built-in roles and imports CSV user/key roles on any EF context (PostgreSQL or InMemory).</summary>
    /// <param name="context">The context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public static async Task SeedAndMigrateDataAsync(AdminPanelContext context, CancellationToken cancellationToken = default)
    {
        var existingRoles = await context.Roles.ToListAsync(cancellationToken).ConfigureAwait(false);
        var byName = existingRoles.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;

        foreach (var (roleName, grants) in AdminPermissionRegistry.BuiltInRoleGrants)
        {
            if (!byName.TryGetValue(roleName, out var role))
            {
                role = new AdminRbacRole
                {
                    Id = Guid.NewGuid(),
                    Name = roleName,
                    Description = $"Built-in {roleName} role",
                    IsBuiltIn = true,
                    CreatedAt = now,
                };
                context.Roles.Add(role);
                byName[roleName] = role;

                // Seed built-in grants only when the role is first created so removed grants are not re-seeded after restart.
                foreach (var (permId, level) in grants)
                {
                    context.RoleGrants.Add(new AdminRoleGrant { RoleId = role.Id, PermissionId = permId, Level = level });
                }
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var users = await context.AdminUsers.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var existingUserRoles = (await context.UserRoles.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(ur => (ur.UserId, ur.RoleId))
            .ToHashSet();
        foreach (var user in users)
        {
            foreach (var roleName in SplitRoles(user.Roles))
            {
                if (byName.TryGetValue(roleName, out var role) && existingUserRoles.Add((user.Id, role.Id)))
                {
                    context.UserRoles.Add(new AdminUserRole { UserId = user.Id, RoleId = role.Id });
                }
            }
        }

        var keys = await context.ApiKeys.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var existingKeyRoles = (await context.KeyRoles.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(kr => (kr.KeyId, kr.RoleId))
            .ToHashSet();
        foreach (var key in keys)
        {
            foreach (var roleName in SplitRoles(key.Roles))
            {
                if (byName.TryGetValue(roleName, out var role) && existingKeyRoles.Add((key.Id, role.Id)))
                {
                    context.KeyRoles.Add(new AdminKeyRole { KeyId = key.Id, RoleId = role.Id });
                }
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static IEnumerable<string> SplitRoles(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
