// <copyright file="HostUpdateBannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.HostUpdate;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using Bunit;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Auth;

/// <summary>
/// The admin panel's host update banner and one-time popup (owner, 12 Dec 2026): the launcher's state is shown in
/// English or Vietnamese; the popup is shown once (noted at the launcher before it is shown); a refusal is red with
/// Try again; no launcher, no banner.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostUpdateBannerTests
{
    private const string Scheduled = """{"current":"1.0.5","latest":"1.0.6","releaseDate":"2026-12-14","notesEn":"Fixes.","notesVi":"Sửa lỗi.","phase":"scheduled","banner":true,"popup":POPUP,"scheduledLocal":"2026-12-14 04:00","deadlineLocal":"2026-12-16 21:00","timeZone":"Australia/Sydney","quietTime":"04:00","attempts":0,"lastError":null}""";
    private CultureInfo _previous = null!;

    /// <summary>English by default.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        HostUpdateBanner.LauncherUrlForTests = () => "http://127.0.0.1:18480";
    }

    /// <summary>Restores.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previous;
        HostUpdateBanner.HttpForTests = null;
        HostUpdateBanner.LauncherUrlForTests = null;
    }

    /// <summary>The first page after detection shows the banner and the popup, and notes the popup at the launcher once.</summary>
    [Test]
    public void ShowsTheBannerAndThePopupOnce()
    {
        var launcher = new FakeLauncher(Scheduled.Replace("POPUP", "true", StringComparison.Ordinal));
        HostUpdateBanner.HttpForTests = new HttpClient(launcher);
        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        var first = context.Render<HostUpdateBanner>();
        first.WaitForAssertion(() => Assert.That(first.FindAll("#host-update-popup"), Has.Count.EqualTo(1)));
        Assert.That(first.Find("#host-update-banner-text").TextContent, Does.Contain("2026-12-14 04:00").And.Contain("Australia/Sydney").And.Contain("1.0.6"));
        Assert.That(first.Find("#host-update-popup-notes").TextContent, Is.EqualTo("Fixes."));
        Assert.That(launcher.PopupShown, Is.EqualTo(new[] { """{"version":"1.0.6"}""" }));
        Assert.That(launcher.Calls.All(c => c.Token is null || c.Token.Length > 0), Is.True);

        first.Find("#host-update-popup-ok").Click();
        Assert.That(first.FindAll("#host-update-popup"), Is.Empty);
        Assert.That(first.FindAll("#host-update-banner"), Has.Count.EqualTo(1), "the banner stays");

        // The launcher now says the popup was shown: another page or browser shows the banner only.
        launcher.View = Scheduled.Replace("POPUP", "false", StringComparison.Ordinal);
        var second = context.Render<HostUpdateBanner>();
        second.WaitForAssertion(() => Assert.That(second.FindAll("#host-update-banner"), Has.Count.EqualTo(1)));
        Assert.That(second.FindAll("#host-update-popup"), Is.Empty);
        Assert.That(launcher.PopupShown, Has.Count.EqualTo(1));
    }

    /// <summary>Vietnamese text and notes.</summary>
    [Test]
    public void SpeaksVietnamese()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        HostUpdateBanner.HttpForTests = new HttpClient(new FakeLauncher(Scheduled.Replace("POPUP", "true", StringComparison.Ordinal)));
        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        var banner = context.Render<HostUpdateBanner>();
        banner.WaitForAssertion(() => Assert.That(banner.FindAll("#host-update-popup"), Has.Count.EqualTo(1)));
        Assert.That(banner.Find("#host-update-banner-text").TextContent, Does.StartWith("Đã có HNMO 1.0.6"));
        Assert.That(banner.Find("#host-update-popup-title").TextContent, Is.EqualTo("Đã có HNMO 1.0.6"));
        Assert.That(banner.Find("#host-update-popup-notes").TextContent, Is.EqualTo("Sửa lỗi."));
    }

    /// <summary>A tester (i366) reads "test version" in the banner and the popup, in English and Vietnamese.</summary>
    /// <param name="culture">The panel's language.</param>
    /// <param name="expected">The version as it is named.</param>
    [TestCase("en", "HNMO 1.0.6 (test version)")]
    [TestCase("vi", "HNMO 1.0.6 (bản thử nghiệm)")]
    public void NamesATestVersion(string culture, string expected)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        HostUpdateBanner.HttpForTests = new HttpClient(new FakeLauncher(Scheduled.Replace("POPUP", "true,\"isTest\":true", StringComparison.Ordinal)));
        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        var banner = context.Render<HostUpdateBanner>();
        banner.WaitForAssertion(() => Assert.That(banner.FindAll("#host-update-popup"), Has.Count.EqualTo(1)));
        Assert.That(banner.Find("#host-update-banner-text").TextContent, Does.Contain(expected));
        Assert.That(banner.Find("#host-update-popup-title").TextContent, Does.Contain(expected));
    }

    /// <summary>A refusal is red, says why and offers Try again, which asks the launcher.</summary>
    [Test]
    public void ARefusalOffersTryAgain()
    {
        var launcher = new FakeLauncher(Scheduled.Replace("POPUP", "false", StringComparison.Ordinal).Replace("\"phase\":\"scheduled\"", "\"phase\":\"refused\"", StringComparison.Ordinal).Replace("\"lastError\":null", "\"lastError\":\"HTTP 403 licence_withdrawn\"", StringComparison.Ordinal));
        HostUpdateBanner.HttpForTests = new HttpClient(launcher);
        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        var banner = context.Render<HostUpdateBanner>();
        banner.WaitForAssertion(() => Assert.That(banner.FindAll("#host-update-retry"), Has.Count.EqualTo(1)));
        Assert.That(banner.Find("#host-update-banner").ClassList, Does.Contain("alert-danger"));
        Assert.That(banner.Find("#host-update-banner-text").TextContent, Does.Contain("this server licence was withdrawn").And.Contain("Server plan").And.Not.Contain("HTTP 403").And.Not.Contain("403").And.Not.Contain("icon next to the clock"));
        banner.Find("#host-update-retry").Click();
        banner.WaitForAssertion(() => Assert.That(launcher.Calls.Any(c => c.Path == "/api/control/host-update/retry"), Is.True));
    }

    /// <summary>Ordinary numbers like disk space ("500 MB free") are preserved instead of being treated as HTTP codes.</summary>
    [Test]
    public void OrdinaryNumbersInLastErrorArePreserved()
    {
        var launcher = new FakeLauncher(Scheduled.Replace("POPUP", "false", StringComparison.Ordinal).Replace("\"phase\":\"scheduled\"", "\"phase\":\"failed\"", StringComparison.Ordinal).Replace("\"lastError\":null", "\"lastError\":\"Need 500 MB free\"", StringComparison.Ordinal));
        HostUpdateBanner.HttpForTests = new HttpClient(launcher);
        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        var banner = context.Render<HostUpdateBanner>();
        banner.WaitForAssertion(() => Assert.That(banner.FindAll("#host-update-banner-text"), Has.Count.EqualTo(1)));
        Assert.That(banner.Find("#host-update-banner-text").TextContent, Does.Contain("Need 500 MB free"));
    }

    /// <summary>No launcher (a server started by hand) or nothing newer: nothing is shown.</summary>
    [Test]
    public void NothingWithoutALauncherOrANewerVersion()
    {
        HostUpdateBanner.HttpForTests = new HttpClient(new FakeLauncher(null));
        using var context = new BunitContext();
        context.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        var none = context.Render<HostUpdateBanner>();
        Assert.That(none.Markup.Trim(), Is.Empty);

        HostUpdateBanner.HttpForTests = new HttpClient(new FakeLauncher("""{"current":"1.0.6","latest":null,"phase":"none","banner":false,"popup":false,"timeZone":"Australia/Sydney","quietTime":"04:00","attempts":0}"""));
        var current = context.Render<HostUpdateBanner>();
        Assert.That(current.Markup.Trim(), Is.Empty);
    }

    /// <summary>Only an administrator sees it: a viewer, an operator or nobody gets no banner, no popup, and the launcher is never asked.</summary>
    [Test]
    public void OnlyAnAdministratorSeesItAndTheLauncherIsNotAskedForOthers()
    {
        foreach (var user in new (string Name, string[] Policies, bool SignedIn)[] { ("anonymous", Array.Empty<string>(), false), ("viewer", new[] { AdminPolicies.Viewer, AdminPolicies.Operator }, true) })
        {
            var launcher = new FakeLauncher(Scheduled.Replace("POPUP", "true", StringComparison.Ordinal));
            HostUpdateBanner.HttpForTests = new HttpClient(launcher);
            using var context = new BunitContext();
            var authorization = context.AddAuthorization();
            if (user.SignedIn)
            {
                authorization.SetAuthorized(user.Name).SetPolicies(user.Policies);
            }

            var banner = context.Render<HostUpdateBanner>();
            Thread.Sleep(300); // the first refresh runs after the first render
            banner.Render();
            Assert.That(banner.Markup.Trim(), Is.Empty, user.Name);
            Assert.That(launcher.Calls, Is.Empty, "the launcher is not asked, and the popup is not marked as shown: " + user.Name);
        }
    }

    /// <summary>Try again asks the launcher only for an administrator (the check is in the code too, not only in the markup).</summary>
    [Test]
    public void TryAgainChecksTheUserBeforeItAsksTheLauncher()
    {
        var launcher = new FakeLauncher(Scheduled.Replace("POPUP", "false", StringComparison.Ordinal).Replace("\"phase\":\"scheduled\"", "\"phase\":\"refused\"", StringComparison.Ordinal));
        HostUpdateBanner.HttpForTests = new HttpClient(launcher);
        using var context = new BunitContext();
        var authorization = context.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        var banner = context.Render<HostUpdateBanner>();
        banner.WaitForAssertion(() => Assert.That(banner.FindAll("#host-update-retry"), Has.Count.EqualTo(1)));
        var retry = banner.Find("#host-update-retry");

        // The session lost the right (a stale page): the click reaches nothing.
        authorization.SetNotAuthorized();
        retry.Click();
        Assert.That(launcher.Calls.Any(c => c.Path == "/api/control/host-update/retry"), Is.False);
    }

    private sealed class FakeLauncher(string? view) : HttpMessageHandler
    {
        public string? View { get; set; } = view;

        public List<string> PopupShown { get; } = [];

        public List<(string Path, string? Token)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            this.Calls.Add((path, request.Headers.TryGetValues("X-HNMO-Host-Token", out var v) ? v.Single() : null));
            if (this.View is null)
            {
                throw new HttpRequestException("connection refused");
            }

            if (path == "/api/control/host-update/popup-shown")
            {
                this.PopupShown.Add(await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"noted":true}""", Encoding.UTF8, "application/json") };
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(this.View, Encoding.UTF8, "application/json") };
        }
    }
}
