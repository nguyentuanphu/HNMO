// <copyright file="AccountLinksPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.AccountLinking;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Toast;

/// <summary>
/// bUnit tests for <see cref="AccountLinks"/> (<c>/accounts/{LoginName}/links</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AccountLinksPageTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private InMemoryPersistenceContextProvider _provider = null!;
    private GameConfiguration _config = null!;
    private Mock<IToastService> _toast = null!;
    private Guid _linkedAccountId;

    /// <summary>Sets up bUnit context with an account that has a linked external user and one without.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        this._provider = new InMemoryPersistenceContextProvider();
        using (var setup = this._provider.CreateNewContext())
        {
            this._config = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var playerContext = this._provider.CreateNewPlayerContext(this._config))
        {
            var linked = playerContext.CreateNew<Account>();
            linked.LoginName = "linkeduser";
            this._linkedAccountId = linked.GetId();

            var empty = playerContext.CreateNew<Account>();
            empty.LoginName = "emptyuser";

            var link = playerContext.CreateNew<AccountExternalLink>();
            link.AccountId = this._linkedAccountId;
            link.Provider = AccountLinkService.DiscordProvider;
            link.ExternalUserId = "123456789";
            link.ExternalUserName = "PlayerOne";
            link.CharacterName = "DarkKnight";
            link.LinkedAt = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

            await playerContext.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._config);
        this._toast = new Mock<IToastService>();

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton<IPersistenceContextProvider>(this._provider);
        this._context.Services.AddSingleton(source.Object);
        this._context.Services.AddSingleton(this._toast.Object);
        this._context.Services.AddSingleton(Mock.Of<ILogger<AccountLinks>>());
        this._context.ComponentFactories.AddStub<Breadcrumb>();
        this._context.ComponentFactories.AddStub<AdminPageTitle>();
        this._context.ComponentFactories.AddStub<PageHelp>();
    }

    /// <summary>Cleans up bUnit and UI culture.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>Verifies opening the page renders existing links and empty state.</summary>
    [Test]
    public void Open_RendersExistingLinksAndEmptyState()
    {
        var cut = this._context.Render<AccountLinks>(p => p.Add(c => c.LoginName, "linkeduser"));
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Contains.Substring("PlayerOne")), LoadTimeout);
        Assert.That(cut.Markup, Contains.Substring("123456789"));
        Assert.That(cut.Markup, Contains.Substring("DarkKnight"));

        var emptyCut = this._context.Render<AccountLinks>(p => p.Add(c => c.LoginName, "emptyuser"));
        emptyCut.WaitForAssertion(() => Assert.That(emptyCut.Markup, Contains.Substring(Resources.ExternalLinksNone)), LoadTimeout);
    }

    /// <summary>Verifies clicking Remove and confirming unlinks the account and reloads the table.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Save_RemoveConfirmed_UnlinksAccountAsync()
    {
        var cut = this._context.Render<AccountLinks>(p => p.Add(c => c.LoginName, "linkeduser"));
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Contains.Substring("PlayerOne")), LoadTimeout);

        var removeButton = cut.FindAll("button").Single(b => b.TextContent.Trim() == Resources.Remove);
        await cut.InvokeAsync(() => removeButton.Click());

        var confirmButton = cut.FindAll("button").Single(b => b.TextContent.Trim() == $"{Resources.Remove}?");
        await cut.InvokeAsync(() => confirmButton.Click());

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Contains.Substring(Resources.ExternalLinksNone)), LoadTimeout);
        this._toast.Verify(t => t.ShowSuccess(Resources.ExternalLinkRemoved), Times.Once);

        using var verifyContext = this._provider.CreateNewPlayerContext(this._config);
        var remaining = await verifyContext.GetAccountExternalLinksAsync(this._linkedAccountId).ConfigureAwait(false);
        Assert.That(remaining, Is.Empty);
    }

    /// <summary>Verifies an unknown account login name renders the account-not-found state.</summary>
    [Test]
    public void WrongInput_UnknownAccount_RendersAccountNotFound()
    {
        var cut = this._context.Render<AccountLinks>(p => p.Add(c => c.LoginName, "doesnotexist"));
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Contains.Substring(Resources.ExternalLinksAccountNotFound)), LoadTimeout);
    }
}
