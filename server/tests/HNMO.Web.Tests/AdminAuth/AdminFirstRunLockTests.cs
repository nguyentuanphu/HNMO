// <copyright file="AdminFirstRunLockTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Security.Claims;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>
/// Verifies that on a fresh install (no admin user yet), the admin panel stays locked unless
/// running in in-memory demo mode.
/// </summary>
[TestFixture]
public sealed class AdminFirstRunLockTests
{
    /// <summary>
    /// On a fresh install before the host account exists, an unauthenticated request is refused.
    /// </summary>
    [Test]
    public async Task FreshInstallDeniesAnonymousAccessBeforeHostAccountExistsAsync()
    {
        var handler = CreateHandler(isDemo: false);
        var requirement = new AdminAccessRequirement();
        var context = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(new ClaimsIdentity()), null);

        await handler.HandleAsync(context).ConfigureAwait(false);

        Assert.That(context.HasSucceeded, Is.False);
    }

    /// <summary>
    /// In-memory demo mode still allows anonymous access when no admin user exists.
    /// </summary>
    [Test]
    public async Task DemoModeAllowsAnonymousAccessBeforeHostAccountExistsAsync()
    {
        var handler = CreateHandler(isDemo: true);
        var requirement = new AdminAccessRequirement();
        var context = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(new ClaimsIdentity()), null);

        await handler.HandleAsync(context).ConfigureAwait(false);

        Assert.That(context.HasSucceeded, Is.True);
    }

    private static AdminAccessRequirementHandler CreateHandler(bool isDemo)
    {
        var bootstrap = new BootstrapAdminUserProvider(
            Options.Create(new AdminPanelAuthOptions()),
            new PasswordHasher<AdminUser>(),
            new AdminUserSecretProtector(new EphemeralDataProtectionProvider(), NullLogger<AdminUserSecretProtector>.Instance),
            NullLogger<BootstrapAdminUserProvider>.Instance);
        var availability = new AdminUserAvailabilityService(new InMemoryAdminUserRepository(), bootstrap);
        return new AdminAccessRequirementHandler(availability, new AdminAuditSettings { IsDemo = isDemo });
    }
}
