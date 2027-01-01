// <copyright file="Aq3AccountPagesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;

/// <summary>Regression tests for AQ3's two admin account page faults.</summary>
[TestFixture]
public class Aq3AccountPagesTests
{
    private static AdminPolicyGuard CreateAllowAllPolicyGuard()
    {
        var authState = new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "admin") }, "Test")));
        var stateProvider = new Mock<AuthenticationStateProvider>();
        stateProvider.Setup(p => p.GetAuthenticationStateAsync()).ReturnsAsync(authState);

        var authService = new Mock<IAuthorizationService>();
        authService.Setup(s => s.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>()))
            .ReturnsAsync(AuthorizationResult.Success());
        return new AdminPolicyGuard(stateProvider.Object, authService.Object);
    }

    /// <summary>Verifies EditAccount renders a clear not-found alert instead of an empty page when a Character ID is missing.</summary>
    [Test]
    public void EditAccount_MissingCharacterId_RendersNotFoundAlertInsteadOfEmptyPage()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var account = context.CreateNew<Account>();
        account.LoginName = "testuser";

        var accountData = new Mock<IDataSource<Account>>();
        accountData.Setup(d => d.IsSupporting(typeof(Character))).Returns(true);
        accountData.Setup(d => d.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.FromResult(account));
        accountData.Setup(d => d.GetContextAsync(It.IsAny<CancellationToken>()))
            .Returns(ValueTask.FromResult(context));

        using var ui = new BunitContext();
        ui.JSInterop.Mode = JSRuntimeMode.Loose;
        ui.Services.AddLogging();
        ui.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ui.Services.AddSingleton(accountData.Object);
        ui.Services.AddSingleton(new Mock<IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>().Object);
        ui.Services.AddSingleton<NavigationHistory>();
        ui.Services.AddSingleton(new Mock<HNMO.Web.Shared.Components.Modal.IModalService>().Object);
        ui.Services.AddSingleton(new Mock<HNMO.Web.Shared.Components.Toast.IToastService>().Object);
        ui.Services.AddSingleton<LoadingOverlayService>();
        ui.Services.AddSingleton(CreateAllowAllPolicyGuard());
        ui.Services.AddScoped<AdminOperationExecutor>(_ => AdminOperationTestServices.CreateExecutor());

        var cut = ui.Render<EditAccount>(p => p
            .Add(x => x.AccountId, account.GetId())
            .Add(x => x.TypeString, typeof(Character).FullName!)
            .Add(x => x.Id, Guid.NewGuid()));

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("#account-entity-not-found"), Has.Count.EqualTo(1));
        }, TimeSpan.FromSeconds(5));
    }

    /// <summary>Verifies SeasonAccount shows a Check again button with a tooltip.</summary>
    [Test]
    public void SeasonAccount_HasCheckAgainButton_WithTooltip()
    {
        var accountData = new Mock<IDataSource<Account>>();
        using var ui = new BunitContext();
        ui.JSInterop.Mode = JSRuntimeMode.Loose;
        ui.Services.AddLogging();
        ui.Services.AddSingleton(accountData.Object);
        ui.Services.AddSingleton<NavigationHistory>();
        ui.Services.AddSingleton(CreateAllowAllPolicyGuard());

        var cut = ui.Render<SeasonAccount>(p => p.Add(x => x.LoginName, "player1"));
        Assert.That(cut.FindAll("#season-account-refresh"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("#season-account-refresh").GetAttribute("title"), Is.Not.Null.And.Not.Empty);
    }
}
