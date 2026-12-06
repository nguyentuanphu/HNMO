// <copyright file="AdminSecurityBugTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.IO;
using System.Security.Claims;
using System.Threading;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// Regression tests for the 4 Admin security fixes (fail-closed revalidation, last-admin demote/delete,
/// self-delete block, and read-only gated <see cref="WorldsOperations.GetWorldsAsync"/>).
/// </summary>
[TestFixture]
public class AdminSecurityBugTests
{
    /// <summary>When the database throws during revalidation, the validator must fail closed (Invalid).</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PrincipalValidatorFailsClosedWhenDatabaseThrowsAsync()
    {
        var repo = new Mock<IAdminUserRepository>();
        repo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database unreachable"));

        var services = new ServiceCollection();
        services.AddSingleton(repo.Object);
        using var provider = services.BuildServiceProvider();

        var validator = new AdminPrincipalValidator(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<AdminPrincipalValidator>.Instance);
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new Claim(AdminAuthenticationDefaults.SecurityStampClaimType, "stamp-1"),
                new Claim(ClaimTypes.Role, AdminRoles.Administrator),
            ],
            "Cookies");
        var principal = new ClaimsPrincipal(identity);

        var (status, user) = await validator.ValidateAsync(principal).ConfigureAwait(false);
        Assert.That(status, Is.EqualTo(AdminPrincipalStatus.Invalid));
        Assert.That(user, Is.Null);
    }

    /// <summary>The last active Administrator cannot be demoted or deleted, even when Viewers exist.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LastAdministratorCannotBeDemotedOrDeletedAsync()
    {
        var admin = new AdminUser { Id = Guid.NewGuid(), LoginName = "owner", NormalizedLoginName = "OWNER", Roles = AdminRoles.Administrator, SecurityStamp = "s1" };
        var viewer = new AdminUser { Id = Guid.NewGuid(), LoginName = "viewer", NormalizedLoginName = "VIEWER", Roles = AdminRoles.Viewer, SecurityStamp = "s2" };
        var repo = new InMemoryAdminUserRepository();
        await repo.AddAsync(admin).ConfigureAwait(false);
        await repo.AddAsync(viewer).ConfigureAwait(false);

        var service = CreateUserManagementService(repo, actingUserId: admin.Id);
        await service.SetRoleAsync(admin, AdminRoles.Viewer).ConfigureAwait(false);
        Assert.That((await repo.GetByIdAsync(admin.Id).ConfigureAwait(false))!.Roles, Is.EqualTo(AdminRoles.Administrator));

        var deleted = await service.DeleteAsync(admin).ConfigureAwait(false);
        Assert.That(deleted, Is.False);
        Assert.That(await repo.GetByIdAsync(admin.Id).ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>An Administrator cannot delete their own account even when another Administrator exists.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AdministratorCannotDeleteSelfAsync()
    {
        var admin1 = new AdminUser { Id = Guid.NewGuid(), LoginName = "admin1", NormalizedLoginName = "ADMIN1", Roles = AdminRoles.Administrator, SecurityStamp = "s1" };
        var admin2 = new AdminUser { Id = Guid.NewGuid(), LoginName = "admin2", NormalizedLoginName = "ADMIN2", Roles = AdminRoles.Administrator, SecurityStamp = "s2" };
        var repo = new InMemoryAdminUserRepository();
        await repo.AddAsync(admin1).ConfigureAwait(false);
        await repo.AddAsync(admin2).ConfigureAwait(false);

        var service = CreateUserManagementService(repo, actingUserId: admin1.Id);
        Assert.That(await service.DeleteAsync(admin1).ConfigureAwait(false), Is.False);
        Assert.That(await repo.GetByIdAsync(admin1.Id).ConfigureAwait(false), Is.Not.Null);

        Assert.That(await service.DeleteAsync(admin2).ConfigureAwait(false), Is.True);
        Assert.That(await repo.GetByIdAsync(admin2.Id).ConfigureAwait(false), Is.Null);
    }

    /// <summary><see cref="WorldsOperations.GetWorldsAsync"/> requires Viewer role and does not write a default world on read.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task GetWorldsAsyncRequiresViewerAndDoesNotWriteDefaultWorldAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"worlds-sec-{Guid.NewGuid():N}.json");
        try
        {
            var registry = new WorldRegistryService(tempFile);
            var serverProvider = new Mock<HNMO.Interfaces.IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns(Array.Empty<HNMO.Interfaces.IManageableServer>());

            var anonCaller = new Mock<IAdminOperationContext>();
            anonCaller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AdminActor("anon", "anon", "panel", Array.Empty<string>()));

            var audit = new Mock<IAdminAuditRepository>();
            var anonExecutor = new AdminOperationExecutor(anonCaller.Object, audit.Object, new AdminWriteSettings { ReadOnly = false }, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings());
            var anonOps = new WorldsOperations(registry, serverProvider.Object, new InMemoryPersistenceContextProvider(), anonExecutor);

            Assert.ThrowsAsync<AdminOperationException>(async () => await anonOps.GetWorldsAsync().ConfigureAwait(false));
            Assert.That(registry.GetWorlds(), Is.Empty);

            var viewerCaller = new Mock<IAdminOperationContext>();
            viewerCaller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AdminActor("viewer", "viewer", "panel", [AdminRoles.Viewer]));
            var viewerExecutor = new AdminOperationExecutor(viewerCaller.Object, audit.Object, new AdminWriteSettings { ReadOnly = false }, NullLogger<AdminOperationExecutor>.Instance, new AdminAuditSettings());
            var viewerOps = new WorldsOperations(registry, serverProvider.Object, new InMemoryPersistenceContextProvider(), viewerExecutor);

            var worlds = await viewerOps.GetWorldsAsync().ConfigureAwait(false);
            Assert.That(worlds, Is.Empty);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    private static AdminUserManagementService CreateUserManagementService(IAdminUserRepository repo, Guid actingUserId)
    {
        var availability = new AdminUserAvailabilityService(repo, null!);
        var modal = new Mock<IModalService>();
        var toast = new Mock<IToastService>();
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actingUserId.ToString())], "Cookies")),
        };
        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        return new AdminUserManagementService(null!, repo, null!, availability, modal.Object, toast.Object, null!, accessor);
    }
}
