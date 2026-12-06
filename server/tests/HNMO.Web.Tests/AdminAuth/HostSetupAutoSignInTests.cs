// <copyright file="HostSetupAutoSignInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Security.Claims;
using System.Threading;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

/// <summary>
/// The one-time sign-in after the first host account (/api/host-setup/auto-signin) must give a cookie which the
/// admin panel's revalidation keeps; before, it had no security stamp and the owner landed on /login.
/// </summary>
[TestFixture]
public class HostSetupAutoSignInTests
{
    /// <summary>The auto sign-in principal carries the user's id, name, roles and security stamp.</summary>
    [Test]
    public void TheAutoSignInPrincipalHasTheClaimsOfAPasswordLogin()
    {
        var user = NewOwner();

        var principal = HostSetupEndpoints.CreateAutoSignInPrincipal(user);

        Assert.That(principal.Identity?.IsAuthenticated, Is.True);
        Assert.That(principal.FindFirstValue(ClaimTypes.NameIdentifier), Is.EqualTo(user.Id.ToString()));
        Assert.That(principal.Identity!.Name, Is.EqualTo("admin"));
        Assert.That(principal.FindFirstValue(AdminAuthenticationDefaults.SecurityStampClaimType), Is.EqualTo(user.SecurityStamp));
        Assert.That(principal.IsInRole(AdminRoles.Administrator), Is.True);
    }

    /// <summary>The cookie's revalidation keeps the auto sign-in principal (it rejected it before).</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheCookieRevalidationKeepsTheAutoSignInAsync()
    {
        var user = NewOwner();
        var repo = new Mock<IAdminUserRepository>();
        repo.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var services = new ServiceCollection();
        services.AddSingleton(repo.Object);
        services.AddSingleton(new BootstrapAdminUserProvider(
            Options.Create(new AdminPanelAuthOptions()),
            new PasswordHasher<AdminUser>(),
            new AdminUserSecretProtector(new EphemeralDataProtectionProvider(), NullLogger<AdminUserSecretProtector>.Instance),
            NullLogger<BootstrapAdminUserProvider>.Instance));
        using var provider = services.BuildServiceProvider();
        var validator = new AdminPrincipalValidator(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<AdminPrincipalValidator>.Instance);

        var (status, validated) = await validator.ValidateAsync(HostSetupEndpoints.CreateAutoSignInPrincipal(user)).ConfigureAwait(false);

        Assert.That(status, Is.EqualTo(AdminPrincipalStatus.Valid));
        Assert.That(validated?.Id, Is.EqualTo(user.Id));
    }

    private static AdminUser NewOwner() => new()
    {
        Id = Guid.NewGuid(),
        LoginName = "admin",
        NormalizedLoginName = "ADMIN",
        Roles = AdminRoles.Administrator,
        SecurityStamp = "stamp-" + Guid.NewGuid().ToString("N"),
    };
}
