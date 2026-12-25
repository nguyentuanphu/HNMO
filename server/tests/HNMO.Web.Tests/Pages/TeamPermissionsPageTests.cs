// <copyright file="TeamPermissionsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Security.Claims;
using Bunit;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>bUnit tests for <see cref="TeamPermissions"/> (<c>/team</c>).</summary>
[TestFixture]
public sealed class TeamPermissionsPageTests
{
    /// <summary>Renders Members, Roles &amp; permissions (4 templates), and API keys tabs.</summary>
    [Test]
    public void RendersThreeTabsAndStarterTemplates()
    {
        using var ctx = new BunitContext();
        var users = new InMemoryAdminUserRepository();
        var keys = new InMemoryApiKeyRepository();
        var rbac = new Mock<IAdminRbacService>();
        rbac.Setup(r => r.GetRolesAsync(default)).ReturnsAsync(
        [
            new AdminRbacRoleSummary(
                new AdminRbacRole { Id = Guid.NewGuid(), Name = AdminRoles.Administrator, IsBuiltIn = true },
                AdminPermissionRegistry.BuiltInRoleGrants[AdminRoles.Administrator],
                1),
        ]);
        rbac.Setup(r => r.GetUserRolesAsync(default)).ReturnsAsync([]);

        var auth = new Mock<AuthenticationStateProvider>();
        auth.Setup(a => a.GetAuthenticationStateAsync()).ReturnsAsync(
            new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "owner"), new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "Cookies"))));

        ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
        ctx.Services.AddSingleton<IAdminRbacService>(rbac.Object);
        ctx.Services.AddSingleton(auth.Object);
        ctx.Services.AddSingleton(new AdminUserManagementService(null!, users, null!, new AdminUserAvailabilityService(users, null!), Mock.Of<IModalService>(), Mock.Of<IToastService>(), null!));
        ctx.Services.AddSingleton(new ApiKeyManagementService(keys, Mock.Of<IModalService>(), Mock.Of<IToastService>(), AdminPanelSetupModeTests.CreateSetupMode(users, keys)));

        var cut = ctx.Render<TeamPermissions>();
        Assert.That(cut.Markup, Does.Contain("Members"));
        Assert.That(cut.Markup, Does.Contain("Roles &amp; permissions"));
        Assert.That(cut.Markup, Does.Contain("API keys"));

        // One tab at a time; the gift authority belongs to the members and is there once.
        Assert.That(cut.FindAll("#team-gift-authority"), Has.Count.EqualTo(1));
        Assert.That(cut.Markup, Does.Not.Contain("Moderator"));

        cut.FindAll("button.nav-link")[1].Click();
        Assert.That(cut.FindAll("#team-gift-authority"), Is.Empty);
        Assert.That(cut.Markup, Does.Contain("Support"));
        Assert.That(cut.Markup, Does.Contain("Moderator"));
        Assert.That(cut.Markup, Does.Contain("Event manager"));
        Assert.That(cut.Markup, Does.Contain("Accountant"));
    }
}
