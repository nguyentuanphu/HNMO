// <copyright file="HostLoginBannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.HostUpdate;

using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>The admin panel's side of the host sign-in renewal: the banner with its button, and paused new accounts.</summary>
[TestFixture]
[NonParallelizable]
public sealed class HostLoginBannerTests
{
    private CultureInfo _previous = null!;
    private string? _stateFile;
    private string _folder = null!;
    private HostLoginState _state;

    /// <summary>English, and a state of its own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._folder = Path.Combine(Path.GetTempPath(), "hnmo-host-login-web-" + Guid.NewGuid().ToString("N"));
        this._stateFile = DeveloperHub.StateFile;
        DeveloperHub.StateFile = Path.Combine(this._folder, "developer-hub.json");
        HostLoginRenewalStore.OverrideForTests = folder => string.Equals(folder, this._folder, StringComparison.OrdinalIgnoreCase)
            ? new HostLoginStatus(this._state, true, 45, HostLoginDays.Default)
            : null;
        HostLoginBanner.PollIntervalForTests = TimeSpan.FromMilliseconds(20);
    }

    /// <summary>Restores.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previous;
        HostLoginRenewalStore.OverrideForTests = null;
        HostLoginBanner.PollIntervalForTests = null;
        DeveloperHub.StateFile = this._stateFile!;
    }

    /// <summary>The banner is there from the early reminder on, in both languages, always with the button.</summary>
    /// <param name="state">The state.</param>
    /// <param name="culture">The language.</param>
    [Test]
    public void ShowsTheStateWithTheButton([Values] HostLoginState state, [Values("en", "vi")] string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        this._state = state;
        using var context = Context(Mock.Of<IHostHubLinkService>());
        var banner = context.Render<HostLoginBanner>();
        if (state == HostLoginState.Active)
        {
            Assert.That(banner.Markup.Trim(), Is.Empty);
            return;
        }

        var (en, vi) = HostLoginMessages.ForAdminPanel(DeveloperHub.HostLogin());
        Assert.That(banner.Find("#host-login-banner-text").TextContent, Is.EqualTo(culture == "vi" ? vi : en));
        Assert.That(banner.Find("#host-login-renew").TextContent, Is.EqualTo(culture == "vi" ? "Đăng nhập để gia hạn" : "Sign in to renew"));
        Assert.That(banner.Markup, Does.Not.Contain("github").IgnoreCase);
    }

    /// <summary>Only an administrator sees it.</summary>
    [Test]
    public void OnlyAnAdministratorSeesIt()
    {
        this._state = HostLoginState.StartLocked;
        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized("viewer");
        Assert.That(context.Render<HostLoginBanner>().Markup.Trim(), Is.Empty);
    }

    /// <summary>The button opens the sign-in, waits for it and says it is renewed.</summary>
    [Test]
    public void TheButtonRenews()
    {
        this._state = HostLoginState.StartLocked;
        var polls = 0;
        var links = new Mock<IHostHubLinkService>();
        links.Setup(l => l.StartLinkAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HostHubLinkStartResult(true, "session", "https://hnmo.au/sign-in", 2, null));
        links.Setup(l => l.PollLinkAsync("session", It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            if (Interlocked.Increment(ref polls) < 5)
            {
                return new HostHubLinkPollResult("pending", 2, null, null);
            }

            this._state = HostLoginState.Active;
            return new HostHubLinkPollResult("linked", 0, null, null);
        });
        using var context = Context(links.Object);
        var banner = context.Render<HostLoginBanner>();
        banner.Find("#host-login-renew").Click();
        banner.WaitForState(() => banner.FindAll("#host-login-renewed").Count == 1, TimeSpan.FromSeconds(10));
        Assert.That(polls, Is.EqualTo(5));
        Assert.That(banner.FindAll("#host-login-banner"), Is.Empty);
    }

    /// <summary>When the sign-in can't start or isn't finished, the banner says so and the button stays.</summary>
    [Test]
    public void AFailedSignInCanBeTriedAgain()
    {
        this._state = HostLoginState.Restricted;
        var links = new Mock<IHostHubLinkService>();
        links.SetupSequence(l => l.StartLinkAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HostHubLinkStartResult(false, null, null, 2, "raw"))
            .ReturnsAsync(new HostHubLinkStartResult(true, "session", "https://hnmo.au/sign-in", 2, null));
        links.Setup(l => l.PollLinkAsync("session", It.IsAny<CancellationToken>())).ReturnsAsync(new HostHubLinkPollResult("expired", 0, null, "raw"));
        using var context = Context(links.Object);
        var banner = context.Render<HostLoginBanner>();
        banner.Find("#host-login-renew").Click();
        Assert.That(banner.Find("#host-login-error").TextContent, Does.StartWith("The sign-in could not start"));
        banner.Find("#host-login-renew").Click();
        banner.WaitForState(() => banner.FindAll("#host-login-error").Any(e => e.TextContent.StartsWith("The sign-in was not finished", StringComparison.Ordinal)), TimeSpan.FromSeconds(10));
        Assert.That(banner.FindAll("#host-login-renew"), Has.Count.EqualTo(1));
    }

    /// <summary>New accounts wait while restricted, from the website and from the admin tools; before that they don't.</summary>
    /// <param name="state">The state.</param>
    [Test]
    public async Task NewAccountsWaitWhileRestrictedAsync([Values] HostLoginState state)
    {
        this._state = state;
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());
        var persistence = new InMemoryPersistenceContextProvider();
        var operations = new AccountWriteOperations(persistence, source.Object, Mock.Of<ILoginServer>(), AdminOperationTestServices.CreateExecutor("api"));
        var controller = new AccountController(operations) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var answer = await controller.RegisterAsync(new AccountRegistration { LoginName = "newbie", Password = "secret1" }, CancellationToken.None).ConfigureAwait(false);
        if (state < HostLoginState.Restricted)
        {
            Assert.That((answer as StatusCodeResult)?.StatusCode, Is.EqualTo(StatusCodes.Status201Created));
            return;
        }

        Assert.That((answer as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status423Locked));
        var refused = Assert.ThrowsAsync<AdminOperationException>(async () => await operations.CreateAsync("newbie", "secret1", null, CancellationToken.None).ConfigureAwait(false));
        Assert.That(refused!.Message, Does.Contain(HostLoginMessages.PausedEn).And.Contain(HostLoginMessages.PausedVi));
        using var context = persistence.CreateNewPlayerContext(new GameConfiguration());
        Assert.That(await context.GetAccountByLoginNameAsync("newbie").ConfigureAwait(false), Is.Null);
    }

    private static BunitContext Context(IHostHubLinkService links)
    {
        var context = new BunitContext();
        context.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        context.Services.AddSingleton(links);
        return context;
    }
}
