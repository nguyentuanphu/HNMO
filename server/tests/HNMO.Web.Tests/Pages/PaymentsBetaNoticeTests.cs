// <copyright file="PaymentsBetaNoticeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using Bunit;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// Focused bUnit tests for the non-dismissible payments Beta badge and notice (<see cref="PaymentsBetaNotice"/>)
/// and its placement on <see cref="Licence"/> and <see cref="StripeSettings"/> (i309).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class PaymentsBetaNoticeTests
{
    private CultureInfo _oldCulture = null!;
    private string? _oldHub;
    private string? _oldState;
    private DirectoryInfo _dir = null!;

    /// <summary>Sets up isolated state for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._oldCulture = CultureInfo.CurrentUICulture;
        this._oldHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        this._oldState = DeveloperHub.StateFile;
        this._dir = Directory.CreateTempSubdirectory("hnmo-beta-notice-");
        DeveloperHub.ResetShopCache();
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
    }

    /// <summary>Restores culture and cleans up temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._oldCulture;
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._oldHub);
        DeveloperHub.StateFile = this._oldState;
        DeveloperHub.ResetShopCache();
        if (this._dir.Exists)
        {
            this._dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies host player-payment wording and non-dismissible Beta badge in EN and VI.</summary>
    /// <param name="lang">UI culture code.</param>
    /// <param name="expectedText">Expected notice snippet.</param>
    /// <returns>The async test task.</returns>
    [TestCase("en", "Payments are in beta. You must test them before opening them to players, and you are responsible for all real-money payments.")]
    [TestCase("vi", "Tính năng thanh toán đang ở giai đoạn beta. Bạn phải tự kiểm thử trước khi mở cho người chơi và chịu trách nhiệm về mọi giao dịch tiền thật.")]
    public async Task HostMode_RendersNonDismissibleBetaBadgeAndWordingAsync(string lang, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(lang);
        await using var ctx = new BunitContext();
        var cut = ctx.Render<PaymentsBetaNotice>();

        Assert.That(cut.Find("[data-beta-badge='payments']").TextContent.Trim(), Is.EqualTo("Beta"));
        var notice = cut.Find("[data-beta-notice='payments']");
        Assert.That(notice.ClassList, Does.Contain("alert-warning"));
        Assert.That(notice.TextContent, Does.Contain(expectedText));
        Assert.That(cut.FindAll("button"), Is.Empty, "Beta notice must be non-dismissible (no buttons).");
    }

    /// <summary>Verifies Server plan wording in EN and VI with no dismiss button.</summary>
    /// <param name="lang">UI culture code.</param>
    /// <param name="expectedText">Expected Server plan notice snippet.</param>
    /// <returns>The async test task.</returns>
    [TestCase("en", "Payments are in beta. After paying, check that your plan shows as active; if not, contact the developer through the hub.")]
    [TestCase("vi", "Tính năng thanh toán đang ở giai đoạn beta. Sau khi thanh toán, hãy kiểm tra xem gói đã kích hoạt chưa; nếu chưa, hãy liên hệ nhà phát triển qua hub.")]
    public async Task ServerPlanMode_RendersNonDismissibleBetaBadgeAndWordingAsync(string lang, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(lang);
        await using var ctx = new BunitContext();
        var cut = ctx.Render<PaymentsBetaNotice>(p => p.Add(c => c.ServerPlan, true));

        Assert.That(cut.Find("[data-beta-badge='server-plan']").TextContent.Trim(), Is.EqualTo("Beta"));
        var notice = cut.Find("[data-beta-notice='server-plan']");
        Assert.That(notice.TextContent, Does.Contain(expectedText));
        Assert.That(cut.FindAll("button"), Is.Empty);
    }

    /// <summary>Verifies <see cref="Licence"/> renders the Beta badge beside h1 and Server plan notice next to #licence-no-refunds.</summary>
    /// <param name="lang">UI culture code.</param>
    /// <param name="expectedText">Expected Server plan notice text.</param>
    /// <returns>The async test task.</returns>
    [TestCase("en", "contact the developer through the hub")]
    [TestCase("vi", "liên hệ nhà phát triển qua hub")]
    public async Task LicencePage_ShowsServerPlanBetaNoticeNextToNoRefundsAsync(string lang, string expectedText)
    {
        const string catalogue = """
            {"packages":[
              {"id":"standard-year","kind":"plan","name":{"en":"Standard","vi":"Tiêu chuẩn"},"description":{"en":"Plan"},"maxPlayers":200,"seasons":["s6"],"billing":"year","durationDays":365,"prices":{"vnd":4990000},"highlight":true,"order":1}
            ],"providers":{"stripe":true,"payos":false,"bank":true}}
            """;

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(lang);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "http://127.0.0.1:9");
        DeveloperHub.ChangeState(s =>
        {
            s.PackagesJson = catalogue;
            s.PackagesFetchedUtc = DateTime.UtcNow;
        });

        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddToasts();
        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings());
        settings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(10, "Free", "1234567890abcdef", "license.hnmo", false));
        ctx.Services.AddSingleton(settings.Object);
        ctx.AddAdministratorAuthorization();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var page = ctx.Render<Licence>();
        Assert.That(page.FindAll("[data-beta-badge='server-plan']"), Has.Count.EqualTo(1));

        page.Find("#server-plan-upgrade").Click();
        var noRefunds = page.Find("#licence-no-refunds");
        var betaNotice = page.Find("#licence-beta-notice");
        Assert.That(noRefunds.NextElementSibling?.Id, Is.EqualTo("licence-beta-notice"));
        Assert.That(betaNotice.TextContent, Does.Contain(expectedText));
    }

    /// <summary>Verifies <see cref="StripeSettings"/> shows the Beta badge and notice above #stripe-test-only.</summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task StripeSettings_ShowsBetaBadgeAndNoticeAboveTestOnlyAlertAsync()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddToasts();
        ctx.AddAdministratorAuthorization();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var page = ctx.Render<StripeSettings>();
        Assert.That(page.FindAll("[data-beta-badge='payments']"), Has.Count.EqualTo(1));
        var notice = page.Find("#stripe-beta-notice");
        Assert.That(notice.TextContent, Does.Contain("Payments are in beta."));
        Assert.That(notice.NextElementSibling?.Id, Is.EqualTo("stripe-test-only"));
    }
}
