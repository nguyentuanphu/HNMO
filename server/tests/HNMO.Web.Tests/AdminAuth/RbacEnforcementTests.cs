// <copyright file="RbacEnforcementTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Security.Claims;
using System.Threading;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Enforcement tests for <c>i128</c>: delegation limits, atomic audit rows,
/// security-stamp invalidation on role revocation, and new-key MCP deny-by-default.
/// </summary>
[TestFixture]
public class RbacEnforcementTests
{
    /// <summary>New API keys deny MCP tools by default; legacy empty-allowlist keys keep all tools.</summary>
    [Test]
    public void NewKeysDenyMcpByDefaultWhileLegacyEmptyKeepsAll()
    {
        Assert.That(AdminToolGroups.Allows(string.Empty, "server_status"), Is.True);
        Assert.That(AdminToolGroups.Allows(null, "server_status"), Is.True);
        Assert.That(AdminToolGroups.Allows(AdminToolGroups.DenyAllSentinel, "server_status"), Is.False);
        Assert.That(AdminToolGroups.IsValid(AdminToolGroups.DenyAllSentinel), Is.True);
    }

    /// <summary>Executor <see cref="AdminOperationExecutor.RequirePermissionAsync"/> enforces granular category levels.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ExecutorRequirePermissionEnforcesLevelAsync()
    {
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AdminActor("u1", "op", "panel", [AdminRoles.Operator]));
        var executor = new AdminOperationExecutor(caller.Object, Mock.Of<IAdminAuditRepository>(), new AdminWriteSettings { ReadOnly = false }, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings());

        await executor.RequirePermissionAsync(AdminPermissionRegistry.Server, AdminPermissionLevel.Change, CancellationToken.None).ConfigureAwait(false);
        await executor.RequirePermissionAsync(AdminPermissionRegistry.Economy, AdminPermissionLevel.View, CancellationToken.None).ConfigureAwait(false);

        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await executor.RequirePermissionAsync(AdminPermissionRegistry.CashShop, AdminPermissionLevel.Change, CancellationToken.None).ConfigureAwait(false));
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await executor.RequirePermissionAsync(AdminPermissionRegistry.Team, AdminPermissionLevel.View, CancellationToken.None).ConfigureAwait(false));
    }

    /// <summary>Revoking a role bumps the user's security stamp so cookie/circuit revalidation fails on the next request.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task RevokedRoleStopsWorkingOnNextRequestAsync()
    {
        var user = new AdminUser { Id = Guid.NewGuid(), LoginName = "mod1", NormalizedLoginName = "MOD1", Roles = AdminRoles.Operator, SecurityStamp = "stamp-before" };
        var repo = new InMemoryAdminUserRepository();
        await repo.AddAsync(user).ConfigureAwait(false);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions();
        services.AddDataProtection();
        services.AddSingleton<IPasswordHasher<AdminUser>, PasswordHasher<AdminUser>>();
        services.AddSingleton<AdminUserSecretProtector>();
        services.AddSingleton<BootstrapAdminUserProvider>();
        services.AddSingleton<IAdminUserRepository>(repo);
        using var provider = services.BuildServiceProvider();
        var validator = new AdminPrincipalValidator(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<AdminPrincipalValidator>.Instance)
        {
            CacheDuration = TimeSpan.Zero,
        };

        var principal = new ClaimsPrincipal(new ClaimsIdentity(AdminLoginService.CreateClaims(user, false), "Cookies"));

        var (beforeStatus, _) = await validator.ValidateAsync(principal).ConfigureAwait(false);
        Assert.That(beforeStatus, Is.EqualTo(AdminPrincipalStatus.Valid));

        var res = await ((IAdminUserRepository)repo).TrySetRoleAsync(user.Id, AdminRoles.Viewer).ConfigureAwait(false);
        Assert.That(res, Is.EqualTo(AdminUserMutationResult.Succeeded));

        var (afterStatus, _) = await validator.ValidateAsync(principal).ConfigureAwait(false);
        Assert.That(afterStatus, Is.EqualTo(AdminPrincipalStatus.Invalid));
    }

    /// <summary>Removing all roles from an API key never falls back to Viewer.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AllRolesRemovedKeyDoesNotGrantViewerAsync()
    {
        var keys = new InMemoryApiKeyRepository();
        var secret = "omu_empty_roles_test_key";
        await keys.AddAsync(new ApiKey
        {
            Id = Guid.NewGuid(),
            Name = "cleared",
            KeyHash = ApiKeyGenerator.Hash(secret),
            KeyPrefix = ApiKeyGenerator.GetVisiblePrefix(secret),
            Roles = string.Empty,
            AllowedToolGroups = AdminToolGroups.DenyAllSentinel,
        }).ConfigureAwait(false);

        var registry = new ApiKeyRegistry(keys);
        var client = await registry.FindAsync(secret).ConfigureAwait(false);
        Assert.That(client, Is.Not.Null);
        Assert.That(client!.Roles, Is.Empty);

        var principal = new ClaimsPrincipal(new ClaimsIdentity(client.CreateClaims(), ApiKeyAuthenticationDefaults.AuthenticationScheme));
        Assert.That(AdminPermissionRegistry.GetPermissions(principal), Is.Empty);
    }

    /// <summary>Custom DB-backed RBAC permissions resolved by <see cref="IAdminRbacService"/> flow through <see cref="ApiKeyRegistry"/> and <see cref="AdminOperationExecutor"/>.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CustomKeyRolePermissionsFlowFromRbacServiceToExecutorAsync()
    {
        var keyId = Guid.NewGuid();
        var secret = "omu_custom_rbac_key_test";
        var keys = new InMemoryApiKeyRepository();
        await keys.AddAsync(new ApiKey
        {
            Id = keyId,
            Name = "custom-cash",
            KeyHash = ApiKeyGenerator.Hash(secret),
            KeyPrefix = ApiKeyGenerator.GetVisiblePrefix(secret),
            Roles = "CustomCashier",
            AllowedToolGroups = "cashshop_*",
        }).ConfigureAwait(false);

        var rbac = new Mock<IAdminRbacService>();
        rbac.Setup(r => r.GetKeyEffectiveStateAsync(keyId, "CustomCashier", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EffectiveRbacState(
                ["CustomCashier"],
                new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal)
                {
                    [AdminPermissionRegistry.CashShop] = AdminPermissionLevel.Change,
                }));

        var registry = new ApiKeyRegistry(keys, rbac.Object);
        var client = await registry.FindAsync(secret).ConfigureAwait(false);
        Assert.That(client, Is.Not.Null);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(client!.CreateClaims(), ApiKeyAuthenticationDefaults.AuthenticationScheme));
        var perms = AdminPermissionRegistry.GetPermissions(principal);
        Assert.That(AdminPermissionRegistry.HasPermission(perms, AdminPermissionRegistry.CashShop, AdminPermissionLevel.Change), Is.True);
        Assert.That(AdminPermissionRegistry.HasPermission(perms, AdminPermissionRegistry.Server, AdminPermissionLevel.View), Is.False);

        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AdminActor(keyId.ToString(), "custom-cash", "api", client.Roles)
            {
                AllowedToolGroups = client.AllowedToolGroups,
                Permissions = perms,
            });
        var executor = new AdminOperationExecutor(caller.Object, Mock.Of<IAdminAuditRepository>(), new AdminWriteSettings { ReadOnly = false }, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings());
        await executor.RequirePermissionAsync(AdminPermissionRegistry.CashShop, AdminPermissionLevel.Change, CancellationToken.None).ConfigureAwait(false);
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await executor.RequirePermissionAsync(AdminPermissionRegistry.Team, AdminPermissionLevel.View, CancellationToken.None).ConfigureAwait(false));
    }

    /// <summary>The rights decide, not the name of a role: taking a right away from a built-in role has an effect.</summary>
    /// <param name="server">The server right.</param>
    /// <param name="players">The players right.</param>
    /// <param name="operation">An operation for operators.</param>
    /// <param name="allowed">Whether it may run.</param>
    [TestCase(AdminPermissionLevel.Change, AdminPermissionLevel.Change, "players_ban", true)]
    [TestCase(AdminPermissionLevel.Change, AdminPermissionLevel.Change, "server_stop", true)]
    [TestCase(AdminPermissionLevel.View, AdminPermissionLevel.View, "server_stop", false)]
    [TestCase(AdminPermissionLevel.Change, AdminPermissionLevel.View, "players_ban", false)]
    [TestCase(AdminPermissionLevel.Change, AdminPermissionLevel.View, "accounts_reset_password", false)]
    [TestCase(AdminPermissionLevel.Change, AdminPermissionLevel.View, "server_stop", true)]
    [TestCase(AdminPermissionLevel.View, AdminPermissionLevel.Change, "server_stop", false)]
    [TestCase(AdminPermissionLevel.View, AdminPermissionLevel.Change, "chat_mute", true)]
    [TestCase(AdminPermissionLevel.None, AdminPermissionLevel.None, "players_disconnect", false)]
    public void TheRightsOfABuiltInRoleDecide(AdminPermissionLevel server, AdminPermissionLevel players, string operation, bool allowed)
    {
        var actor = new AdminActor("u1", "op", "panel", [AdminRoles.Operator, AdminRoles.Viewer])
        {
            Permissions = new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal)
            {
                [AdminPermissionRegistry.Server] = server,
                [AdminPermissionRegistry.Players] = players,
            },
        };
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>())).ReturnsAsync(actor);
        var executor = new AdminOperationExecutor(caller.Object, new InMemoryAdminAuditRepository(), new AdminWriteSettings { ReadOnly = false }, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings());
        var ran = false;

        async Task RunAsync() => await executor.ExecuteAsync(
            AdminRoles.Operator,
            operation,
            new { },
            _ =>
            {
                ran = true;
                return ValueTask.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(false);

        if (allowed)
        {
            Assert.DoesNotThrowAsync(RunAsync);
        }
        else
        {
            Assert.That(Assert.ThrowsAsync<AdminOperationException>(RunAsync)!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));
        }

        Assert.That(ran, Is.EqualTo(allowed));
    }

    /// <summary>The Administrator keeps every operation, and a caller without known rights is judged by the role.</summary>
    [Test]
    public void AdministratorAndCallersWithoutKnownRightsKeepTheirRole()
    {
        var administrator = new AdminActor("a", "a", "panel", [AdminRoles.Administrator]) { Permissions = new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal) };
        var plainOperator = new AdminActor("o", "o", "panel", [AdminRoles.Operator]);
        Assert.Multiple(() =>
        {
            Assert.That(AdminOperationPermissions.AllowsOperation(administrator, AdminRoles.Operator, "players_ban"), Is.True);
            Assert.That(AdminOperationPermissions.AllowsOperation(administrator, AdminRoles.Administrator, "servers.saveSettings"), Is.True);
            Assert.That(AdminOperationPermissions.AllowsOperation(plainOperator, AdminRoles.Operator, "players_ban"), Is.True);
            Assert.That(AdminOperationPermissions.AllowsOperation(plainOperator, AdminRoles.Administrator, "servers.saveSettings"), Is.False);
        });
    }

    /// <summary>Validator defaults to zero cache duration so revocations take effect immediately.</summary>
    [Test]
    public void ValidatorCacheDurationDefaultsToZero()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var validator = new AdminPrincipalValidator(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<AdminPrincipalValidator>.Instance);
        Assert.That(validator.CacheDuration, Is.EqualTo(TimeSpan.Zero));
    }
}
