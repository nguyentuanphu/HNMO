// <copyright file="InternetCheckCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Security.Core;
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

    /// <summary>Restores the language and host feature rules.</summary>
    [TearDown]
    public void TearDown()
    {
        HostFeatureSource.Use(null);
        CultureInfo.CurrentUICulture = this._culture;
    }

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

    /// <summary>The check runs only when the host presses the button, never on initial render or availability refresh.</summary>
    [Test]
    public void RunsOnlyWhenHostClicksButton()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var gate = new HubFeatureGate(
            _ => new EffectiveFeaturePolicyState(FeaturePolicyStatus.Missing, false, false, [], [], [], 0, null, null, string.Empty),
            () => Path.Combine(Path.GetTempPath(), $"hnmo-ic-missing-{Guid.NewGuid():N}.json"),
            subscribeToDeveloperHub: false);
        var check = new Mock<IInternetCheckService>(MockBehavior.Strict);
        using var context = Context(check.Object, linked: true, gate: gate);
        var cut = context.Render<InternetCheckCard>();

        cut.Render();
        gate.NotifyChanged();
        Assert.That(cut.Find("#internet-check-run").HasAttribute("disabled"), Is.False);
        check.Verify(c => c.RunAsync(), Times.Never, "must not query the Hub on initial render or policy notification");

        check.Setup(c => c.RunAsync()).ReturnsAsync(new InternetCheckResult(
        [
            new("web", null, 8080, InternetCheckState.Open, "open", "mở"),
        ]));
        cut.Find("#internet-check-run").Click();
        cut.WaitForElement("#internet-check-list");
        check.Verify(c => c.RunAsync(), Times.Once);
    }

    /// <summary>An old Hub returning 404 shows a plain EN/VI message that the check isn't available yet.</summary>
    /// <param name="language">The UI language.</param>
    /// <param name="body">The 404 response body returned by the Hub.</param>
    /// <param name="expectedText">Expected localized message substring.</param>
    [TestCase("en", "<html>not found</html>", "The Hub can't do this check yet.")]
    [TestCase("vi", "<html>not found</html>", "Hub chưa hỗ trợ kiểm tra này.")]
    [TestCase("en", """{"error":"not_found","detailEn":"Not Found"}""", "The Hub can't do this check yet.")]
    [TestCase("vi", """{"error":"not_found","detailEn":"Not Found"}""", "Hub chưa hỗ trợ kiểm tra này.")]
    public void OldHub404ShowsPlainEnAndViMessage(string language, string body, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var folder = Directory.CreateTempSubdirectory("hnmo-ic-404-");
        var previousHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        var previousStateFile = DeveloperHub.StateFile;
        try
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "http://hub.test");
            DeveloperHub.StateFile = Path.Combine(folder.FullName, "developer-hub.json");
            DeveloperHub.ResetMemoryState();
            File.WriteAllText(
                DeveloperHub.StateFile,
                """{"HostAccountLink":{"Payload":"cGF5bG9hZA==","Signature":"c2lnbmF0dXJl","Machine":"linked-machine"}}""");

            var plan = InternetCheckPlan.Create(new HostSettings(), [new IPEndPoint(IPAddress.Any, 8080), new IPEndPoint(IPAddress.Any, 44406), new IPEndPoint(IPAddress.Any, 45901)]);
            var check = new Mock<IInternetCheckService>();
            check.Setup(c => c.RunAsync()).Returns(() =>
                DeveloperHub.CheckFromInternetAsync(plan, new HttpClient(new StubHub404Handler(body))));

            using var context = Context(check.Object, linked: true);
            var cut = context.Render<InternetCheckCard>();
            cut.Find("#internet-check-run").Click();

            var problem = cut.WaitForElement("#internet-check-problem").TextContent;
            Assert.That(problem, Does.Contain(expectedText));
            Assert.That(problem, Does.Not.Contain("404").And.Not.Contain("Not Found"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, previousHub);
            DeveloperHub.StateFile = previousStateFile;
            DeveloperHub.ResetMemoryState();
            folder.Delete(true);
        }
    }

    /// <summary>Tying the card to <see cref="HostFeatureKeys.OpenPorts"/> locks it when off (even if linked) and unlocks it when on.</summary>
    /// <param name="language">The UI language.</param>
    /// <param name="expectedLockedText">Expected localized lock message.</param>
    [TestCase("en", "opening ports in the router is turned off")]
    [TestCase("vi", "mở cổng trên router đang tắt")]
    public void FollowsOpenPortsFeatureLockAndUnlockForLinkedHost(string language, string expectedLockedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var check = new Mock<IInternetCheckService>(MockBehavior.Strict);
        var switches = new HostFeatureSwitches(new Dictionary<string, bool> { [HostFeatureKeys.OpenPorts] = false });
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked: true, noticeEndsUtc: null, now, hostSwitches: switches));

        using var context = Context(check.Object, linked: true);
        var cut = context.Render<InternetCheckCard>();

        Assert.That(cut.Find("#internet-check-run").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#internet-check-locked").TextContent, Does.Contain(expectedLockedText));
        Assert.That(cut.FindAll("#internet-check-unlinked"), Is.Empty);
        check.Verify(c => c.RunAsync(), Times.Never);

        HostFeatureSource.Use(now => new HostFeatureRules(isLinked: true, noticeEndsUtc: null, now));
        cut.Render();

        Assert.That(cut.Find("#internet-check-run").HasAttribute("disabled"), Is.False);
        Assert.That(cut.FindAll("#internet-check-locked"), Is.Empty);
        check.Setup(c => c.RunAsync()).ReturnsAsync(new InternetCheckResult([new("web", null, 8080, InternetCheckState.Open, "open", "mở")]));
        cut.Find("#internet-check-run").Click();
        cut.WaitForElement("#internet-check-list");
        check.Verify(c => c.RunAsync(), Times.Once);
    }

    /// <summary>When <see cref="HostFeatureKeys.OpenPorts"/> is off for an unlinked host, the card disables the button and points to Hub linking.</summary>
    /// <param name="language">The UI language.</param>
    /// <param name="expectedText">Expected localized message substring.</param>
    [TestCase("en", "not linked to a Hub account")]
    [TestCase("vi", "chưa liên kết với tài khoản Hub")]
    public void FollowsOpenPortsFeatureLockForUnlinkedHost(string language, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked: false, noticeEndsUtc: null, now));
        var check = new Mock<IInternetCheckService>(MockBehavior.Strict);

        using var context = Context(check.Object, linked: false);
        var cut = context.Render<InternetCheckCard>();

        Assert.That(cut.Find("#internet-check-run").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#internet-check-unlinked").TextContent, Does.Contain(expectedText));
        Assert.That(cut.Find("#internet-check-unlinked a").GetAttribute("href"), Is.EqualTo("host-profile#host-hub-link"));
        check.Verify(c => c.RunAsync(), Times.Never);
    }

    /// <summary><see cref="InternetCheckService"/> enforces <see cref="HostFeatureKeys.OpenPorts"/> before touching listeners or the Hub.</summary>
    /// <param name="language">The UI language.</param>
    /// <param name="isLinked">Whether the host is linked.</param>
    /// <returns>The task.</returns>
    [TestCase("en", true)]
    [TestCase("vi", true)]
    [TestCase("en", false)]
    [TestCase("vi", false)]
    public async Task InternetCheckServiceRefusesWhenOpenPortsIsLockedAsync(string language, bool isLinked)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var settings = new Mock<IHostSettingsService>(MockBehavior.Strict);
        var service = new InternetCheckService(settings.Object);
        var switches = isLinked
            ? new HostFeatureSwitches(new Dictionary<string, bool> { [HostFeatureKeys.OpenPorts] = false })
            : null;
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked, noticeEndsUtc: null, now, hostSwitches: switches));

        var result = await service.RunAsync().ConfigureAwait(false);
        Assert.That(result.Items, Is.Empty);
        Assert.That(result.ProblemEn, Is.Not.Null.And.Not.Empty);
        Assert.That(result.ProblemVi, Is.Not.Null.And.Not.Empty.And.Not.EqualTo(result.ProblemEn));
        settings.Verify(s => s.Load(), Times.Never);
    }

    /// <summary>Renders localized season names across all 4 seasons (s6, s9, arena, classic) in EN and VI.</summary>
    /// <param name="language">The UI language.</param>
    /// <param name="s6">Expected Season 6.3 name.</param>
    /// <param name="s9">Expected Season 9 name.</param>
    /// <param name="arena">Expected Arena name.</param>
    /// <param name="classic">Expected Classic 0.97d name.</param>
    [TestCase("en", "Season 6.3", "Season 9", "Arena", "Classic 0.97d")]
    [TestCase("vi", "Season 6.3", "Season 9", "Đấu trường", "Cổ điển 0.97d")]
    public void DisplaysAllFourSeasonsInEnAndVi(string language, string s6, string s9, string arena, string classic)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var check = new Mock<IInternetCheckService>();
        check.Setup(c => c.RunAsync()).ReturnsAsync(new InternetCheckResult(
        [
            new("game", "s6", 45901, InternetCheckState.Open, "open", "mở"),
            new("game", "s9", 46001, InternetCheckState.Open, "open", "mở"),
            new("game", "arena", 46101, InternetCheckState.Open, "open", "mở"),
            new("game", "classic", 46201, InternetCheckState.Open, "open", "mở"),
        ]));
        using var context = Context(check.Object, linked: true);
        var cut = context.Render<InternetCheckCard>();
        cut.Find("#internet-check-run").Click();
        cut.WaitForElement("#internet-check-list");

        var rows = cut.FindAll("#internet-check-list tbody tr").Select(r => r.TextContent).ToList();
        Assert.That(rows, Has.Count.EqualTo(4));
        Assert.That(rows[0], Does.Contain(s6).And.Contain("45901"));
        Assert.That(rows[1], Does.Contain(s9).And.Contain("46001"));
        Assert.That(rows[2], Does.Contain(arena).And.Contain("46101"));
        Assert.That(rows[3], Does.Contain(classic).And.Contain("46201"));
    }

    /// <summary>Updating <see cref="InternetCheckCard.HubLinked"/> from the parent page updates the button and notice immediately.</summary>
    [Test]
    public void UpdatesStateWhenHubLinkedParameterChanges()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var check = new Mock<IInternetCheckService>(MockBehavior.Strict);
        using var context = Context(check.Object, linked: true);
        var cut = context.Render<InternetCheckCard>(parameters => parameters.Add(p => p.HubLinked, true));

        Assert.That(cut.Find("#internet-check-run").HasAttribute("disabled"), Is.False);
        Assert.That(cut.FindAll("#internet-check-unlinked"), Is.Empty);

        cut.Render(parameters => parameters.Add(p => p.HubLinked, false));
        Assert.That(cut.Find("#internet-check-run").HasAttribute("disabled"), Is.True);
        Assert.That(cut.FindAll("#internet-check-unlinked"), Has.Count.EqualTo(1));
        check.Verify(c => c.RunAsync(), Times.Never);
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

    private static BunitContext Context(IInternetCheckService check, bool linked, IHubFeatureGate? gate = null)
    {
        var context = CloudflareTunnelCardTests.CreateAdminContext(true, Mock.Of<IControlBridgeClient>(), gate ?? Mock.Of<IHubFeatureGate>());
        context.Services.AddSingleton(check);
        var link = new Mock<IHostHubLinkService>();
        link.Setup(l => l.GetOfflineStatus()).Returns(new HostHubLinkStatus(linked, null, null, [], null, string.Empty));
        context.Services.AddSingleton(link.Object);
        return context;
    }

    private sealed class StubHub404Handler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
    }
}
