// <copyright file="AccountsPurgeMessageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Threading;
using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Account = HNMO.DataModel.Entities.Account;

/// <summary>The accounts page says after "Purge expired" what really happened.</summary>
[TestFixture]
[NonParallelizable]
public sealed class AccountsPurgeMessageTests
{
    private const string Login = "purgemsg";

    /// <summary>"Purged" is only said when an account was deleted.</summary>
    /// <param name="deletedBy">Who deleted the account; the old clean-up's accounts are kept.</param>
    /// <param name="reason">The reason of the note.</param>
    /// <param name="isDeleted">Whether the account is deleted for good.</param>
    [TestCase("admin", "Cheating", true)]
    [TestCase("maintenance", "Inactive account cleanup (>90 days)", false)]
    public async Task SaysPurgedOnlyWhenAnAccountWasDeletedAsync(string deletedBy, string reason, bool isDeleted)
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        try
        {
            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<GameConfiguration>();
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            using (var players = provider.CreateNewPlayerContext(config))
            {
                var account = players.CreateNew<Account>();
                account.LoginName = Login;
                account.State = AccountState.Banned;
                await players.SaveChangesAsync().ConfigureAwait(false);
            }

            AccountDeletionStore.Upsert(new AccountDeletionStore.DeletedAccountRecord
            {
                LoginName = Login,
                DeletedAtUtc = DateTime.UtcNow.AddDays(-31),
                PurgeAfterUtc = DateTime.UtcNow.AddDays(-1),
                DeletedBy = deletedBy,
                Reason = reason,
            });

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            var login = new Mock<ILoginServer>();
            login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
            var executor = AdminOperationTestServices.CreateExecutor();
            var toast = new Mock<IToastService>();

            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            var authorization = context.AddAuthorization();
            authorization.SetAuthorized("admin");
            authorization.SetPolicies(AdminPolicies.Administrator);
            context.Services.AddSingleton(new AccountWriteOperations(provider, source.Object, login.Object, executor));
            context.Services.AddSingleton(new AccountService(Mock.Of<IDataSource<Account>>(), Mock.Of<IModalService>(), executor, toast.Object));
            context.Services.AddSingleton(toast.Object);
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.ComponentFactories.AddStub(type => type.Name.StartsWith("DataTable", StringComparison.Ordinal));

            var page = context.Render<Accounts>();
            page.WaitForState(() => !page.Find("#acc-purge-expired").HasAttribute("disabled"), TimeSpan.FromSeconds(10));
            await page.Find("#acc-purge-expired").ClickAsync(new()).ConfigureAwait(false);

            // Nothing goes for good before the host saw the names and said yes.
            Assert.That(page.Find("#acc-purge-confirm").TextContent, Does.Contain(Login));
            Assert.That(AccountDeletionStore.LoadAll().Select(r => r.LoginName), Does.Contain(Login));
            toast.VerifyNoOtherCalls();
            await page.Find("#acc-purge-yes").ClickAsync(new()).ConfigureAwait(false);

            toast.Verify(t => t.ShowSuccess(It.IsAny<string>(), It.IsAny<string?>()), isDeleted ? Times.Once() : Times.Never());
            toast.Verify(t => t.ShowInfo("No account was deleted.", It.IsAny<string?>()), isDeleted ? Times.Never() : Times.Once());
            toast.Verify(t => t.ShowWarning(It.Is<string>(text => text.Contains(Login)), It.IsAny<string?>()), isDeleted ? Times.Never() : Times.Once());
            toast.Verify(t => t.ShowError(It.IsAny<string>(), It.IsAny<string?>()), Times.Never());
        }
        finally
        {
            AccountDeletionStore.Remove(Login);
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }
}
