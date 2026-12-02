// <copyright file="RbacMigrationPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Real PostgreSQL test verifying that upgrading from a 1.0.2 <c>admin</c> fixture preserves
/// every user's and API key's access, hashes, 2FA, and MCP allowlists idempotently.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class RbacMigrationPostgresTests
{
    /// <summary>Migrates legacy CSV roles to RBAC tables idempotently on PostgreSQL.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task UpgradeFrom102FixturePreservesAccessIdempotentlyAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using (await provider.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
        }

        var repo = new AdminUserRepository(new SetupService(provider, new HNMO.PlugIns.PlugInManager(null, NullLoggerFactory.Instance, null, null)), NullLogger<AdminUserRepository>.Instance);
        await repo.EnsureStorageAsync().ConfigureAwait(false);

        var userId = Guid.NewGuid();
        var keyId = Guid.NewGuid();
        await using (var ctx = new AdminPanelContext())
        {
            ctx.AdminUsers.Add(new AdminUser
            {
                Id = userId,
                LoginName = "legacy-op",
                NormalizedLoginName = "LEGACY-OP",
                PasswordHash = "bcrypt-hash-1",
                IsTwoFactorEnabled = true,
                ProtectedAuthenticatorKey = "totp-key-1",
                SecurityStamp = "stamp-1",
                Roles = $"{AdminRoles.Operator},{AdminRoles.CashShop}",
            });
            ctx.ApiKeys.Add(new ApiKey
            {
                Id = keyId,
                Name = "website",
                KeyHash = "hash-1",
                KeyPrefix = "hnmo_1",
                Roles = $"{AdminRoles.Operator},{AdminRoles.CashShop}",
                AllowedToolGroups = string.Empty,
                CreatedAt = DateTime.UtcNow,
            });
            await ctx.SaveChangesAsync().ConfigureAwait(false);

            await AdminRbacMigration.EnsureReadyAndMigratedAsync(ctx).ConfigureAwait(false);
            await AdminRbacMigration.EnsureReadyAndMigratedAsync(ctx).ConfigureAwait(false);
        }

        await using var verify = new AdminPanelContext();
        var userRoles = await verify.UserRoles.Where(ur => ur.UserId == userId).ToListAsync().ConfigureAwait(false);
        var keyRoles = await verify.KeyRoles.Where(kr => kr.KeyId == keyId).ToListAsync().ConfigureAwait(false);
        Assert.That(userRoles, Has.Count.EqualTo(2));
        Assert.That(keyRoles, Has.Count.EqualTo(2));

        var preservedUser = await verify.AdminUsers.SingleAsync(u => u.Id == userId).ConfigureAwait(false);
        Assert.That(preservedUser.PasswordHash, Is.EqualTo("bcrypt-hash-1"));
        Assert.That(preservedUser.IsTwoFactorEnabled, Is.True);
        var preservedKey = await verify.ApiKeys.SingleAsync(k => k.Id == keyId).ConfigureAwait(false);
        Assert.That(preservedKey.AllowedToolGroups, Is.EqualTo(string.Empty));

        // Verify delegation bounds and atomic AdminAuditEntry on PostgreSQL.
        var rbacService = new AdminRbacService();
        var opPerms = new Dictionary<string, AdminPermissionLevel>(AdminPermissionRegistry.FromCsvRoles(AdminRoles.Operator), StringComparer.Ordinal)
        {
            [AdminPermissionRegistry.Team] = AdminPermissionLevel.Change,
        };
        var overreach = await rbacService.CreateRoleAsync(
            "Escalated",
            "Tries to grant CashShop",
            new Dictionary<string, AdminPermissionLevel> { [AdminPermissionRegistry.CashShop] = AdminPermissionLevel.Change },
            userId.ToString(),
            "legacy-op",
            actorIsAdmin: false,
            opPerms).ConfigureAwait(false);
        Assert.That(overreach.Status, Is.EqualTo(RbacMutationStatus.Forbidden));

        var allowed = await rbacService.CreateRoleAsync(
            "ServerHelper",
            "Server view only",
            new Dictionary<string, AdminPermissionLevel> { [AdminPermissionRegistry.Server] = AdminPermissionLevel.View },
            userId.ToString(),
            "legacy-op",
            actorIsAdmin: false,
            opPerms).ConfigureAwait(false);
        Assert.That(allowed.Status, Is.EqualTo(RbacMutationStatus.Succeeded));

        var selfEdit = await rbacService.AssignUserRolesAsync(
            userId,
            [allowed.RoleId!.Value],
            userId.ToString(),
            "legacy-op",
            actorIsAdmin: false,
            opPerms).ConfigureAwait(false);
        Assert.That(selfEdit.Status, Is.EqualTo(RbacMutationStatus.Forbidden));
        Assert.That(await verify.AdminAuditEntries.CountAsync(e => e.Operation == "rbac_role_create").ConfigureAwait(false), Is.EqualTo(1));

        // Verify custom role runtime resolution for user & key, and that removing all roles never grants Viewer.
        var assignKey = await rbacService.AssignKeyRolesAsync(
            keyId,
            [allowed.RoleId!.Value],
            userId.ToString(),
            "legacy-op",
            actorIsAdmin: true,
            opPerms).ConfigureAwait(false);
        Assert.That(assignKey.Status, Is.EqualTo(RbacMutationStatus.Succeeded));

        var keyState = await rbacService.GetKeyEffectiveStateAsync(keyId).ConfigureAwait(false);
        Assert.That(keyState.Permissions.GetValueOrDefault(AdminPermissionRegistry.Server, AdminPermissionLevel.None), Is.EqualTo(AdminPermissionLevel.View));
        Assert.That(keyState.Permissions.GetValueOrDefault(AdminPermissionRegistry.CashShop, AdminPermissionLevel.None), Is.EqualTo(AdminPermissionLevel.None));

        var clearKey = await rbacService.AssignKeyRolesAsync(
            keyId,
            [],
            userId.ToString(),
            "legacy-op",
            actorIsAdmin: true,
            opPerms).ConfigureAwait(false);
        Assert.That(clearKey.Status, Is.EqualTo(RbacMutationStatus.Succeeded));
        var clearedKeyState = await rbacService.GetKeyEffectiveStateAsync(keyId).ConfigureAwait(false);
        Assert.That(clearedKeyState.Roles, Is.Empty);
        Assert.That(clearedKeyState.Permissions, Is.Empty);

        // Verify removed grant on a built-in role is not re-seeded after restart.
        var viewerRole = await verify.Roles.SingleAsync(r => r.Name == AdminRoles.Viewer).ConfigureAwait(false);
        var removeViewerEconomy = await rbacService.UpdateRoleGrantsAsync(
            viewerRole.Id,
            new Dictionary<string, AdminPermissionLevel>
            {
                [AdminPermissionRegistry.Server] = AdminPermissionLevel.View,
                [AdminPermissionRegistry.Players] = AdminPermissionLevel.View,
                [AdminPermissionRegistry.Logs] = AdminPermissionLevel.View,
            },
            userId.ToString(),
            "admin",
            actorIsAdmin: true,
            AdminPermissionRegistry.FromCsvRoles(AdminRoles.Administrator)).ConfigureAwait(false);
        Assert.That(removeViewerEconomy.Status, Is.EqualTo(RbacMutationStatus.Succeeded));
        await AdminRbacMigration.EnsureReadyAndMigratedAsync(verify).ConfigureAwait(false);
        var viewerGrantsAfterRestart = await verify.RoleGrants.Where(g => g.RoleId == viewerRole.Id).ToListAsync().ConfigureAwait(false);
        Assert.That(viewerGrantsAfterRestart.Any(g => g.PermissionId == AdminPermissionRegistry.Economy), Is.False);

        // Verify Administrator change requires re-auth and non-admin cannot edit a held role.
        var adminRole = await verify.Roles.SingleAsync(r => r.Name == AdminRoles.Administrator).ConfigureAwait(false);
        var noReauth = await rbacService.AssignUserRolesAsync(
            userId,
            [adminRole.Id],
            Guid.NewGuid().ToString(),
            "admin",
            actorIsAdmin: true,
            AdminPermissionRegistry.FromCsvRoles(AdminRoles.Administrator),
            adminChangeAuthorized: false).ConfigureAwait(false);
        Assert.That(noReauth.Status, Is.EqualTo(RbacMutationStatus.Forbidden));

        await rbacService.AssignUserRolesAsync(
            userId,
            [allowed.RoleId!.Value],
            Guid.NewGuid().ToString(),
            "admin",
            actorIsAdmin: true,
            AdminPermissionRegistry.FromCsvRoles(AdminRoles.Administrator)).ConfigureAwait(false);
        var selfRoleEdit = await rbacService.UpdateRoleGrantsAsync(
            allowed.RoleId!.Value,
            new Dictionary<string, AdminPermissionLevel> { [AdminPermissionRegistry.Server] = AdminPermissionLevel.Change },
            userId.ToString(),
            "legacy-op",
            actorIsAdmin: false,
            opPerms).ConfigureAwait(false);
        Assert.That(selfRoleEdit.Status, Is.EqualTo(RbacMutationStatus.Forbidden));
    }

    /// <summary>Concurrent last-Administrator demotions/deletes across RBAC and legacy repository never leave zero active Administrators.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ConcurrentLastAdministratorRacesKeepOneActiveAdminAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using (await provider.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
        }

        var repo = new AdminUserRepository(new SetupService(provider, new HNMO.PlugIns.PlugInManager(null, NullLoggerFactory.Instance, null, null)), NullLogger<AdminUserRepository>.Instance);
        await repo.EnsureStorageAsync().ConfigureAwait(false);

        var admin1 = new AdminUser { Id = Guid.NewGuid(), LoginName = "admin-race-1", NormalizedLoginName = "ADMIN-RACE-1", Roles = AdminRoles.Administrator, SecurityStamp = "s1" };
        var admin2 = new AdminUser { Id = Guid.NewGuid(), LoginName = "admin-race-2", NormalizedLoginName = "ADMIN-RACE-2", Roles = AdminRoles.Administrator, SecurityStamp = "s2" };
        await ((IAdminUserRepository)repo).AddAsync(admin1).ConfigureAwait(false);
        await ((IAdminUserRepository)repo).AddAsync(admin2).ConfigureAwait(false);

        await using (var ctx = new AdminPanelContext())
        {
            await AdminRbacMigration.EnsureReadyAndMigratedAsync(ctx).ConfigureAwait(false);
        }

        var viewerRoleId = Guid.Empty;
        await using (var ctx = new AdminPanelContext())
        {
            viewerRoleId = (await ctx.Roles.SingleAsync(r => r.Name == AdminRoles.Viewer).ConfigureAwait(false)).Id;
        }

        var rbacService = new AdminRbacService();
        var adminPerms = AdminPermissionRegistry.FromCsvRoles(AdminRoles.Administrator);
        var tasks = new Task[]
        {
            rbacService.AssignUserRolesAsync(admin1.Id, [viewerRoleId], admin2.Id.ToString(), "admin-race-2", true, adminPerms, adminChangeAuthorized: true).AsTask(),
            rbacService.AssignUserRolesAsync(admin2.Id, [viewerRoleId], admin1.Id.ToString(), "admin-race-1", true, adminPerms, adminChangeAuthorized: true).AsTask(),
            ((IAdminUserRepository)repo).TrySetRoleAsync(admin1.Id, AdminRoles.Viewer).AsTask(),
            ((IAdminUserRepository)repo).TryDeleteAsync(admin2.Id, admin1.Id).AsTask(),
        };
        await Task.WhenAll(tasks).ConfigureAwait(false);

        await using var check = new AdminPanelContext();
        var activeAdmins = await check.AdminUsers.AsNoTracking().CountAsync(u => !u.IsDisabled && u.Roles.Contains(AdminRoles.Administrator)).ConfigureAwait(false);
        Assert.That(activeAdmins, Is.GreaterThanOrEqualTo(1));
    }

    /// <summary>An audit insert failure inside the PostgreSQL transaction rolls back the RBAC mutation.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AuditFailureRollsBackRbacMutationAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using (await provider.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
        }

        var repo = new AdminUserRepository(new SetupService(provider, new HNMO.PlugIns.PlugInManager(null, NullLoggerFactory.Instance, null, null)), NullLogger<AdminUserRepository>.Instance);
        await repo.EnsureStorageAsync().ConfigureAwait(false);
        await using (var ctx = new AdminPanelContext())
        {
            await AdminRbacMigration.EnsureReadyAndMigratedAsync(ctx).ConfigureAwait(false);
            await ctx.Database.ExecuteSqlRawAsync(
                """
                CREATE OR REPLACE FUNCTION admin.fail_audit_insert() RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'simulated audit failure';
                END;
                $$ LANGUAGE plpgsql;
                CREATE TRIGGER trg_fail_audit_insert
                BEFORE INSERT ON admin."AdminAuditEntry"
                FOR EACH ROW EXECUTE FUNCTION admin.fail_audit_insert();
                """).ConfigureAwait(false);
        }

        try
        {
            var rbacService = new AdminRbacService();
            Assert.CatchAsync<Exception>(async () => await rbacService.CreateRoleAsync(
                "RolledBackRole",
                "Should roll back",
                new Dictionary<string, AdminPermissionLevel> { [AdminPermissionRegistry.Server] = AdminPermissionLevel.View },
                Guid.NewGuid().ToString(),
                "admin",
                actorIsAdmin: true,
                AdminPermissionRegistry.FromCsvRoles(AdminRoles.Administrator)).ConfigureAwait(false));

            await using var verify = new AdminPanelContext();
            Assert.That(await verify.Roles.AnyAsync(r => r.Name == "RolledBackRole").ConfigureAwait(false), Is.False);
        }
        finally
        {
            await using var cleanup = new AdminPanelContext();
            await cleanup.Database.ExecuteSqlRawAsync(
                """
                DROP TRIGGER IF EXISTS trg_fail_audit_insert ON admin."AdminAuditEntry";
                DROP FUNCTION IF EXISTS admin.fail_audit_insert();
                """).ConfigureAwait(false);
        }
    }
}
