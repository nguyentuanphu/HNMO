// <copyright file="SlowestAdminPagesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>Regression tests for #1066 and #1071 error handling after first render.</summary>
[TestFixture]
public sealed class SlowestAdminPagesTests
{
    [Test]
    public void HostProfile_WhenSettingsReadThrowsIOException_ShowsLoadErrorAndHidesForm()
    {
        using var ctx = new BunitContext();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        var settingsMock = new Mock<IHostSettingsService>();
        settingsMock.Setup(s => s.Load()).Throws(new IOException("Disk read failed"));

        ctx.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        ctx.Services.AddSingleton((PluginWriteOperations)RuntimeHelpers.GetUninitializedObject(typeof(PluginWriteOperations)));
        ctx.Services.AddSingleton((CurrentAdminUserService)RuntimeHelpers.GetUninitializedObject(typeof(CurrentAdminUserService)));
        ctx.Services.AddSingleton((UserManager<AdminUser>)RuntimeHelpers.GetUninitializedObject(typeof(UserManager<AdminUser>)));
        ctx.Services.AddSingleton(settingsMock.Object);
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton<ILogger<HostProfile>>(NullLogger<HostProfile>.Instance);

        var cut = ctx.Render<HostProfile>();
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("#profile-load-error"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#profile-public"), Is.Empty);
        });
    }

    [Test]
    public void TeamPermissions_WhenStorageUnavailable_ShowsErrorAndDisablesAddMember()
    {
        using var ctx = new BunitContext();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        var rbac = new Mock<IAdminRbacService>();
        var userMgmt = (AdminUserManagementService)RuntimeHelpers.GetUninitializedObject(typeof(AdminUserManagementService));
        var apiKeys = (ApiKeyManagementService)RuntimeHelpers.GetUninitializedObject(typeof(ApiKeyManagementService));
        var authProvider = new Mock<AuthenticationStateProvider>();
        authProvider.Setup(a => a.GetAuthenticationStateAsync()).ReturnsAsync(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));

        ctx.Services.AddSingleton(rbac.Object);
        ctx.Services.AddSingleton(userMgmt);
        ctx.Services.AddSingleton(apiKeys);
        ctx.Services.AddSingleton(authProvider.Object);

        var cut = ctx.Render<TeamPermissions>();
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("[role='alert']"), Is.Not.Empty);
            var addButton = cut.FindAll("button").First(b => b.TextContent.Contains("Add member", StringComparison.OrdinalIgnoreCase));
            Assert.That(addButton.HasAttribute("disabled"), Is.True);
        });
    }
}
