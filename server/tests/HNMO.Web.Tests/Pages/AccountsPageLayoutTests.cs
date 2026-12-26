// <copyright file="AccountsPageLayoutTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Linq;
using System.Security.Claims;
using HNMO.Web.Shared.Components.Modal;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// Verifies the Accounts page table header widths and compact single-row action buttons.
/// </summary>
[TestFixture]
public sealed class AccountsPageLayoutTests
{
    [Test]
    public void AccountsTable_UsesCompactCheckboxColumn_And_FlexWrapActionButtons()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var provider = new InMemoryPersistenceContextProvider();
        Account acc;
        using (var db = provider.CreateNewContext())
        {
            acc = db.CreateNew<Account>();
            acc.LoginName = "demo1";
            acc.EMail = "demo1@example.test";
            db.SaveChangesAsync().GetAwaiter().GetResult();
        }

        var executor = AdminOperationTestServices.CreateExecutor();
        var toast = new Mock<IToastService>();
        var accountSource = new Mock<IDataSource<Account>>();
        accountSource.Setup(s => s.GetAll<Account>()).Returns([acc]);

        ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
        var accountSvc = new AccountService(accountSource.Object, Mock.Of<IModalService>(), executor, toast.Object);
        ctx.Services.AddSingleton(accountSvc);
        var dataService = new Mock<IDataService<Account>>();
        dataService.Setup(d => d.GetAsync(It.IsAny<int>(), It.IsAny<int>())).ReturnsAsync([acc]);
        ctx.Services.AddSingleton<IDataService<Account>>(dataService.Object);
        ctx.Services.AddSingleton(new AccountWriteOperations(provider, Mock.Of<IDataSource<GameConfiguration>>(), Mock.Of<ILoginServer>(), executor));
        ctx.Services.AddSingleton(toast.Object);
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        var auth = ctx.AddAuthorization();
        auth.SetAuthorized("admin");
        auth.SetPolicies("HNMO.Administrator", "HNMO.Operator", "HNMO.Viewer", "HNMO.CashShop");

        var cut = ctx.Render<Accounts>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("tbody tr"), Has.Count.GreaterThan(0)));

        var headers = cut.FindAll("thead tr").First().QuerySelectorAll("th");
        Assert.That(headers[0].GetAttribute("style"), Does.Contain("width: 2.25rem"));
        foreach (var th in headers.Skip(1))
        {
            var cls = th.GetAttribute("class") ?? string.Empty;
            Assert.That(cls, Does.Not.Contain("col-1").And.Not.Contain("col-2"));
        }

        var actionRow = cut.Find("tbody tr td:last-child .d-flex.flex-wrap.gap-1");
        Assert.That(actionRow.QuerySelectorAll("a.btn-sm"), Has.Count.GreaterThanOrEqualTo(3));
    }
}
