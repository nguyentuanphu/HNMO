// <copyright file="LicencePageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>
/// The Server plan page (owner, 2026-11-28; renamed from "Licence" on 2026-12-06): no shop when the hub is off; the
/// packages with a button per payment way when a paid plan is installed; a pending bank transfer shown with its VietQR.
/// On the Community plan (unlicensed) the page shows "Current plan: Community" and its limits, with no prices, no
/// upgrade wording, and never says licence, trial, renewal or expired.
/// The package list comes from the server's 6-hour cache, so no hub call.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class LicencePageTests
{
    private const string Catalogue = """
        {"packages":[
          {"id":"trial-14","kind":"trial","name":{"en":"Trial","vi":"Dùng thử"},"description":{"en":"14 days, 100 players","vi":"14 ngày, 100 người"},"maxPlayers":100,"seasons":["s6","s9","arena"],"billing":"once","durationDays":14,"prices":{},"order":1},
          {"id":"standard-year","kind":"plan","name":{"en":"Standard","vi":"Tiêu chuẩn"},"description":{"en":"For most servers","vi":"Cho hầu hết server"},"maxPlayers":200,"seasons":["s6","s9"],"billing":"year","durationDays":365,"prices":{"vnd":4990000,"aud":29900},"highlight":true,"order":2},
          {"id":"standard-month","kind":"plan","name":{"en":"Standard","vi":"Tiêu chuẩn"},"description":{"en":"Monthly"},"maxPlayers":200,"seasons":["s6","s9"],"billing":"month","durationDays":31,"prices":{"vnd":499000},"order":3},
          {"id":"players-100","kind":"addon","addon":"players","name":{"en":"+100 players"},"description":{"en":"More players"},"addPlayers":100,"billing":"once","prices":{"vnd":990000},"order":4}
        ],"providers":{"stripe":true,"payos":false,"bank":true}}
        """;

    private const string FoldersCatalogue = """
        {"packages":[
          {"id":"standard-year","kind":"plan","name":{"en":"Standard"},"description":{"en":"For most servers"},"maxPlayers":200,"seasons":["s6"],"billing":"year","durationDays":365,"prices":{"vnd":4990000},"order":2},
          {"id":"folders-2","kind":"addon","addon":"folders","name":{"en":"+2 folders"},"description":{"en":"More folders"},"addFolders":2,"billing":"once","prices":{"vnd":200000},"order":4},
          {"id":"folders-5","kind":"addon","addon":"folders","name":{"en":"+5 folders"},"description":{"en":"Many more folders"},"addFolders":5,"billing":"once","prices":{"vnd":450000},"order":5}
        ],"providers":{"stripe":true,"payos":true,"bank":true}}
        """;

    private Mock<IHostSettingsService> _settingsMock = null!;
    private string? _oldHub;
    private string? _oldState;
    private string _oldMachineId = string.Empty;
    private DirectoryInfo _dir = null!;
    private CultureInfo _oldCulture = null!;
    private BunitContext _context = null!;

    /// <summary>A state file of its own and the page's services.</summary>
    [SetUp]
    public void SetUp()
    {
        this._oldHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        this._oldState = DeveloperHub.StateFile;
        this._oldMachineId = DeveloperHub.MachineId;
        this._oldCulture = CultureInfo.CurrentUICulture;
        this._dir = Directory.CreateTempSubdirectory();
        DeveloperHub.ResetShopCache();
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        DeveloperHub.MachineId = "mach-licence-page-tests";
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        var settings = this._settingsMock = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings());
        settings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(10, "No license: up to 10 players at once.", "1234567890abcdef", "license.hnmo", false));
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddLogging();
        this._context.Services.AddToasts();
        this._context.Services.AddSingleton(settings.Object);
        this._context.AddAdministratorAuthorization();
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Gives the test run its settings back.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        HostFeatureSource.Use(null);
        await this._context.DisposeAsync().ConfigureAwait(false);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._oldHub);
        DeveloperHub.StateFile = this._oldState;
        DeveloperHub.MachineId = this._oldMachineId;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.ResetShopCache();
        CultureInfo.CurrentUICulture = this._oldCulture;
        this._dir.Delete(recursive: true);
    }

    /// <summary>With the hub off there is no shop, no upgrade button, and no prices.</summary>
    [Test]
    public void HubOffShowsNoShop()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var page = this._context.Render<Licence>();
        Assert.That(page.FindAll("#licence-hub-off"), Is.Empty, "the Community plan shows only its limits");
        Assert.That(page.FindAll("#server-plan-upgrade"), Is.Empty);
        Assert.That(page.FindAll(".licence-buy-card, .licence-buy-bank, #licence-trial-start"), Is.Empty);
        Assert.That(page.Find("#licence-current").TextContent, Does.Contain("Community").And.Contain("10 players"));
    }

    /// <summary>With a paid plan installed, yearly plans show a button per payment way (PayOS off) and add-ons.</summary>
    [Test]
    public void PackagesShowAButtonPerPaymentWay()
    {
        this.UseHubWithCachedPackages();
        this._settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(200, "Licensed.", "1234567890abcdef", "license.hnmo", true, true, "Friends", new DateOnly(2027, 5, 1), ["s6", "s9"]));
        var page = this._context.Render<Licence>();
        page.WaitForAssertion(() => Assert.That(page.FindAll(".licence-package"), Has.Count.GreaterThanOrEqualTo(1)));
        var card = page.Find("#licence-plans .licence-package");
        Assert.That(card.GetAttribute("data-package"), Is.EqualTo("standard-year"));
        Assert.That(card.TextContent, Does.Contain("Suggested").And.Contain("200 players").And.Contain("Season 6.3 + Season 9").And.Contain("₫"));
        Assert.That(page.FindAll(".licence-buy-card"), Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(page.FindAll(".licence-buy-bank"), Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(page.FindAll(".licence-buy-payos"), Is.Empty);
        Assert.That(page.FindAll("#licence-trial-start"), Is.Empty, "paid plan already installed");
        Assert.That(page.FindAll("#licence-addons .licence-package"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("button,select,input").All(b => !string.IsNullOrWhiteSpace(b.GetAttribute("title"))), Is.True);

        page.FindAll("#licence-billing button")[0].Click();
        Assert.That(page.Find("#licence-plans .licence-package").GetAttribute("data-package"), Is.EqualTo("standard-month"));
    }

    /// <summary>
    /// The Community plan in English and Vietnamese: the plan's name and limits in force, with no prices, no upgrade
    /// button or wording, and none of the old words.
    /// </summary>
    /// <param name="language">en or vi.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void FreePlanSaysPlanNeverLicence(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        this.UseHubWithCachedPackages();
        var page = this._context.Render<Licence>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#server-plan-name"), Has.Count.EqualTo(1)));
        var vi = language == "vi";
        Assert.That(page.Find("h1").TextContent, Is.EqualTo(vi ? "Gói server" : "Server plan"));
        Assert.That(page.Find("#server-plan-name").TextContent, Is.EqualTo(vi ? "Gói hiện tại: Cộng đồng" : "Current plan: Community"));
        Assert.That(page.Find("#server-plan-limits").TextContent, Does.Contain(vi ? "Tối đa 10 người chơi cùng lúc" : "Up to 10 players at once"));
        Assert.That(page.FindAll("#server-plan-upgrade"), Is.Empty);
        Assert.That(page.FindAll(".licence-package, #licence-plans, #licence-trial-start"), Is.Empty);
        AssertNoOldWords(page.Markup, language, "unlicensed Community plan");
        AssertNoPricesOrUpgradeWording(page.Markup, language, "unlicensed Community plan");
    }

    /// <summary>A paid plan shows its limits and end date in plan words, and the plans to renew or change at once.</summary>
    [Test]
    public void PaidPlanShowsEndDateAndRenewal()
    {
        this.UseHubWithCachedPackages();
        this._settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(200, "Licensed.", "1234567890abcdef", "license.hnmo", true, true, "Friends", new DateOnly(2027, 5, 1), ["s6", "s9"]));
        var page = this._context.Render<Licence>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#licence-plans .licence-package"), Has.Count.EqualTo(1)));
        Assert.That(page.FindAll("#server-plan-upgrade"), Is.Empty);
        Assert.That(page.Find("#server-plan-name").TextContent, Is.EqualTo("Current plan: Paid"));
        Assert.That(page.Find("#server-plan-limits").TextContent, Does.Contain("Friends").And.Contain("Up to 200 players").And.Contain("Plan ends on 01/05/2027"));
        Assert.That(page.Find("#server-plan-shop-title").TextContent, Is.EqualTo("Renew or change your plan"));
        Assert.That(string.Concat(page.Nodes.Select(n => n.TextContent)), Does.Not.Contain("icence").And.Not.Contain("icense"));
    }

    /// <summary>A plan file that ended is told in plan words, not with the log's "license expired" text.</summary>
    [Test]
    public void EndedPlanFileIsToldInPlanWords()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        this._settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(10, "The license of Friends expired on 2026-11-30: up to 10 players at once.", "1234567890abcdef", "license.hnmo", true));
        var page = this._context.Render<Licence>();
        Assert.That(page.Find("#server-plan-name").TextContent, Is.EqualTo("Current plan: Community"));
        Assert.That(page.Find("#server-plan-problem").TextContent, Does.Contain("Your paid plan ended on 30/11/2026").And.Contain("Community plan"));
        Assert.That(string.Concat(page.Nodes.Select(n => n.TextContent)), Does.Not.Contain("license").And.Not.Contain("expired"));
    }

    /// <summary>Each reason the log gives for an unusable plan file is told in plan words, in English and Vietnamese.</summary>
    /// <param name="logMessage">The plan check's message (written for the log).</param>
    /// <param name="expectedEn">What the English text says.</param>
    [TestCase("The license of A expired on 2026-11-30: up to 10 players at once.", "ended on 30/11/2026")]
    [TestCase("The license of A is for another computer (this one is m): up to 10 players at once.", "another computer")]
    [TestCase("The license of A doesn't include this season (s9): up to 10 players at once.", "doesn't cover this season")]
    [TestCase("The license's signature is not valid: up to 10 players at once.", "isn't genuine")]
    [TestCase("The HNMO developer withdrew this licence: up to 10 players at once.", "withdrew this plan")]
    [TestCase("The license allows no players; ignored.", "allows no players")]
    [TestCase("License file found (restart to apply).", "restart HNMO")]
    [TestCase("Licensed to A: up to 50 players at once.", "doesn't raise the limits")]
    [TestCase("The license file can't be read: up to 10 players at once.", "can't be read")]
    public void PlanProblemsUsePlanWords(string logMessage, string expectedEn)
    {
        var (en, vi) = ServerPlanText.Problem(new LicenseStatusInfo(10, logMessage, "m", "license.hnmo", true));
        Assert.That(en, Does.Contain(expectedEn).And.Contain("Community plan"));
        Assert.That(vi, Does.Contain("gói Cộng đồng").And.Not.Contain("giấy phép").And.Not.Contain("đã dừng gói này"));
        Assert.That(en + vi, Does.Not.Contain("licen").IgnoreCase.And.Not.Contain("expired"));
        Assert.That(ServerPlanText.Problem(new LicenseStatusInfo(10, logMessage, "m", "license.hnmo", true), freeLimitsNow: false).En, Does.Not.Contain("Community plan"));
    }

    /// <summary>The menu says "Server plan" / "Gói máy chủ"; searching for the old name still finds the page.</summary>
    /// <param name="query">What a person types in the header search.</param>
    [TestCase("licence")]
    [TestCase("License")]
    [TestCase("giấy phép")]
    [TestCase("server plan")]
    [TestCase("gói server")]
    public void MenuSaysServerPlanAndOldNameStillFindsIt(string query)
    {
        var entry = AdminNavCatalog.FindByRoute("server-plan")!;
        Assert.That((entry.TitleEn, entry.TitleVi), Is.EqualTo(("Server plan", "Gói server")));
        Assert.That(AdminNavHints.All["server-plan"], Is.EqualTo(("Your plan and its limits", "Gói đang dùng và giới hạn")));
        Assert.That(entry.TitleEn + entry.TitleVi + entry.DescriptionEn + entry.DescriptionVi, Does.Not.Contain("licen").IgnoreCase.And.Not.Contain("giấy phép"));
        Assert.That(AdminNavCatalog.Search(query).Select(e => e.Route), Does.Contain("server-plan"));
        Assert.That(AdminNavCatalog.FindByRoute("licence"), Is.Null, "the old address is a redirect, not a menu entry");
    }

    /// <summary>The old address /licence still opens the page, under its new address /server-plan.</summary>
    [Test]
    public void OldAddressOpensServerPlan()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var navigation = this._context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        navigation.NavigateTo("licence");
        this._context.Render<Licence>();
        Assert.That(navigation.Uri, Does.EndWith("/server-plan"));
    }

    /// <summary>A bank transfer that waits is shown again with its VietQR, account, amount and note.</summary>
    [Test]
    public void PendingBankTransferShowsItsQr()
    {
        this.UseHubWithCachedPackages();
        DeveloperHub.ChangeState(s => s.Purchase = new DeveloperHubPurchase
        {
            PackageId = "standard-year",
            Provider = "bank",
            StartedUtc = DateTime.UtcNow,
            NextCheckUtc = DateTime.UtcNow.AddHours(1),
            LastCheckUtc = DateTime.UtcNow,
            Bank = new HubBankTransfer("970436", "Vietcombank", "0011001234567", "NGUYEN VAN A", 4_990_000, "HNMO O1A2B3", "O1A2B3"),
        });
        var page = this._context.Render<Licence>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#licence-bank"), Has.Count.EqualTo(1)));
        Assert.That(page.Find("#bank-account").TextContent, Is.EqualTo("0011001234567"));
        Assert.That(page.Find("#bank-note").TextContent, Is.EqualTo("HNMO O1A2B3"));
        Assert.That(page.Find("#bank-amount").TextContent, Does.Contain("4.990.000"));
        Assert.That(page.Find("#licence-bank").InnerHtml, Does.Contain("<svg"));
        Assert.That(page.Find("#licence-waiting").TextContent, Does.Contain("confirms the transfer"));
    }

    /// <summary>A folders package that passes the limit is shown but cannot be bought; the page says how many folders can still be added; PayOS is not offered for add-ons.</summary>
    [Test]
    public void FoldersPackagesThatDoNotFitAreDisabled()
    {
        this.UseHubWithCachedPackages(FoldersCatalogue);
        this._settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(100, "Licensed.", "1234567890abcdef", "license.hnmo", true, true, "Host", null, null, 48));
        var page = this._context.Render<Licence>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#licence-addons .licence-package"), Has.Count.EqualTo(2)));
        Assert.That(page.Find("[data-package='folders-2'] .licence-folders-left").GetAttribute("data-remaining"), Is.EqualTo("2"));
        Assert.That(page.Find("[data-package='folders-2'] .licence-buy-card").HasAttribute("disabled"), Is.False);
        Assert.That(page.Find("[data-package='folders-5'] .licence-buy-card").HasAttribute("disabled"), Is.True);
        Assert.That(page.Find("[data-package='folders-5'] .licence-buy-bank").HasAttribute("disabled"), Is.True);
        Assert.That(page.Find("[data-package='folders-5'] .licence-folders-left").TextContent, Does.Contain("2 more folder"));
        Assert.That(page.FindAll("#licence-addons .licence-buy-payos"), Is.Empty, "no PayOS for add-ons");
    }

    /// <summary>Money received but not issued shows a review notice (not "paid" and not an error), and a plain waiting text before the hub confirms.</summary>
    [Test]
    public void WaitingShowsNeutralThenReviewStatus()
    {
        this.UseHubWithCachedPackages();
        DeveloperHub.ChangeState(s => s.Purchase = new DeveloperHubPurchase
        {
            PackageId = "standard-year",
            Provider = "stripe",
            Order = "O9",
            StartedUtc = DateTime.UtcNow,
            NextCheckUtc = DateTime.UtcNow.AddHours(1),
            LastCheckUtc = DateTime.UtcNow,
        });
        var page = this._context.Render<Licence>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#licence-purchase-status"), Has.Count.EqualTo(1)));
        Assert.That(page.Find("#licence-purchase-status").TextContent, Does.Contain("Waiting for the hub to confirm"));
        Assert.That(page.Find("#licence-purchase-status").TextContent, Does.Not.Contain("received"));

        DeveloperHub.ChangeState(s => s.Purchase!.HubStatus = "needs-review");
        var again = this._context.Render<Licence>();
        again.WaitForAssertion(() => Assert.That(again.Find("#licence-purchase-status").TextContent, Does.Contain("payment was received").And.Contain("refunded by hand")));
    }

    /// <summary>MainLayout suppresses duplicate heartbeat banner on /server-plan (L4).</summary>
    [Test]
    public void HeartbeatBannerCopyAlignedAndNoStoppedWording()
    {
        var hub = new DeveloperHubState
        {
            HeartbeatStatus = "concurrent-flagged",
            HeartbeatConcurrentFlag = true,
        };
        var alert = ServerPlanText.HeartbeatAlert(hub);
        Assert.That(alert, Is.Not.Null);
        Assert.That(alert!.Value.En, Does.Contain("Second-computer add-on"));
        Assert.That(alert.Value.Vi, Does.Contain("mua thêm gói Máy thứ hai"));

        var layoutText = File.ReadAllText(FindRepositoryFile("server/src/Web/AdminPanel/Components/Layout/MainLayout.razor"));
        Assert.That(layoutText, Does.Contain("!this.IsServerPlanRoute && ServerPlanText.HeartbeatAlert"));
    }

    private static string FindRepositoryFile(string relativePath)
    {
        for (var dir = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relativePath);
    }

    private static void AssertNoOldWords(string markup, string language, string when)
    {
        // The page's own element ids and classes keep their licence names; only what a person reads counts here.
        var parser = new AngleSharp.Html.Parser.HtmlParser();
        var document = parser.ParseDocument("<body>" + markup + "</body>");
        var texts = new List<string> { document.Body!.TextContent };
        texts.AddRange(document.All.SelectMany(e => new[] { e.GetAttribute("title"), e.GetAttribute("placeholder") }).OfType<string>());
        var words = language == "vi"
            ? new[] { "giấy phép", "dùng thử", "gia hạn", "hết hạn", "bản quyền" }
            : new[] { "licence", "license", "trial", "renew", "expired", "expire" };
        foreach (var text in texts)
        {
            foreach (var word in words)
            {
                Assert.That(text, Does.Not.Contain(word).IgnoreCase, $"{language} {when}: \"{word}\" in \"{text.Trim()}\"");
            }
        }
    }

    private static void AssertNoPricesOrUpgradeWording(string markup, string language, string when)
    {
        var parser = new AngleSharp.Html.Parser.HtmlParser();
        var document = parser.ParseDocument("<body>" + markup + "</body>");
        var texts = new List<string> { document.Body!.TextContent };
        texts.AddRange(document.All.SelectMany(e => new[] { e.GetAttribute("title"), e.GetAttribute("placeholder") }).OfType<string>());
        var forbidden = language == "vi"
            ? new[] { "Nâng cấp", "Các gói trả phí", "Gói miễn phí", "Gói hiện tại: Miễn phí", "₫", "VND", "A$", "US$" }
            : new[] { "Upgrade", "Paid plans", "Free plan", "Current plan: Free", "₫", "VND", "A$", "US$" };
        foreach (var text in texts)
        {
            foreach (var token in forbidden)
            {
                Assert.That(text, Does.Not.Contain(token).IgnoreCase, $"{language} {when}: \"{token}\" in \"{text.Trim()}\"");
            }
        }
    }

    private void UseHubWithCachedPackages(string catalogue = Catalogue)
    {
        // A loopback hub nobody answers: the fresh cache keeps the page from calling it.
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "http://127.0.0.1:9");
        DeveloperHub.ChangeState(s =>
        {
            s.PackagesJson = catalogue;
            s.PackagesFetchedUtc = DateTime.UtcNow;
        });
    }

    private static void ApplySignedFeaturePolicy(
        bool enforceFeatureGates,
        IReadOnlyList<string>? globalDisable = null,
        IReadOnlyList<string>? disabledFeatures = null,
        IReadOnlyList<string>? enabledFeatures = null,
        long revision = 1)
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        var pw = new PemWriter(sw);
        pw.WriteObject(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public));
        pw.Writer.Flush();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(Encoding.UTF8.GetBytes(sw.ToString()));

        var now = DateTimeOffset.UtcNow;
        var globalList = globalDisable ?? [];
        var disabledList = disabledFeatures ?? [];
        var enabledList = enabledFeatures ?? [];
        var payloadObj = new
        {
            version = 1,
            machine = DeveloperHub.MachineId,
            enforceFeatureGates,
            globalDisable = globalList,
            enabledFeatures = enabledList,
            disabledFeatures = disabledList,
            revision,
            issuedAt = now.AddMinutes(-1).ToString("O"),
            expiresAt = now.AddDays(13).ToString("O"),
        };

        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payloadObj));
        var domainPrefix = FeaturePolicyVerifier.FeaturePolicyDomainPrefix;
        var signingInput = new byte[domainPrefix.Length + payloadBytes.Length];
        domainPrefix.CopyTo(signingInput);
        payloadBytes.CopyTo(signingInput.AsSpan(domainPrefix.Length));

        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)kp.Private);
        signer.BlockUpdate(signingInput, 0, signingInput.Length);
        var envelopeJson = JsonSerializer.Serialize(new
        {
            version = 1,
            machine = DeveloperHub.MachineId,
            enforceFeatureGates,
            globalDisable = globalList,
            enabledFeatures = enabledList,
            disabledFeatures = disabledList,
            revision,
            issuedAt = now.AddMinutes(-1).ToString("O"),
            expiresAt = now.AddDays(13).ToString("O"),
            payload = Convert.ToBase64String(payloadBytes),
            signature = Convert.ToBase64String(signer.GenerateSignature()),
        });

        var policyNode = JsonNode.Parse(envelopeJson)!.AsObject();
        DeveloperHub.ChangeState(s =>
        {
            s.FeaturePolicy = policyNode;
            s.FeaturePolicyRevision = revision;
            s.FeaturePolicyIssuedAtUtc = now.AddMinutes(-1).ToString("O");
            s.LastVerifiedGlobalDisable = [.. globalList];
            s.LastVerifiedDisabledFeatures = [.. disabledList];
        });
    }

    private static EffectiveFeaturePolicyState MakeVerifiedPolicyState(
        bool enforceFeatureGates,
        IReadOnlyList<string>? globalDisable = null,
        IReadOnlyList<string>? disabledFeatures = null,
        IReadOnlyList<string>? enabledFeatures = null)
    {
        var now = DateTimeOffset.UtcNow;
        return SignedFeaturePolicyEvaluator.ToEffectiveState(new FeaturePolicyValidationResult(
            FeaturePolicyStatus.Valid,
            true,
            "ok",
            new FeaturePolicyClaims(
                1,
                DeveloperHub.MachineId,
                enforceFeatureGates,
                globalDisable ?? [],
                enabledFeatures ?? [],
                disabledFeatures ?? [],
                1,
                now.AddMinutes(-1),
                now.AddDays(14))));
    }

    /// <summary>When <c>enforceFeatureGates</c> is off (default), Hub internals stay hidden, the plan card states all features are included, linked add-ons stay hidden, and Hub kill-switches still hide killed add-ons.</summary>
    [Test]
    public void FeatureGatesDefaultOffHidesFeatureAddOnsAndRespectsHubPolicy()
    {
        var stateFile = Path.Combine(this._dir.FullName, "feature-gate-state.json");
        Licence.FeatureGateStatePathForTests = () => stateFile;
        try
        {
            const string gatedOffCatalogue = """
                {"enforceFeatureGates":false,"packages":[
                  {"id":"standard-year","kind":"plan","name":{"en":"Standard"},"description":{"en":"Plan"},"maxPlayers":200,"seasons":["s6"],"billing":"year","durationDays":365,"prices":{"vnd":4990000},"order":1},
                  {"id":"players-100","kind":"addon","addon":"players","name":{"en":"+100 players"},"description":{"en":"More players"},"addPlayers":100,"billing":"once","prices":{"vnd":990000},"order":2},
                  {"id":"addon-payments-vip","kind":"addon","addon":"feature","featureKey":"payments-vip","name":{"en":"VIP Unlock"},"description":{"en":"VIP gate"},"billing":"once","prices":{"vnd":500000},"order":3}
                ],"providers":{"stripe":true,"payos":false,"bank":true}}
                """;
            this.UseHubWithCachedPackages(gatedOffCatalogue);
            this._settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(100, "Licensed.", "1234567890abcdef", "license.hnmo", true, true, "Host"));

            var page = this._context.Render<Licence>();
            page.WaitForAssertion(() => Assert.That(page.FindAll("#licence-addons .licence-package"), Has.Count.EqualTo(1)));
            Assert.That(page.FindAll("#server-plan-feature-switches"), Is.Empty);
            Assert.That(page.FindAll("#server-plan-override-pause"), Is.Empty);
            Assert.That(page.Find("#server-plan-limits").TextContent, Does.Contain("All features included"));
            Assert.That(page.Markup, Does.Not.Contain("enforceFeatureGates").IgnoreCase
                .And.Not.Contain("globalDisable").IgnoreCase
                .And.Not.Contain("Feature Switches & Host Policy").IgnoreCase
                .And.Not.Contain("Local Pause Only").IgnoreCase);
            Assert.That(page.FindAll("#licence-addons [data-package='addon-payments-vip']"), Is.Empty);

            const string gatedOnWithKillCatalogue = """
                {"packages":[
                  {"id":"standard-year","kind":"plan","name":{"en":"Standard"},"description":{"en":"Plan"},"maxPlayers":200,"seasons":["s6"],"billing":"year","durationDays":365,"prices":{"vnd":4990000},"order":1},
                  {"id":"players-100","kind":"addon","addon":"players","name":{"en":"+100 players"},"description":{"en":"More players"},"addPlayers":100,"billing":"once","prices":{"vnd":990000},"order":2},
                  {"id":"addon-payments-vip","kind":"addon","addon":"feature","featureKey":"payments-vip","name":{"en":"VIP Unlock"},"description":{"en":"VIP gate"},"billing":"once","prices":{"vnd":500000},"order":3},
                  {"id":"addon-directory","kind":"addon","addon":"feature:directory","name":{"en":"Directory"},"description":{"en":"Public listing"},"billing":"once","prices":{"vnd":300000},"order":4}
                ],"providers":{"stripe":true,"payos":false,"bank":true}}
                """;
            DeveloperHub.ResetShopCache();
            this.UseHubWithCachedPackages(gatedOnWithKillCatalogue);
            ApplySignedFeaturePolicy(enforceFeatureGates: true, globalDisable: ["directory"]);
            var gatedPage = this._context.Render<Licence>();
            gatedPage.WaitForAssertion(() => Assert.That(gatedPage.FindAll("#licence-addons [data-package='addon-payments-vip']"), Has.Count.EqualTo(1)));
            Assert.That(gatedPage.FindAll("#licence-addons [data-package='addon-directory']"), Is.Empty, "globally killed feature add-on must stay hidden");
            Assert.That(gatedPage.FindAll("#server-plan-feature-switches"), Is.Empty);
            Assert.That(gatedPage.Markup, Does.Not.Contain("enforceFeatureGates").IgnoreCase
                .And.Not.Contain("globalDisable").IgnoreCase
                .And.Not.Contain("Feature Switches & Host Policy").IgnoreCase
                .And.Not.Contain("Local Pause Only").IgnoreCase);
        }
        finally
        {
            Licence.FeatureGateStatePathForTests = null;
        }
    }

    /// <summary>Fresh offline hosts see "Seasons: 1 at a time" with a link to Google sign-in across all 4 realms, on both Community and empty-season Paid cards.</summary>
    /// <param name="language">en or vi.</param>
    /// <param name="paidWithEmptySeasons">Whether to render a valid Paid plan with no season restriction list.</param>
    /// <param name="realm">Configured realm to test.</param>
    [TestCase("en", false, "s6")]
    [TestCase("vi", false, "s6")]
    [TestCase("en", false, "s9")]
    [TestCase("vi", false, "s9")]
    [TestCase("en", false, "arena")]
    [TestCase("vi", false, "arena")]
    [TestCase("en", false, "classic")]
    [TestCase("vi", false, "classic")]
    [TestCase("en", true, "s6")]
    [TestCase("vi", true, "s6")]
    public void FreshOfflineInstallShowsOneSeasonAtATimeAndGoogleLink(string language, bool paidWithEmptySeasons, string realm)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var vi = language == "vi";
        this._settingsMock.Setup(s => s.Load()).Returns(new HostSettings
        {
            SeasonSixEnabled = realm == "s6" || realm == "arena",
            SeasonNineEnabled = realm == "s9" || realm == "arena",
            ArenaEnabled = realm == "arena",
            ClassicEnabled = realm == "classic",
        });
        if (paidWithEmptySeasons)
        {
            this._settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>()))
                .Returns(new LicenseStatusInfo(200, "Licensed.", "1234567890abcdef", "license.hnmo", true, true, "Friends", null, []));
        }

        var page = this._context.Render<Licence>();
        var seasonsLine = page.Find("#server-plan-seasons").TextContent;
        Assert.That(seasonsLine, Does.Contain(vi ? "Season: mỗi lần 1 season" : "Seasons: 1 at a time"));
        Assert.That(seasonsLine, Does.Not.Contain(vi ? "Season: tất cả" : "Seasons: all"));
        Assert.That(page.Find("#server-plan-limits").TextContent, Does.Contain(vi ? "Bao gồm mọi tính năng" : "All features included"));
        var link = page.Find("#server-plan-google-link");
        Assert.That(link.GetAttribute("href"), Is.EqualTo("login"));
        Assert.That(link.TextContent, Is.EqualTo(vi ? "đăng nhập Google để mở tất cả" : "sign in with Google for all seasons"));
        if (!paidWithEmptySeasons)
        {
            Assert.That(page.Find("#server-plan-name").TextContent, Is.EqualTo(vi ? "Gói hiện tại: Cộng đồng" : "Current plan: Community"));
            Assert.That(page.Markup, Does.Not.Contain(vi ? "mọi season" : "in every season"));
            Assert.That(page.Markup, Does.Contain(vi ? "Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic." : "Arena needs one other season on: Season 6.3, Season 9 or Classic."));
            AssertNoOldWords(page.Markup, language, $"fresh offline community ({realm})");
            AssertNoPricesOrUpgradeWording(page.Markup, language, $"fresh offline community ({realm})");
        }
    }

    /// <summary>Google-linked hosts see "Seasons: all" on both Free and empty-season Paid cards.</summary>
    /// <param name="language">en or vi.</param>
    /// <param name="paidWithEmptySeasons">Whether to render a valid Paid plan with no season restriction list.</param>
    [TestCase("en", false)]
    [TestCase("vi", false)]
    [TestCase("en", true)]
    [TestCase("vi", true)]
    public void GoogleLinkedInstallShowsAllSeasons(string language, bool paidWithEmptySeasons)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var vi = language == "vi";
        var linkService = new Mock<IHostHubLinkService>();
        linkService.Setup(s => s.GetOfflineStatus())
            .Returns(new HostHubLinkStatus(true, "acct-1", "h***@example.com", ["s6", "s9", "arena", "classic"], null, "Linked"));
        this._context.Services.AddSingleton(linkService.Object);
        if (paidWithEmptySeasons)
        {
            this._settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>()))
                .Returns(new LicenseStatusInfo(200, "Licensed.", "1234567890abcdef", "license.hnmo", true, true, "Friends", null, []));
        }

        var page = this._context.Render<Licence>();
        Assert.That(page.Find("#server-plan-seasons").TextContent.Trim(), Is.EqualTo(vi ? "Season: tất cả" : "Seasons: all"));
        Assert.That(page.FindAll("#server-plan-google-link"), Is.Empty);
    }

    /// <summary>Grandfathered pre-1.0.8 hosts see their verified grandfathered seasons cleanly without claiming "Seasons: all".</summary>
    /// <param name="language">en or vi.</param>
    /// <returns>The task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task GrandfatheredInstallShowsVerifiedSeasonsCleanlyAsync(string language)
    {
        var previousSealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        var previousSettingsEnv = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        var sealDir = Directory.CreateTempSubdirectory("hnmo-licence-gf-seal-");
        var appRoot = Directory.CreateTempSubdirectory("hnmo-licence-gf-root-");
        var appDir = Directory.CreateDirectory(Path.Combine(appRoot.FullName, "app"));
        var saveDir = Path.Combine(appDir.FullName, "save");
        Directory.CreateDirectory(saveDir);
        GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir.FullName;
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, null);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        try
        {
            var seeded = GrandfatherSealStore.EvaluateOrRecordFirstStart(saveDir, static _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine]);
            Assert.That(seeded, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }));
            HostSettingsStore.Save(Path.Combine(saveDir, HostSettingsStore.FileName), new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
            });

            await using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.Services.AddLogging();
            ctx.Services.AddToasts();
            ctx.Services.AddSingleton<IHostSettingsService>(new HostSettingsService(appDir.FullName));
            ctx.AddAdministratorAuthorization();
            ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var page = ctx.Render<Licence>();
            var seasonsLine = page.Find("#server-plan-seasons").TextContent;
            var vi = language == "vi";
            Assert.That(seasonsLine, Does.Contain("Season 6.3, Season 9"));
            Assert.That(seasonsLine, Does.Contain(vi ? "giữ nguyên từ cấu hình trước" : "kept from earlier setup"));
            Assert.That(seasonsLine, Does.Not.Contain(vi ? "Season: tất cả" : "Seasons: all"));
            Assert.That(seasonsLine, Does.Not.Contain(vi ? "mỗi lần 1 season" : "1 at a time"));
            Assert.That(page.FindAll("#server-plan-google-link"), Is.Empty);
        }
        finally
        {
            GrandfatherSealStore.StoreDirectoryOverrideForTests = previousSealDir;
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, previousSettingsEnv);
            try
            {
                sealDir.Delete(recursive: true);
            }
            catch
            {
            }

            try
            {
                appRoot.Delete(recursive: true);
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// Failing-first i471 test: a new server without a Google account shows 3 players, 1 season,
    /// 10 bots, and closed functions on <c>/server-plan</c> (never "Up to 10 players" or "All features included").
    /// </summary>
    /// <param name="language">en or vi.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void UnlinkedNewServerShowsThreePlayersOneSeasonTenBotsAndClosedFunctions(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var vi = language == "vi";
        HostFeatureSource.Use(now => new HostFeatureRules(false, null, now));

        var page = this._context.Render<Licence>();
        Assert.That(page.Find("#server-plan-name").TextContent, Is.EqualTo(vi ? "Gói hiện tại: Cộng đồng" : "Current plan: Community"));

        var limits = page.Find("#server-plan-limits").TextContent;
        Assert.That(limits, Does.Contain(vi ? "Tối đa 3 người chơi cùng lúc" : "Up to 3 players at once"));
        Assert.That(limits, Does.Contain(vi ? "Season: mỗi lần 1 season" : "Seasons: 1 at a time"));
        Assert.That(limits, Does.Contain(vi ? "Tối đa 10 bot mỗi season" : "Up to 10 bots per season"));
        Assert.That(limits, Does.Contain(vi ? "Một số chức năng bị khoá" : "Some functions stay closed"));
        Assert.That(limits, Does.Not.Contain(vi ? "Tối đa 10 người chơi" : "Up to 10 players"));
        Assert.That(limits, Does.Not.Contain(vi ? "Bao gồm mọi tính năng" : "All features included"));

        var licenseStatus = page.Find("#license-status").TextContent;
        Assert.That(licenseStatus, Does.Contain(vi ? "3 người chơi" : "3 players"));
        Assert.That(licenseStatus, Does.Not.Contain(vi ? "10 người chơi" : "10 players"));
    }

    /// <summary>
    /// Failing-first i471 test: a server updated from 1.0.8 without a Google account keeps 10 players
    /// and all features until its 14-day notice date ends, and the Server plan page says so in EN and VI.
    /// </summary>
    /// <param name="language">en or vi.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void UpdatedServerInNoticeWindowKeepsTenPlayersUntilCutoffDate(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var vi = language == "vi";
        var oldRecords = LicenceHighWaterStore.StoreDirectoryOverrideForTests;
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = Path.Combine(this._dir.FullName, "records");
        try
        {
            DeveloperHub.NoteHostRulesStart(DateTimeOffset.UtcNow, wasInUse: true);
            HostFeatureSource.Use(DeveloperHub.EvaluateHostRules);
            var expectedDate = DeveloperHub.HostRulesNoticeEndsUtc()!.Value
                .ToLocalTime()
                .ToString(vi ? "dd/MM/yyyy" : "d MMM yyyy", CultureInfo.InvariantCulture);

            var page = this._context.Render<Licence>();
            var limits = page.Find("#server-plan-limits").TextContent;
            Assert.That(limits, Does.Contain(vi ? "Tối đa 10 người chơi cùng lúc" : "Up to 10 players at once"));
            Assert.That(limits, Does.Contain(expectedDate));
            Assert.That(limits, Does.Contain("3"));
            Assert.That(limits, Does.Contain(vi ? "Bao gồm mọi tính năng đến ngày" : "All features included until"));

            var licenseStatus = page.Find("#license-status").TextContent;
            Assert.That(licenseStatus, Does.Contain(vi ? "10 người chơi" : "10 players"));
            Assert.That(licenseStatus, Does.Contain(expectedDate));
        }
        finally
        {
            LicenceHighWaterStore.StoreDirectoryOverrideForTests = oldRecords;
            LicenceHighWaterStore.ClearReadCache();
        }
    }

    /// <summary>
    /// When a Google account is linked, the Community plan shows 10 players, all seasons, and all features included.
    /// </summary>
    /// <param name="language">en or vi.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void GoogleLinkedCommunityPlanShowsTenPlayersAllSeasonsAndAllFeatures(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var vi = language == "vi";
        this.LinkServer(true);
        HostFeatureSource.Use(now => new HostFeatureRules(true, null, now));

        var page = this._context.Render<Licence>();
        var limits = page.Find("#server-plan-limits").TextContent;
        Assert.That(limits, Does.Contain(vi ? "Tối đa 10 người chơi cùng lúc" : "Up to 10 players at once"));
        Assert.That(limits, Does.Contain(vi ? "Season: tất cả" : "Seasons: all"));
        Assert.That(limits, Does.Contain(vi ? "Bao gồm mọi tính năng" : "All features included"));
        Assert.That(page.FindAll("#server-plan-bots"), Is.Empty);
    }

    /// <summary>Plugins page shows no policy banner normally and plain safety text when a kill-switch is active.</summary>
    /// <param name="language">en or vi.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void PluginsBannerShowsOnlyWhenKillSwitchActiveWithoutInternals(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var stateFile = Path.Combine(this._dir.FullName, "plugins-fg-state.json");
        Licence.FeatureGateStatePathForTests = () => stateFile;
        try
        {
            var provider = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
            var gameConfig = new HNMO.DataModel.Configuration.GameConfiguration();
            var source = new Mock<HNMO.Persistence.IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<System.Threading.CancellationToken>())).ReturnsAsync(gameConfig);
            var manager = new HNMO.PlugIns.PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null);
            var ops = new HNMO.Web.AdminPanel.Operations.PluginWriteOperations(
                provider,
                source.Object,
                manager,
                HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor(),
                new HNMO.Web.AdminPanel.Operations.AdminChangeConfirmation(TimeProvider.System),
                new HNMO.Web.AdminPanel.Operations.AdminWriteSettings { ReadOnly = false });
            this._context.Services.AddSingleton(new PlugInController(
                source.Object,
                Mock.Of<HNMO.Web.Shared.Components.Modal.IModalService>(),
                provider,
                ops,
                Mock.Of<HNMO.Web.Shared.Components.Toast.IToastService>()));
            this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Form.DataTable<HNMO.Web.Shared.Models.PlugInConfigurationViewItem>>();

            var cleanPage = this._context.Render<Plugins>();
            Assert.That(cleanPage.FindAll("#plugins-feature-gate-banner"), Is.Empty);

            var vi = language == "vi";
            var safetyText = vi ? "Đã tạm tắt bởi HNMO vì lý do an toàn." : "Turned off by HNMO for safety.";
            var pausedText = vi ? "Bạn đã tạm dừng (Cài đặt server)." : "Paused by you (Server settings).";

            // Local pause only -> shows "Paused by you (Server settings)." and links to host-settings#settings-paused-features.
            HubFeaturePolicyAdapter.SaveHostPauses(stateFile, ["directory"]);
            var pausedPage = this._context.Render<Plugins>();
            var pausedBanner = pausedPage.Find("#plugins-feature-gate-banner");
            Assert.That(pausedBanner.TextContent, Does.Contain(pausedText).And.Not.Contain(safetyText));
            Assert.That(pausedBanner.QuerySelector("a[href='host-settings#settings-paused-features']"), Is.Not.Null);

            // Hub kill-switch only -> shows "Turned off by HNMO for safety." and NOT "Paused by you".
            HubFeaturePolicyAdapter.SaveHostPauses(stateFile, []);
            ApplySignedFeaturePolicy(enforceFeatureGates: false, globalDisable: ["directory"]);
            var killedPage = this._context.Render<Plugins>();
            var banner = killedPage.Find("#plugins-feature-gate-banner").TextContent;
            Assert.That(banner, Does.Contain(safetyText).And.Not.Contain(pausedText));
            Assert.That(banner, Does.Not.Contain("globalDisable").IgnoreCase
                .And.Not.Contain("Hub kill-switch").IgnoreCase
                .And.Not.Contain("Hub feature gates").IgnoreCase
                .And.Not.Contain("View hub policy").IgnoreCase
                .And.Not.Contain("directory").IgnoreCase);

            // Both active -> shows both distinct messages.
            HubFeaturePolicyAdapter.SaveHostPauses(stateFile, ["directory"]);
            var bothPage = this._context.Render<Plugins>();
            var bothBanner = bothPage.Find("#plugins-feature-gate-banner").TextContent;
            Assert.That(bothBanner, Does.Contain(safetyText).And.Contain(pausedText));
        }
        finally
        {
            Licence.FeatureGateStatePathForTests = null;
        }
    }

    /// <summary>Matches Hub shop schema: <c>addon: "feature"</c> with <c>features: [...]</c> arrays are shown when gates are ON and hidden when OFF, empty, or killed by parent/sub-feature in <c>globalDisable</c> or <c>disabledFeatures</c>.</summary>
    [Test]
    public void HubFeaturesArraySchemaRespectsGatesEmptyAndKillSwitches()
    {
        static HubLicencePackage MakeFeatureAddon(string id, string addon = "feature") =>
            new(
                id,
                "addon",
                id,
                id,
                "Feature add-on",
                "Gói tính năng",
                0,
                0,
                ["s6"],
                "once",
                null,
                new Dictionary<string, long>(StringComparer.Ordinal) { ["vnd"] = 500_000 },
                false,
                1,
                addon);

        var packPkg = MakeFeatureAddon("addon-pack");
        var emptyPkg = MakeFeatureAddon("addon-empty");
        var legacyKeyPkg = MakeFeatureAddon("addon-legacy-key");
        var legacyGatePkg = MakeFeatureAddon("addon-legacy-gate");
        var legacySuffixPkg = MakeFeatureAddon("addon-legacy-suffix", "feature:directory");

        const string basePackages = """
            [
              {"id":"addon-pack","kind":"addon","addon":"feature","features":["scale-bots","ultimate-autoplay:boss-alerts"]},
              {"id":"addon-empty","kind":"addon","addon":"feature","features":[]},
              {"id":"addon-legacy-key","kind":"addon","addon":"feature","featureKey":"payments-vip"},
              {"id":"addon-legacy-gate","kind":"addon","addon":"feature","featureGate":"studio-content"},
              {"id":"addon-legacy-suffix","kind":"addon","addon":"feature:directory"}
            ]
            """;

        var offSnap = HubFeaturePolicyAdapter.Read(
            $$"""{"packages":{{basePackages}}}""",
            MakeVerifiedPolicyState(enforceFeatureGates: false));
        Assert.That(offSnap.ShouldShowAddon(packPkg), Is.False, "gates OFF must hide features[] add-on");
        Assert.That(offSnap.ShouldShowAddon(emptyPkg), Is.False);

        var unsignedOnSnap = HubFeaturePolicyAdapter.Read(
            $$"""{"enforceFeatureGates":true,"packages":{{basePackages}}}""");
        Assert.That(unsignedOnSnap.EnforceFeatureGates, Is.False, "unsigned packagesJson must not enable gates");
        Assert.That(unsignedOnSnap.ShouldShowAddon(packPkg), Is.False);

        var onSnap = HubFeaturePolicyAdapter.Read(
            $$"""{"packages":{{basePackages}}}""",
            MakeVerifiedPolicyState(enforceFeatureGates: true));
        Assert.That(onSnap.ShouldShowAddon(packPkg), Is.True, "gates ON with no killed features should show features[] add-on");
        Assert.That(onSnap.AddOnFeatureKeyLists["addon-pack"], Is.EqualTo(new[] { "scale-bots", "ultimate-autoplay:boss-focus" }));
        Assert.That(onSnap.ShouldShowAddon(emptyPkg), Is.False, "addon:'feature' with empty features[] must stay hidden");
        Assert.That(onSnap.ShouldShowAddon(legacyKeyPkg), Is.True);
        Assert.That(onSnap.ShouldShowAddon(legacyGatePkg), Is.True);
        Assert.That(onSnap.ShouldShowAddon(legacySuffixPkg), Is.True);

        var globalParentKilled = HubFeaturePolicyAdapter.Read(
            $$"""{"packages":{{basePackages}}}""",
            MakeVerifiedPolicyState(enforceFeatureGates: true, globalDisable: ["ultimate-autoplay"]));
        Assert.That(globalParentKilled.ShouldShowAddon(packPkg), Is.False, "parent in globalDisable must hide sub-feature");

        var globalSubKilled = HubFeaturePolicyAdapter.Read(
            $$"""{"packages":{{basePackages}}}""",
            MakeVerifiedPolicyState(enforceFeatureGates: true, globalDisable: ["ultimate-autoplay:boss-alerts"]));
        Assert.That(globalSubKilled.ShouldShowAddon(packPkg), Is.False, "exact sub-feature in globalDisable must hide add-on");

        var hostDisabledFirst = HubFeaturePolicyAdapter.Read(
            $$"""{"packages":{{basePackages}}}""",
            MakeVerifiedPolicyState(enforceFeatureGates: true, disabledFeatures: ["scale-bots"]));
        Assert.That(hostDisabledFirst.ShouldShowAddon(packPkg), Is.False, "host disabledFeatures on first entry must hide add-on");

        var hostDisabledSub = HubFeaturePolicyAdapter.Read(
            $$"""{"packages":{{basePackages}}}""",
            MakeVerifiedPolicyState(enforceFeatureGates: true, disabledFeatures: ["ultimate-autoplay:boss-alerts"]));
        Assert.That(hostDisabledSub.ShouldShowAddon(packPkg), Is.False, "host disabledFeatures on sub-feature must hide add-on");
    }

    /// <summary>Rendered <c>&lt;Licence /&gt;</c> honours Hub <c>features: [...]</c> arrays on add-on cards.</summary>
    [Test]
    public void RenderedLicencePageFiltersFeaturesArrayAddOnsByPolicy()
    {
        const string catalogueJson = """
            {
              "enforceFeatureGates": true,
              "disabledFeatures": ["ultimate-autoplay:boss-alerts"],
              "packages": [
                {"id":"standard-year","kind":"plan","name":{"en":"Standard"},"description":{"en":"Plan"},"maxPlayers":200,"seasons":["s6"],"billing":"year","durationDays":365,"prices":{"vnd":4990000},"order":1},
                {"id":"addon-bots","kind":"addon","addon":"feature","features":["scale-bots"],"name":{"en":"Scale Bots"},"description":{"en":"Bots"},"billing":"once","prices":{"vnd":400000},"order":2},
                {"id":"addon-mixed","kind":"addon","addon":"feature","features":["scale-bots","ultimate-autoplay:boss-alerts"],"name":{"en":"Boss Bundle"},"description":{"en":"Bundle"},"billing":"once","prices":{"vnd":600000},"order":3}
              ],
              "providers":{"stripe":true,"payos":false,"bank":true}
            }
            """;

        this.UseHubWithCachedPackages(catalogueJson);
        ApplySignedFeaturePolicy(enforceFeatureGates: true, disabledFeatures: ["ultimate-autoplay:boss-alerts"]);
        this._settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(100, "Licensed.", "1234567890abcdef", "license.hnmo", true, true, "Host"));

        var page = this._context.Render<Licence>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#licence-addons [data-package='addon-bots']"), Has.Count.EqualTo(1)));
        Assert.That(page.FindAll("#licence-addons [data-package='addon-mixed']"), Is.Empty);
    }

    /// <summary>Missing <c>features[]</c> on <c>addon: "feature"</c> and opaque legacy signed <c>featurePolicy</c> envelopes fail closed.</summary>
    [Test]
    public void MissingFeaturesArrayAndSignedEnvelopeFailClosed()
    {
        static HubLicencePackage MakeFeatureAddon(string id) =>
            new(
                id,
                "addon",
                id,
                id,
                "Feature add-on",
                "Gói tính năng",
                0,
                0,
                ["s6"],
                "once",
                null,
                new Dictionary<string, long>(StringComparer.Ordinal) { ["vnd"] = 500_000 },
                false,
                1,
                "feature");

        var missingFeaturesPkg = MakeFeatureAddon("addon-missing-features");
        var withFeaturesPkg = MakeFeatureAddon("addon-with-features");

        var missingFeaturesSnap = HubFeaturePolicyAdapter.Read(
            """{"enforceFeatureGates":true,"packages":[{"id":"addon-missing-features","kind":"addon","addon":"feature"}]}""");
        Assert.That(missingFeaturesSnap.ShouldShowAddon(missingFeaturesPkg), Is.False, "addon:'feature' without features[] must fail closed");

        var legacySignedEnvelopeSnap = HubFeaturePolicyAdapter.Read(
            """{"featurePolicy":{"payload":"eyJlbmZvcmNlRmVhdHVyZUdhdGVzIjp0cnVlfQ==","signature":"sig"},"packages":[{"id":"addon-missing-features","kind":"addon","addon":"feature"},{"id":"addon-with-features","kind":"addon","addon":"feature","features":["scale-bots"]}]}""");
        Assert.That(legacySignedEnvelopeSnap.EnforceFeatureGates, Is.False);
        Assert.That(legacySignedEnvelopeSnap.ShouldShowAddon(missingFeaturesPkg), Is.False);
        Assert.That(legacySignedEnvelopeSnap.ShouldShowAddon(withFeaturesPkg), Is.False);

        var nonObjectPolicySnap = HubFeaturePolicyAdapter.Read(
            """{"enforceFeatureGates":true,"featurePolicy":"legacy-invalid","packages":[{"id":"addon-with-features","kind":"addon","addon":"feature","features":["scale-bots"]}]}""");
        Assert.That(nonObjectPolicySnap.EnforceFeatureGates, Is.False, "non-object featurePolicy must not fall back to top-level enforceFeatureGates");
        Assert.That(nonObjectPolicySnap.ShouldShowAddon(withFeaturesPkg), Is.False);
    }

    /// <summary>Heartbeat alerts render plainly in EN and VI without ban or stop threats (1.0.9 Task L2).</summary>
    /// <param name="language">en or vi.</param>
    /// <param name="status">Heartbeat status.</param>
    /// <param name="expectedText">Expected localized substring.</param>
    [TestCase("en", "concurrent-flagged", "Nothing has been stopped")]
    [TestCase("vi", "concurrent-flagged", "Không có gì bị dừng")]
    [TestCase("en", "withdrawn-extras", "Community plan's 10-player limit")]
    [TestCase("vi", "withdrawn-extras", "10 người chơi của gói Cộng đồng")]
    public void HeartbeatAlertRendersLocalizedWithoutAutoBanLanguage(string language, string status, string expectedText)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        DeveloperHub.ChangeState(s =>
        {
            s.HeartbeatStatus = status;
            s.HeartbeatConcurrentFlag = status == "concurrent-flagged";
            s.HeartbeatNoticeEn = null;
            s.HeartbeatNoticeVi = null;
        });

        var page = this._context.Render<Licence>();
        var alert = page.Find("#server-plan-heartbeat-alert").TextContent;
        Assert.That(alert, Does.Contain(expectedText));
        Assert.That(alert, Does.Not.Contain("banned").IgnoreCase);
    }

    /// <summary>A notice for another plan than the one in use isn't shown, nor one on a server without a plan.</summary>
    [Test]
    public void HeartbeatAlertBelongsToThePlanInUse()
    {
        var previous = DeveloperHub.LicenceFile;
        try
        {
            var hub = new DeveloperHubState { HeartbeatStatus = "withdrawn-extras", HeartbeatWithdrawnExtras = true, HeartbeatLicenceId = "plan-old" };
            DeveloperHub.LicenceFile = null;
            Assert.That(ServerPlanText.HeartbeatAlert(hub), Is.Null);

            var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"id":"plan-old"}"""));
            DeveloperHub.LicenceFile = $$"""{"payload":"{{payload}}","signature":""}""";
            Assert.That(ServerPlanText.HeartbeatAlert(hub), Is.Not.Null);

            hub.HeartbeatLicenceId = "plan-other";
            Assert.That(ServerPlanText.HeartbeatAlert(hub), Is.Null);
        }
        finally
        {
            DeveloperHub.LicenceFile = previous;
        }
    }

    /// <summary>Once the plan couldn't be confirmed for the hub-offline days, the host is told so; the notice ends with the reason.</summary>
    [Test]
    public void HostIsToldWhenThePlanWaitsForConfirmation()
    {
        try
        {
            LicensedPlayerLimit.ConfigureBuildIntegrity(
                () => IntegrityStatus.Ok,
                (_, _) => new PlayerLicense(true, 50, "Test Host", DateOnly.MaxValue, "ok"));
            LicensedPlayerLimit.ApplyLicence([1, 2, 3]);
            Assert.That(ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState()), Is.Null);

            DeveloperHub.ChangeState(s => s.FirstHubUnreachableUtc = DateTime.UtcNow.AddDays(-DeveloperHub.HubOfflineGraceDays));
            LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow);
            var alert = ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState());
            Assert.That(alert?.En, Does.Contain("Nothing has been stopped").And.Contain("Community plan").And.Contain("14 days").And.Not.Contain("hub").IgnoreCase);
            Assert.That(alert?.Vi, Does.Contain("Không có gì bị dừng").And.Contain("gói Cộng đồng").And.Contain("14 ngày"));

            DeveloperHub.ChangeState(s => s.FirstHubUnreachableUtc = null);
            LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow);
            Assert.That(ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState()), Is.Null);
        }
        finally
        {
            LicensedPlayerLimit.ResetVerification();
        }
    }

    /// <summary>While another program holds the plan's file the host is told how long the plan stays on, and afterwards why it is off.</summary>
    [Test]
    public void HostIsToldThatThePlanFileIsHeld()
    {
        try
        {
            var now = DateTime.UtcNow;
            LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (_, _) => new PlayerLicense(true, 50, "Test Host", DateOnly.MaxValue, "ok"));
            DeveloperHub.ChangeState(s => (s.LastLicenceFile, s.LicenceUnreadableSinceUtc) = ("{}", now.AddHours(-10)));
            LicensedPlayerLimit.ConfigureLicenceReader(() => throw new IOException("in use"), true);
            Assert.That(LicensedPlayerLimit.ApplyLicence(null, now), Is.EqualTo(50));
            var alert = ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState());
            Assert.That(alert?.En, Does.Contain("stays on for up to 38 more hours"));
            Assert.That(alert?.Vi, Does.Contain("thêm tối đa 38 giờ"));

            DeveloperHub.ChangeState(s => s.LicenceUnreadableSinceUtc = now.AddHours(-49));
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(now), Is.EqualTo(10));
            alert = ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState());
            Assert.That(alert?.En, Does.Contain("Nothing has been stopped").And.Contain("comes back by itself"));
            Assert.That(alert?.Vi, Does.Contain("Không có gì bị dừng").And.Contain("tự trở lại"));
        }
        finally
        {
            DeveloperHub.ChangeState(s => (s.LastLicenceFile, s.LicenceUnreadableSinceUtc) = (null, null));
            LicensedPlayerLimit.ResetVerification();
        }
    }

    /// <summary>After a reinstalled system the page says what to do and has the button to the hub, while the plan is on and after the days.</summary>
    /// <param name="language">en or vi.</param>
    /// <param name="isPlanOn">Whether the 14 days still run.</param>
    /// <param name="expected">Text the notice must have.</param>
    [TestCase("en", true, "The plan stays on until")]
    [TestCase("vi", true, "Gói vẫn bật đến ngày")]
    [TestCase("en", false, "The plan then comes back by itself")]
    [TestCase("vi", false, "Sau đó gói tự trở lại")]
    public void ReinstalledComputer_ShowsNoticeAndHubButton(string language, bool isPlanOn, string expected)
    {
        var (previousFile, previousHub) = (DeveloperHub.LicenceFile, Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB"));
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);

            // No request is sent: the page only shows the address.
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "https://hub.invalid");
            LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (_, _) => new PlayerLicense(isPlanOn, isPlanOn ? 50 : 10, "Test Host", DateOnly.MaxValue, "ok"));
            LicensedPlayerLimit.ApplyLicence([1, 2, 3]);
            var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"id":"plan-moved"}"""));
            DeveloperHub.LicenceFile = $$"""{"payload":"{{payload}}","signature":""}""";
            DeveloperHub.ChangeState(s => (s.HeartbeatLicenceId, s.HeartbeatStatus) = ("plan-moved", DeveloperHub.ConfirmComputerStatus));

            var page = this._context.Render<Licence>();
            Assert.That(page.Find("#server-plan-heartbeat-alert").TextContent, Does.Contain(expected).And.Contain("Hub").And.Contain("Google").And.Contain("90"));
            var button = page.Find("#server-plan-confirm-computer");
            Assert.That(button.GetAttribute("href"), Is.EqualTo("https://hub.invalid/account?confirm=computer"));

            DeveloperHub.ChangeState(s => s.HeartbeatStatus = "active");
            Assert.That(this._context.Render<Licence>().FindAll("#server-plan-confirm-computer"), Is.Empty);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", previousHub);
            DeveloperHub.LicenceFile = previousFile;
            LicensedPlayerLimit.ResetVerification();
        }
    }

    /// <summary>The notice and the button are there as soon as the plan is used on the reinstalled computer, before the hub said anything about it.</summary>
    [Test]
    public void ReinstalledComputer_BeforeTheHubAnswered_ShowsNoticeAndHubButton()
    {
        var previous = (DeveloperHub.LicenceFile, LicenceHighWaterStore.StoreDirectoryOverrideForTests);
        var previousHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "https://hub.invalid");
            LicenceHighWaterStore.StoreDirectoryOverrideForTests = Path.Combine(this._dir.FullName, "hw-new");
            LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (_, _) => new PlayerLicense(true, 50, "Test Host", DateOnly.MaxValue, "ok"));
            LicensedPlayerLimit.ApplyLicence([1, 2, 3]);
            var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"id":"plan-first-day","machine":"0f0f0f0f0f0f0f0f"}"""));
            DeveloperHub.LicenceFile = $$"""{"payload":"{{payload}}","signature":""}""";
            DeveloperHub.ChangeState(s => (s.HeartbeatLicenceId, s.HeartbeatStatus, s.PlanConfirmedHubUtc, s.PlanConfirmedMachine) = ("plan-first-day", "active", DateTime.UtcNow.AddDays(-1), "0f0f0f0f0f0f0f0f"));
            Assert.That(this._context.Render<Licence>().FindAll("#server-plan-confirm-computer"), Is.Empty);

            Assert.That(DeveloperHub.NewComputerSince(DeveloperHub.LicenceFile, DateTime.UtcNow), Is.Not.Null);
            var page = this._context.Render<Licence>();
            Assert.That(page.Find("#server-plan-heartbeat-alert").TextContent, Does.Contain("The plan stays on until").And.Contain("Confirm this computer"));
            Assert.That(page.Find("#server-plan-confirm-computer").GetAttribute("href"), Is.EqualTo("https://hub.invalid/account?confirm=computer"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", previousHub);
            (DeveloperHub.LicenceFile, LicenceHighWaterStore.StoreDirectoryOverrideForTests) = previous;
            LicensedPlayerLimit.ResetVerification();
        }
    }

    /// <summary>While the plan is in doubt it stays on and the host is told, in both languages; a short outage isn't mentioned.</summary>
    [Test]
    public void HostIsToldWhileThePlanIsInDoubt()
    {
        var previous = (DeveloperHub.LicenceFile, LicenceHighWaterStore.StoreDirectoryOverrideForTests);
        try
        {
            var now = DateTime.UtcNow;
            LicensedPlayerLimit.ConfigureBuildIntegrity(
                () => IntegrityStatus.Ok,
                (bytes, _) => bytes is { Length: > 0 }
                    ? new PlayerLicense(true, 50, "Test Host", DateOnly.MaxValue, "ok")
                    : new PlayerLicense(false, 10, "Nobody", null, "none"));
            DeveloperHub.ChangeState(s => s.FirstHubUnreachableUtc = now.AddMinutes(-30));
            Assert.That(LicensedPlayerLimit.ApplyLicence([1, 2, 3]), Is.EqualTo(50));
            Assert.That(ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState()), Is.Null);

            DeveloperHub.ChangeState(s => s.FirstHubUnreachableUtc = now.AddDays(-3));
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(now), Is.EqualTo(50));
            var until = now.AddDays(-3 + DeveloperHub.HubOfflineGraceDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var alert = ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState());
            Assert.That(alert?.En, Does.Contain("The plan stays on").And.Contain(until).And.Contain("date and time").And.Not.Contain("hub").IgnoreCase);
            Assert.That(alert?.Vi, Does.Contain("Gói vẫn đang bật").And.Contain(until).And.Contain("ngày giờ"));

            // A saved confirmation that can't be read.
            DeveloperHub.ChangeState(s => s.FirstHubUnreachableUtc = null);
            LicenceHighWaterStore.StoreDirectoryOverrideForTests = Path.Combine(this._dir.FullName, "hw");
            var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"id":"plan-doubt"}"""));
            DeveloperHub.LicenceFile = $$"""{"payload":"{{payload}}","signature":""}""";
            Assert.That(LicenceHighWaterStore.TryAdvance("plan-doubt", DeveloperHub.MachineId, DateTimeOffset.UtcNow), Is.True);
            Assert.That(ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState()), Is.Null);
            File.WriteAllText(Directory.GetFiles(LicenceHighWaterStore.StoreDirectoryOverrideForTests).Single(f => Path.GetExtension(f) is ".json" or ".bin"), "{");
            LicenceHighWaterStore.ClearReadCache();
            alert = ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState());
            Assert.That(alert?.En, Does.Contain("The plan stays on"));
            Assert.That(alert?.Vi, Does.Contain("Gói vẫn đang bật"));

            // A server without a plan is told nothing.
            DeveloperHub.LicenceFile = null;
            LicensedPlayerLimit.ApplyLicence(null);
            DeveloperHub.ChangeState(s => s.FirstHubUnreachableUtc = now.AddDays(-3));
            Assert.That(LicensedPlayerLimit.HasVerifiedEntitlement, Is.False);
            Assert.That(ServerPlanText.HeartbeatAlert(DeveloperHub.ReadState()), Is.Null);
        }
        finally
        {
            (DeveloperHub.LicenceFile, LicenceHighWaterStore.StoreDirectoryOverrideForTests) = previous;
            LicensedPlayerLimit.ResetVerification();
        }
    }

    /// <summary>i433: a plan is asked for with the account only. There is no file to upload, text to paste, path or form in any language, linked or not.</summary>
    /// <param name="language">en or vi.</param>
    /// <param name="linked">Whether the server is linked to a hub account.</param>
    [TestCase("en", false)]
    [TestCase("vi", false)]
    [TestCase("en", true)]
    [TestCase("vi", true)]
    public void PlanIsAskedForWithTheAccountOnly(string language, bool linked)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        this.UseHubWithCachedPackages();
        this.LinkServer(linked);

        var page = this._context.Render<Licence>();
        Assert.Multiple(() =>
        {
            Assert.That(page.FindAll("input, textarea, select"), Is.Empty, "nothing to fill in");
            Assert.That(page.FindAll("#copy-machine-id"), Is.Empty);
            Assert.That(page.Markup, Does.Not.Contain(".hnmo"));
            Assert.That(page.FindAll("#license-request-send"), Has.Count.EqualTo(linked ? 1 : 0));
            Assert.That(page.FindAll("#licence-current #license-request-check"), Has.Count.EqualTo(1), "the check stands beside the plan, linked or not");
            Assert.That(page.FindAll("#license-request-signin"), Has.Count.EqualTo(linked ? 0 : 1));
        });
        if (linked)
        {
            Assert.That(page.Find("#license-request-account").TextContent, Does.Contain("h***@example.com"));
        }
        else
        {
            Assert.That(page.Find("#license-request-signin").GetAttribute("href"), Is.EqualTo("login?returnUrl=server-plan"));
        }

        AssertNoOldWords(page.Markup, language, "asking for a plan");
        AssertNoPricesOrUpgradeWording(page.Markup, language, "asking for a plan");
    }

    /// <summary>With the hub off nothing can be asked for, and the page says so instead of showing a button.</summary>
    [Test]
    public void HubOffExplainsThatNothingCanBeAskedFor()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var page = this._context.Render<Licence>();
        Assert.That(page.FindAll("#license-request-off"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#license-request button, #license-request a, #license-request-check"), Is.Empty);
    }

    /// <summary>An open request can't be sent twice; its state is told in words, not with the hub's own word.</summary>
    [Test]
    public void OpenRequestIsShownAndNotSentTwice()
    {
        this.UseHubWithCachedPackages();
        this.LinkServer(true);
        DeveloperHub.ChangeState(s => s.Request = new DeveloperHubRequest { Id = "R-1", Token = new string('t', 32), SentUtc = DateTime.UtcNow, Status = "open" });

        var page = this._context.Render<Licence>();
        Assert.That(page.Find("#license-request-status").TextContent, Does.Contain("Waiting for the HNMO developer"));
        Assert.That(page.FindAll("#license-request-send"), Is.Empty);

        DeveloperHub.ChangeState(s => s.Request!.Status = "declined");
        var again = this._context.Render<Licence>();
        Assert.That(again.Find("#license-request-status").TextContent, Does.Contain("was declined"));
        Assert.That(again.FindAll("#license-request-send"), Has.Count.EqualTo(1));
    }

    /// <summary>The button sends the request with the account's token; the page then shows that it waits.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AskingSendsTheAccountAndWaitsAsync()
    {
        await using var hub = new LocalHub("""{"ok":true,"request":"R-7"}""");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", hub.Url);
        DeveloperHub.ChangeState(s => (s.PackagesJson, s.PackagesFetchedUtc) = (Catalogue, DateTime.UtcNow));
        this.LinkServer(true);

        var page = this._context.Render<Licence>();
        await page.Find("#license-request-send").ClickAsync(new());
        page.WaitForAssertion(() => Assert.That(page.FindAll("#license-request-send"), Is.Empty));
        Assert.That(hub.Requests.Single(), Does.StartWith("POST /api/request").And.Contain("Bearer account-token"));
        Assert.That(DeveloperHub.ReadState().Request!.Id, Is.EqualTo("R-7"));
    }

    /// <summary>When the account's sign-in has ended, the page says to sign in again and keeps no request.</summary>
    /// <param name="status">The hub's answer.</param>
    /// <returns>The task.</returns>
    [TestCase(401)]
    [TestCase(403)]
    [TestCase(409)]
    public async Task EndedSignInIsToldPlainlyAsync(int status)
    {
        await using var hub = new LocalHub("""{"error":"sign-in-required"}""", status);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", hub.Url);
        DeveloperHub.ChangeState(s => (s.PackagesJson, s.PackagesFetchedUtc) = (Catalogue, DateTime.UtcNow));
        this.LinkServer(true);

        var page = this._context.Render<Licence>();
        await page.Find("#license-request-send").ClickAsync(new());
        page.WaitForAssertion(() => Assert.That(page.Find("#licence-message").TextContent, Does.Contain("Sign in with Google or e-mail again")));
        Assert.That(DeveloperHub.ReadState().Request, Is.Null);
        Assert.That(page.FindAll("#license-request-signin, #license-request-ended"), Has.Count.EqualTo(2), "the way back is on the page");
        Assert.That(page.FindAll("#license-request-send, #license-request-check"), Is.Empty);
    }

    /// <summary>
    /// Linked by a hub that gives the server no sign-in of its own: the host isn't sent round in circles, but asks for a plan
    /// and fetches the answer with the same buttons.
    /// </summary>
    /// <param name="language">The panel's language.</param>
    /// <param name="hint">What the page says about signing in.</param>
    /// <returns>The task.</returns>
    [TestCase("en", "no need to sign in again")]
    [TestCase("vi", "không cần đăng nhập lại nữa")]
    public async Task ServerWithoutASignInCanStillAskAsync(string language, string hint)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        await using var hub = new LocalHub("""{"ok":true,"request":"R-8","status":"open"}""");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", hub.Url);
        DeveloperHub.ChangeState(s => (s.PackagesJson, s.PackagesFetchedUtc) = (Catalogue, DateTime.UtcNow));
        this.LinkServer(true);
        DeveloperHub.ChangeState(s => s.HostAccountToken = null);

        var page = this._context.Render<Licence>();
        Assert.That(page.FindAll("#license-request-ended, #license-request-signin"), Is.Empty);
        Assert.That(page.Find("#license-request-no-signin").TextContent, Does.Contain(hint));
        Assert.That(page.FindAll("#license-request-check"), Has.Count.EqualTo(1));
        AssertNoOldWords(page.Markup, language, "a server without a sign-in");

        await page.Find("#license-request-send").ClickAsync(new());
        page.WaitForAssertion(() => Assert.That(page.FindAll("#license-request-send"), Is.Empty));
        Assert.That(DeveloperHub.ReadState().Request!.Id, Is.EqualTo("R-8"));

        await page.Find("#license-request-check").ClickAsync(new());
        page.WaitForAssertion(() => Assert.That(hub.Requests, Has.Count.EqualTo(3)));
        Assert.That(hub.Requests.Select(r => r.Trim()), Is.EqualTo(new[] { "POST /api/request", "POST /api/licence", "POST /api/host-policy" }), "all without an account");
        page.WaitForAssertion(() => Assert.That(page.FindAll("#license-request-check"), Has.Count.EqualTo(1)));
        Assert.That(DeveloperHub.IsAccountSignInMissing(DeveloperHub.ReadState()), Is.True);
    }

    /// <summary>"Check now" tells an ended sign-in, a hub that can't answer and "nothing new" apart.</summary>
    /// <param name="status">The hub's answer.</param>
    /// <param name="expected">What the page says.</param>
    /// <param name="signIn">Whether the way to the sign-in is shown.</param>
    /// <returns>The task.</returns>
    [TestCase(200, "no new plan for this server", false)]
    [TestCase(401, "Sign in with Google or e-mail again", true)]
    [TestCase(403, "Sign in with Google or e-mail again", true)]
    [TestCase(409, "Sign in with Google or e-mail again", true)]
    [TestCase(503, "couldn't be asked now", false)]
    public async Task CheckNowSaysWhatHappenedAsync(int status, string expected, bool signIn)
    {
        await using var hub = new LocalHub("""{"ok":true,"state":"none"}""", status);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", hub.Url);
        DeveloperHub.ChangeState(s => (s.PackagesJson, s.PackagesFetchedUtc) = (Catalogue, DateTime.UtcNow));
        this.LinkServer(true);

        var page = this._context.Render<Licence>();
        await page.Find("#license-request-check").ClickAsync(new());
        page.WaitForAssertion(() => Assert.That(page.Find("#licence-message").TextContent, Does.Contain(expected)));
        Assert.That(page.FindAll("#license-request-signin"), Has.Count.EqualTo(signIn ? 1 : 0));
    }

    /// <summary>A server without an account can press the check too: it gets its switches, and the page says why no plan comes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CheckWithoutAnAccountAsksForTheSwitchesAsync()
    {
        await using var hub = new LocalHub("""{"ok":true}""");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", hub.Url);
        DeveloperHub.ChangeState(s => (s.PackagesJson, s.PackagesFetchedUtc) = (Catalogue, DateTime.UtcNow));

        var page = this._context.Render<Licence>();
        await page.Find("#license-request-check").ClickAsync(new());
        page.WaitForAssertion(() => Assert.That(page.Find("#licence-message").TextContent, Does.Contain("no Google or e-mail account yet")));
        page.WaitForAssertion(() => Assert.That(hub.Requests, Has.Some.StartsWith("POST /api/host-policy").And.None.Contains("host-licence")));

        // A second press right after it asks nothing.
        var asked = hub.Requests.Count;
        page.WaitForAssertion(() => Assert.That(page.Find("#license-request-check").HasAttribute("disabled"), Is.False));
        await page.Find("#license-request-check").ClickAsync(new());
        page.WaitForAssertion(() => Assert.That(page.Find("#licence-message").TextContent, Does.Contain("asked just now")));
        Assert.That(hub.Requests, Has.Count.EqualTo(asked));
    }

    /// <summary>"Check now" uses a given plan at once, but never one that gives less than the plan in use.</summary>
    /// <param name="players">The players of the hub's plan.</param>
    /// <param name="used">Whether it is put to use.</param>
    /// <returns>The task.</returns>
    [TestCase(80, true)]
    [TestCase(20, false)]
    public async Task CheckNowTakesAGivenPlanButNeverLessAsync(int players, bool used)
    {
        var licence = PlanFile("given");
        await using var hub = new LocalHub(JsonSerializer.Serialize(new { ok = true, state = "new", licence }));
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", hub.Url);
        DeveloperHub.ChangeState(s => (s.PackagesJson, s.PackagesFetchedUtc) = (Catalogue, DateTime.UtcNow));
        this.LinkServer(true);
        var current = new LicenseStatusInfo(50, "Licensed.", "m", "license.hnmo", true, true, "Friends");
        var given = current with { MaximumPlayers = players };
        this._settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(current);
        this._settingsMock.Setup(s => s.CheckLicense(It.IsAny<byte[]>())).Returns(given);
        this._settingsMock.Setup(s => s.ApplyLicense(It.IsAny<string?>())).Returns(given);
        var before = DeveloperHub.LicenceFile;
        DeveloperHub.LicenceFile = PlanFile("in-use");
        try
        {
            var page = this._context.Render<Licence>();
            await page.Find("#license-request-check").ClickAsync(new());
            page.WaitForAssertion(() => Assert.That(page.Find("#licence-message").TextContent, Does.Contain(used ? "in use: up to 80" : "so it stays")));
            this._settingsMock.Verify(s => s.SaveLicenseAsync(It.IsAny<byte[]>(), It.IsAny<System.Threading.CancellationToken>()), used ? Times.Once() : Times.Never());
        }
        finally
        {
            DeveloperHub.LicenceFile = before;
        }
    }

    /// <summary>i326: when a given plan can't be saved, a remote request never sees the folder; the host computer sees it only under "Show details".</summary>
    /// <param name="remote">Whether the page is opened from another computer.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SaveErrorHidesTheFolderAsync(bool remote)
    {
        var path = string.Join('\\', ["D" + ":", "SecretPlans", "custom-plan.hnmo"]);
        await using var hub = new LocalHub(JsonSerializer.Serialize(new { ok = true, state = "new", licence = PlanFile("given") }));
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", hub.Url);
        DeveloperHub.ChangeState(s => (s.PackagesJson, s.PackagesFetchedUtc) = (Catalogue, DateTime.UtcNow));
        this.LinkServer(true);
        this._settingsMock.Setup(s => s.Load()).Returns(new HostSettings { LicenseFilePath = path });
        this._settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(new LicenseStatusInfo(10, "No license.", "m", path, false));
        this._settingsMock.Setup(s => s.CheckLicense(It.IsAny<byte[]>())).Returns(new LicenseStatusInfo(50, "Valid", "m", path, true, true, "Host"));
        this._settingsMock.Setup(s => s.SaveLicenseAsync(It.IsAny<byte[]>(), It.IsAny<System.Threading.CancellationToken>()))
            .ThrowsAsync(new IOException($"Access to the path '{path}' is denied."));
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        http.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        http.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 8095);
        if (remote)
        {
            http.Request.Headers["X-Forwarded-For"] = "203.0.113.10";
        }

        this._context.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = http });
        var page = this._context.Render<Licence>();
        await page.Find("#license-request-check").ClickAsync(new());
        page.WaitForAssertion(() => Assert.That(page.Find("#licence-message").TextContent, Does.Contain("custom-plan.hnmo")));
        if (remote)
        {
            Assert.That(page.Markup, Does.Not.Contain("SecretPlans"));
            Assert.That(page.FindAll("#licence-message-details"), Is.Empty);
        }
        else
        {
            Assert.That(page.Find("#licence-message > div").TextContent, Does.Not.Contain("SecretPlans"));
            Assert.That(page.Find("#licence-message-details code").TextContent, Does.Contain("SecretPlans"));
        }
    }

    private static string PlanFile(string id) =>
        JsonSerializer.Serialize(new { payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { id, maxPlayers = 50 }))), signature = "x" });

    private void LinkServer(bool linked)
    {
        var link = new Mock<IHostHubLinkService>();
        link.Setup(s => s.GetOfflineStatus()).Returns(linked
            ? new HostHubLinkStatus(true, "h***@example.com", "acct-1", ["s6", "s9", "arena", "classic"], null, "Linked")
            : new HostHubLinkStatus(false, null, null, [], null, "Not linked"));
        this._context.Services.AddSingleton(link.Object);
        DeveloperHub.ChangeState(s => s.HostAccountToken = linked ? "account-token" : null);
    }

    /// <summary>A hub on this computer which gives one answer and keeps what it was asked.</summary>
    private sealed class LocalHub : IAsyncDisposable
    {
        private readonly System.Net.HttpListener _listener = new();
        private readonly Task _loop;

        public LocalHub(string answer, int status = 200)
        {
            using (var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0))
            {
                probe.Start();
                this.Url = $"http://127.0.0.1:{((System.Net.IPEndPoint)probe.LocalEndpoint).Port}";
            }

            this._listener.Prefixes.Add(this.Url + "/");
            this._listener.Start();
            this._loop = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var call = await this._listener.GetContextAsync().ConfigureAwait(false);
                        this.Requests.Enqueue($"{call.Request.HttpMethod} {call.Request.Url!.AbsolutePath} {call.Request.Headers["Authorization"]}");
                        call.Response.StatusCode = status;
                        call.Response.ContentType = "application/json";
                        await call.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(answer)).ConfigureAwait(false);
                        call.Response.Close();
                    }
                }
                catch (Exception ex) when (ex is System.Net.HttpListenerException or ObjectDisposedException or InvalidOperationException)
                {
                    // stopped
                }
            });
        }

        public string Url { get; }

        public System.Collections.Concurrent.ConcurrentQueue<string> Requests { get; } = new();

        public async ValueTask DisposeAsync()
        {
            this._listener.Close();
            await this._loop.ConfigureAwait(false);
        }
    }
}
