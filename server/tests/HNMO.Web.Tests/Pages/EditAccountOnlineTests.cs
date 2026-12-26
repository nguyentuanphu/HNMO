// <copyright file="EditAccountOnlineTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Form.Modal;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;
using LoginServer = HNMO.LoginServer.LoginServer;

/// <summary>
/// Tests that <see cref="EditAccount"/> and the game server don't write the same account at the same time.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EditAccountOnlineTests
{
    private CultureInfo _previousUiCulture = null!;

    /// <summary>Saves the ambient culture before each test.</summary>
    [SetUp]
    public void SetUp() => this._previousUiCulture = CultureInfo.CurrentUICulture;

    /// <summary>Restores the ambient culture after each test.</summary>
    [TearDown]
    public void TearDown() => CultureInfo.CurrentUICulture = this._previousUiCulture;

    /// <summary>
    /// The account editor saves nothing while the account is in the game, because the game server would overwrite the change;
    /// an offline account can't log in during the save.
    /// </summary>
    /// <param name="isOnline">Whether the account is in the game.</param>
    /// <param name="culture">Culture code.</param>
    [TestCase(true, "en")]
    [TestCase(true, "vi")]
    [TestCase(false, "en")]
    public async Task SavesOnlyOfflineAccountsAsync(bool isOnline, string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "hero03" };
        var loginServer = new LoginServer();
        if (isOnline)
        {
            Assert.That(await loginServer.TryLoginAsync(account.LoginName, 0).ConfigureAwait(false), Is.True);
        }

        var loginDuringSave = false;
        var ctx = new Mock<IContext>();
        ctx.Setup(c => c.GetPendingChanges()).Returns([]);
        ctx.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(async () =>
        {
            loginDuringSave = await loginServer.TryLoginAsync(account.LoginName, 1).ConfigureAwait(false);
            return true;
        });
        var toastErrors = new List<string>();
        var toast = new Mock<IToastService>();
        toast.Setup(t => t.ShowError(It.IsAny<string>(), It.IsAny<string?>()))
            .Callback<string, string?>((msg, _) => toastErrors.Add(msg));

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.AddAdministratorAuthorization();
        RegisterSharedServices(bunit, toast.Object);
        bunit.Services.AddSingleton(CreateAccountSourceMock(account, ctx.Object).Object);
        bunit.Services.AddSingleton<ILoginServer>(loginServer);
        bunit.ComponentFactories.AddStub<AccountVipStatus>();
        bunit.ComponentFactories.AddStub<AccountLoginName>();
        var cut = bunit.Render<EditAccount>(p => p
            .Add(e => e.AccountId, account.Id)
            .Add(e => e.TypeString, typeof(Account).FullName!)
            .Add(e => e.Id, account.Id));
        cut.WaitForState(() => cut.FindAll("form").Count == 1);

        await cut.Find("form").SubmitAsync().ConfigureAwait(false);

        ctx.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), isOnline ? Times.Never : Times.Once, string.Join(" | ", toastErrors));
        Assert.That(loginDuringSave, Is.False);
        if (isOnline)
        {
            Assert.That(toastErrors, Has.Count.EqualTo(1));
            Assert.That(toastErrors[0], Does.StartWith(culture == "vi" ? "Tài khoản đang trong game" : "The account is in the game"));
        }
        else
        {
            Assert.That(toastErrors, Is.Empty);
            Assert.That(await loginServer.TryLoginAsync(account.LoginName, 1).ConfigureAwait(false), Is.True, "the reservation must be released after the save");
        }
    }

    private static void RegisterSharedServices(BunitContext bunit, IToastService toast)
    {
        var audit = new InMemoryAdminAuditRepository();
        var hostId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var opContext = new Mock<IAdminOperationContext>();
        opContext.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AdminActor(hostId.ToString("D"), "host-admin", "panel", [AdminRoles.Administrator]));
        var users = new Mock<IAdminUserRepository>();
        users.Setup(u => u.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new AdminUser { Id = hostId, LoginName = "host-admin", NormalizedLoginName = "HOST-ADMIN", Roles = AdminRoles.Administrator }]);
        var executor = new AdminOperationExecutor(
            opContext.Object,
            audit,
            new AdminWriteSettings(),
            NullLogger<AdminOperationExecutor>.Instance,
            new AdminAuditSettings(),
            users.Object);

        bunit.Services.AddSingleton(Mock.Of<IDataSource<GameConfiguration>>());
        bunit.Services.AddSingleton(Mock.Of<IPersistenceContextProvider>());
        bunit.Services.AddSingleton(toast);
        bunit.Services.AddSingleton<IModalService>(new TestModalService(true));
        bunit.Services.AddSingleton<LoadingOverlayService>();
        bunit.Services.AddSingleton<NavigationHistory>();
        bunit.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        bunit.Services.AddSingleton(Mock.Of<ILookupController>());
        bunit.Services.AddSingleton<IAdminAuditRepository>(audit);
        bunit.Services.AddSingleton(executor);
        bunit.Services.AddSingleton(s => new LoginRenameOperations(executor, s));
        bunit.Services.AddSingleton(NullLogger<EditBase>.Instance);
        bunit.Services.AddSingleton(NullLogger<EditConfigGrid>.Instance);
    }

    private static Mock<IDataSource<Account>> CreateAccountSourceMock(BasicModel.Account account, IContext context)
    {
        var source = new Mock<IDataSource<Account>>();
        source.Setup(s => s.IsSupporting(typeof(Account))).Returns(true);
        source.Setup(s => s.IsSupporting(typeof(Item))).Returns(true);
        source.Setup(s => s.GetAll(typeof(Account))).Returns(new[] { account });
        source.Setup(s => s.Get(account.Id)).Returns(account);
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(account);
        source.As<IDataSource>().Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(account);
        source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(context);
        return source;
    }
}
