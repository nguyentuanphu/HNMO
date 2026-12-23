// <copyright file="InternetCheckCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Bunit;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>The card with which the host lets the hub try the public ports (i380).</summary>
[TestFixture]
[NonParallelizable]
public sealed class InternetCheckCardTests
{
    private CultureInfo _culture = null!;

    /// <summary>Remembers the language.</summary>
    [SetUp]
    public void SetUp() => this._culture = CultureInfo.CurrentUICulture;

    /// <summary>Restores the language.</summary>
    [TearDown]
    public void TearDown() => CultureInfo.CurrentUICulture = this._culture;

    /// <summary>Without a linked Hub account the button is off, and the card says why and leads to the sign-in.</summary>
    /// <param name="language">The language.</param>
    /// <param name="text">A part of the reason.</param>
    [TestCase("en", "not linked to a Hub account")]
    [TestCase("vi", "chưa liên kết với tài khoản Hub")]
    public void WithoutALinkItSaysHowToLink(string language, string text)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var check = new Mock<IInternetCheckService>(MockBehavior.Strict);
        using var context = Context(check.Object, linked: false);
        var cut = context.Render<InternetCheckCard>();

        Assert.That(cut.Find("#internet-check-run").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#internet-check-unlinked").TextContent, Does.Contain(text));
        Assert.That(cut.Find("#internet-check-unlinked a").GetAttribute("href"), Is.EqualTo("host-profile#host-hub-link"));
    }

    /// <summary>Each port gets its season, its state and, when it isn't open, what the host can do.</summary>
    /// <param name="language">The language.</param>
    /// <param name="closed">The word for a closed port.</param>
    /// <param name="help">The help.</param>
    /// <param name="summary">The summary.</param>
    [TestCase("en", "Closed", "open it in the router", "1 of 3 can't be reached")]
    [TestCase("vi", "Đang đóng", "mở trên router", "1 trong 3 mục không kết nối được")]
    public void ShowsEachPort(string language, string closed, string help, string summary)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var check = new Mock<IInternetCheckService>();
        check.Setup(c => c.RunAsync()).ReturnsAsync(new InternetCheckResult(
        [
            new("web", null, 8080, InternetCheckState.Open, "fine", "tốt"),
            new("game", "classic", 46201, InternetCheckState.Closed, "timed out", "hết giờ", "open it in the router", "mở trên router"),
            new("chat", "s9", 46080, InternetCheckState.NotTested, "not tried", "chưa thử"),
        ]));
        using var context = Context(check.Object, linked: true);
        var cut = context.Render<InternetCheckCard>();
        Assert.That(cut.Find("#internet-check-run").GetAttribute("title"), Is.Not.Empty);
        check.Verify(c => c.RunAsync(), Times.Never, "only the host starts it");

        cut.Find("#internet-check-run").Click();
        cut.WaitForElement("#internet-check-list");

        var rows = cut.FindAll("#internet-check-list tbody tr").Select(r => r.TextContent).ToList();
        Assert.That(rows, Has.Count.EqualTo(3));
        Assert.That(rows[1], Does.Contain("0.97d").And.Contain("46201").And.Contain(closed).And.Contain(help));
        Assert.That(cut.Find("#internet-check-summary").TextContent, Does.Contain(summary));
        Assert.That(cut.Find("#internet-check-run").HasAttribute("disabled"), Is.False);
    }

    /// <summary>Ports which weren't tried are never counted as open.</summary>
    [Test]
    public void NothingTestedIsNotCalledOpen()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var check = new Mock<IInternetCheckService>();
        check.Setup(c => c.RunAsync()).ReturnsAsync(new InternetCheckResult([new("web", null, 8080, InternetCheckState.NotTested, "no", "không")]));
        using var context = Context(check.Object, linked: true);
        var cut = context.Render<InternetCheckCard>();
        cut.Find("#internet-check-run").Click();
        Assert.That(cut.WaitForElement("#internet-check-summary").TextContent, Does.Contain("could not be tested"));
    }

    /// <summary>The port which only the old Windows game needs may stay closed: the host isn't told that something is wrong.</summary>
    [Test]
    public void AnOptionalPortIsNoFault()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var check = new Mock<IInternetCheckService>();
        check.Setup(c => c.RunAsync()).ReturnsAsync(new InternetCheckResult(
        [
            new("web", null, 8080, InternetCheckState.Open, "fine", "tốt"),
            new("classicConnect", "s6", 44405, InternetCheckState.Closed, "timed out", "hết giờ", "open it", "mở"),
        ]));
        using var context = Context(check.Object, linked: true);
        var cut = context.Render<InternetCheckCard>();
        cut.Find("#internet-check-run").Click();
        Assert.That(cut.WaitForElement("#internet-check-summary").TextContent, Does.Contain("Everything players need"));
        Assert.That(cut.FindAll("#internet-check-list tbody tr")[1].TextContent, Does.Contain("that is fine").And.Not.Contain("open it"));
    }

    /// <summary>A reason is shown instead of a list; an unexpected error doesn't break the page.</summary>
    /// <param name="throws">Whether the check fails unexpectedly.</param>
    /// <param name="text">What the host reads.</param>
    [TestCase(false, "Too many checks")]
    [TestCase(true, "try again later")]
    public void ShowsWhyItWasNotPossible(bool throws, string text)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var check = new Mock<IInternetCheckService>();
        check.Setup(c => c.RunAsync()).Returns(throws
            ? Task.FromException<InternetCheckResult>(new System.Net.NetworkInformation.NetworkInformationException())
            : Task.FromResult(new InternetCheckResult([], "Too many checks.", "Quá nhiều lần.")));
        using var context = Context(check.Object, linked: true);
        var cut = context.Render<InternetCheckCard>();
        cut.Find("#internet-check-run").Click();
        Assert.That(cut.WaitForElement("#internet-check-problem").TextContent, Does.Contain(text));
        Assert.That(cut.FindAll("#internet-check-list"), Is.Empty);
    }

    /// <summary>Others than the administrator don't see it.</summary>
    [Test]
    public void OthersDoNotSeeIt()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton(Mock.Of<IInternetCheckService>());
        var auth = context.AddAuthorization();
        auth.SetAuthorized("operator");
        auth.SetRoles(AdminRoles.Operator);
        Assert.That(context.Render<InternetCheckCard>().FindAll("section"), Is.Empty);
    }

    private static BunitContext Context(IInternetCheckService check, bool linked)
    {
        var context = CloudflareTunnelCardTests.CreateAdminContext(true, Mock.Of<IControlBridgeClient>(), Mock.Of<IHubFeatureGate>());
        context.Services.AddSingleton(check);
        var link = new Mock<IHostHubLinkService>();
        link.Setup(l => l.GetOfflineStatus()).Returns(new HostHubLinkStatus(linked, null, null, [], null, string.Empty));
        context.Services.AddSingleton(link.Object);
        return context;
    }
}
