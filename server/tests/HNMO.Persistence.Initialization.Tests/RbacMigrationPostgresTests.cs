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
        var opPerms = AdminPermissionRegistry.FromCsvRoles(AdminRoles.Operator);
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
    }
}
