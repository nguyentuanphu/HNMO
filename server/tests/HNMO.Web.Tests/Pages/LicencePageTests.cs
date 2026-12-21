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
/// packages with a button per payment way; a pending bank transfer shown with its VietQR. On the Free plan the page shows
/// "Current plan: Free", the limits and a small Upgrade button, and never says licence, trial, renewal or expired.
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
        await this._context.DisposeAsync().ConfigureAwait(false);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._oldHub);
        DeveloperHub.StateFile = this._oldState;
        DeveloperHub.MachineId = this._oldMachineId;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.ResetShopCache();
        CultureInfo.CurrentUICulture = this._oldCulture;
        this._dir.Delete(recursive: true);
    }

    /// <summary>With the hub off there is no shop, only how to get a licence file.</summary>
    [Test]
    public void HubOffShowsNoShop()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var page = this._context.Render<Licence>();
        Assert.That(page.FindAll("#licence-hub-off"), Is.Empty, "the Free plan first shows only its limits");
        page.Find("#server-plan-upgrade").Click();
        Assert.That(page.FindAll("#licence-hub-off"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll(".licence-buy-card, .licence-buy-bank, #licence-trial-start"), Is.Empty);
        Assert.That(page.Find("#licence-current").TextContent, Does.Contain("10 players"));
    }

    /// <summary>The yearly plans with a card and a bank button (PayOS off), the trial, and add-ons kept for licensed servers.</summary>
    [Test]
    public void PackagesShowAButtonPerPaymentWay()
    {
        this.UseHubWithCachedPackages();
        var page = this._context.Render<Licence>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#server-plan-upgrade"), Has.Count.EqualTo(1)));
        Assert.That(page.FindAll(".licence-package"), Is.Empty, "the paid plans wait behind Upgrade");
        page.Find("#server-plan-upgrade").Click();
        page.WaitForAssertion(() => Assert.That(page.FindAll(".licence-package"), Has.Count.EqualTo(1)));
        var card = page.Find(".licence-package");
        Assert.That(card.GetAttribute("data-package"), Is.EqualTo("standard-year"));
        Assert.That(card.TextContent, Does.Contain("Suggested").And.Contain("200 players").And.Contain("Season 6.3 + Season 9").And.Contain("₫"));
        Assert.That(page.FindAll(".licence-buy-card"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll(".licence-buy-bank"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll(".licence-buy-payos"), Is.Empty);
        Assert.That(page.FindAll("#licence-trial-start"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#licence-addons-need"), Has.Count.EqualTo(1), "add-ons need a licence");
        Assert.That(page.FindAll("button,select,input").All(b => !string.IsNullOrWhiteSpace(b.GetAttribute("title"))), Is.True);

        page.FindAll("#licence-billing button")[0].Click();
        Assert.That(page.Find(".licence-package").GetAttribute("data-package"), Is.EqualTo("standard-month"));
    }

    /// <summary>
    /// The Free plan in English and Vietnamese: the plan's name, the limits in force and a small Upgrade button at the
    /// end; none of the old words, neither before nor after Upgrade (the hub's own trial name is not shown).
    /// </summary>
    /// <param name="language">en or vi.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void FreePlanSaysPlanNeverLicence(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        this.UseHubWithCachedPackages();
        var page = this._context.Render<Licence>();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#server-plan-upgrade"), Has.Count.EqualTo(1)));
        var vi = language == "vi";
        Assert.That(page.Find("h1").TextContent, Is.EqualTo(vi ? "Gói máy chủ" : "Server plan"));
        Assert.That(page.Find("#server-plan-name").TextContent, Is.EqualTo(vi ? "Gói hiện tại: Miễn phí" : "Current plan: Free"));
        Assert.That(page.Find("#server-plan-limits").TextContent, Does.Contain(vi ? "Tối đa 10 người chơi cùng lúc" : "Up to 10 players at once"));
        Assert.That(page.Find("#licence-current").LastElementChild!.QuerySelector("#server-plan-upgrade"), Is.Not.Null, "the Upgrade button closes the card");
        Assert.That(page.Find("#server-plan-upgrade").TextContent, Is.EqualTo(vi ? "Nâng cấp" : "Upgrade"));
        AssertNoOldWords(page.Markup, language, "before Upgrade");

        page.Find("#server-plan-upgrade").Click();
        page.WaitForAssertion(() => Assert.That(page.FindAll("#licence-trial-start"), Has.Count.EqualTo(1)));
        Assert.That(page.Find("#licence-trial-start").TextContent, Is.EqualTo(vi ? "Trải nghiệm miễn phí 14 ngày" : "Try it free for 14 days"));
        AssertNoOldWords(page.Markup, language, "after Upgrade");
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
        Assert.That(page.Find("#server-plan-name").TextContent, Is.EqualTo("Current plan: Free"));
        Assert.That(page.Find("#server-plan-problem").TextContent, Does.Contain("Your paid plan ended on 30/11/2026").And.Contain("Free plan"));
        Assert.That(string.Concat(page.Nodes.Select(n => n.TextContent)), Does.Not.Contain("license").And.Not.Contain("expired"));
    }

    /// <summary>Each reason the log gives for an unusable plan file is told in plan words, in English and Vietnamese.</summary>
    /// <param name="logMessage">The plan check's message (written for the log).</param>
    /// <param name="expectedEn">What the English text says.</param>
    [TestCase("The license of A expired on 2026-11-30: up to 10 players at once.", "ended on 30/11/2026")]
    [TestCase("The license of A is for another computer (this one is m): up to 10 players at once.", "another computer")]
    [TestCase("The license of A doesn't include this season (s9): up to 10 players at once.", "doesn't cover this season")]
    [TestCase("The license's signature is not valid: up to 10 players at once.", "isn't genuine")]
    [TestCase("The HNMO developer withdrew this licence: up to 10 players at once.", "ended this plan")]
    [TestCase("The license allows no players; ignored.", "allows no players")]
    [TestCase("License file found (restart to apply).", "restart HNMO")]
    [TestCase("Licensed to A: up to 50 players at once.", "doesn't raise the limits")]
    [TestCase("The license file can't be read: up to 10 players at once.", "can't be read")]
    public void PlanProblemsUsePlanWords(string logMessage, string expectedEn)
    {
        var (en, vi) = ServerPlanText.Problem(new LicenseStatusInfo(10, logMessage, "m", "license.hnmo", true));
        Assert.That(en, Does.Contain(expectedEn).And.Contain("Free plan"));
        Assert.That(vi, Does.Contain("gói").And.Not.Contain("giấy phép"));
        Assert.That(en + vi, Does.Not.Contain("licen").IgnoreCase.And.Not.Contain("expired"));
        Assert.That(ServerPlanText.Problem(new LicenseStatusInfo(10, logMessage, "m", "license.hnmo", true), freeLimitsNow: false).En, Does.Not.Contain("Free plan"));
    }

    /// <summary>The menu says "Server plan" / "Gói máy chủ"; searching for the old name still finds the page.</summary>
    /// <param name="query">What a person types in the header search.</param>
    [TestCase("licence")]
    [TestCase("License")]
    [TestCase("giấy phép")]
    [TestCase("server plan")]
    [TestCase("gói máy chủ")]
    public void MenuSaysServerPlanAndOldNameStillFindsIt(string query)
    {
        var entry = AdminNavCatalog.FindByRoute("server-plan")!;
        Assert.That((entry.TitleEn, entry.TitleVi), Is.EqualTo(("Server plan", "Gói máy chủ")));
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

    /// <summary>When <c>enforceFeatureGates</c> is off (default), all features stay unlocked, linked add-ons stay hidden, Hub kill-switches hide add-ons, and host-side overrides are pause-only.</summary>
    [Test]
    public async Task FeatureGatesDefaultOffHidesFeatureAddOnsAndRespectsHubPolicyAsync()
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
            Assert.That(page.Find("#server-plan-feature-gate-state").TextContent, Does.Contain("gates OFF"));
            Assert.That(page.FindAll("#licence-addons [data-package='addon-payments-vip']"), Is.Empty);
            Assert.That(page.FindAll("#server-plan-killswitch-all"), Is.Empty, "host must not bypass hub gates");
            Assert.That(page.FindAll("#server-plan-override-allow"), Is.Empty, "host must not force-allow hub-gated features");
            AssertNoOldWords(page.Find("#server-plan-feature-switches").OuterHtml, "en", "feature gates default off");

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
            Assert.That(gatedPage.Find("#server-plan-feature-gate-state").TextContent, Does.Contain("Enforced by Hub"));
            Assert.That(gatedPage.Find("#server-plan-hub-global-disable").TextContent, Does.Contain("directory"));

            gatedPage.Find("#server-plan-override-pause").Change("payments-vip, scale-bots");
            await gatedPage.Find("#server-plan-override-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            gatedPage.WaitForAssertion(() => Assert.That(gatedPage.Find("#server-plan-feature-gate-state").TextContent, Does.Contain("Enforced by Hub")));
            var saved = await File.ReadAllTextAsync(stateFile).ConfigureAwait(false);
            Assert.That(saved, Does.Contain("payments-vip").And.Contain("scale-bots"));
            Assert.That(saved, Does.Not.Contain("EmergencyKillSwitchAll").And.Not.Contain("AllowFeatures"));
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

    /// <summary>i326: remote requests and null <see cref="Microsoft.AspNetCore.Http.HttpContext"/> see only the plan file name; host computer sees the full path only in <c>&lt;details&gt;</c>.</summary>
    /// <param name="requestKind">Request origin (<c>forwarded</c>, <c>null</c>, or <c>host</c>).</param>
    [TestCase("forwarded")]
    [TestCase("null")]
    [TestCase("host")]
    public void LicensePathIsGatedToHostComputerDetails(string requestKind)
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var fullPath = string.Join('\\', ["D" + ":", "SecretPlans", "custom-plan.hnmo"]);
        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings { LicenseFilePath = fullPath });
        settings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(10, "No license: up to 10 players at once.", "1234567890abcdef", fullPath, false));

        var http = requestKind == "null" ? null : new Microsoft.AspNetCore.Http.DefaultHttpContext();
        if (http is not null)
        {
            http.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            http.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 8095);
            if (requestKind == "forwarded")
            {
                http.Request.Headers["X-Forwarded-For"] = "203.0.113.10";
            }
        }

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddToasts();
        ctx.Services.AddSingleton(settings.Object);
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = http });
        ctx.AddAdministratorAuthorization();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var page = ctx.Render<Licence>();
        if (requestKind == "host")
        {
            var details = page.Find("#license-path-details");
            Assert.Multiple(() =>
            {
                Assert.That(details.QuerySelector("summary")!.TextContent, Is.EqualTo("Show details"));
                Assert.That(details.QuerySelector("#license-path")!.GetAttribute("value"), Is.EqualTo(fullPath));
                Assert.That(page.FindAll("#license-path-remote"), Is.Empty);
                Assert.That(page.FindAll("#license-path-save"), Has.Count.EqualTo(1));
            });
        }
        else
        {
            Assert.Multiple(() =>
            {
                Assert.That(page.Find("#license-file-name").GetAttribute("value"), Is.EqualTo("custom-plan.hnmo"));
                Assert.That(page.Markup, Does.Not.Contain("SecretPlans"));
                Assert.That(page.Markup, Does.Not.Contain(fullPath));
                Assert.That(page.FindAll("#license-path"), Is.Empty);
                Assert.That(page.FindAll("#license-path-save"), Is.Empty);
                Assert.That(page.FindAll("#license-path-details"), Is.Empty);
            });
        }
    }

    /// <summary>i326: remote plan save <c>IOException</c> scrubs the parent directory from <c>#licence-message</c> for both custom and default resolved paths.</summary>
    /// <param name="useDefaultPath">When <see langword="true"/>, leaves <c>LicenseFilePath</c> empty and resolves to <c>&lt;install&gt;/license.hnmo</c>.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void RemoteLicenseSaveIoErrorScrubsFullPath(bool useDefaultPath)
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var parentSegment = useDefaultPath ? "SecretInstall" : "SecretPlans";
        var fileName = useDefaultPath ? "license.hnmo" : "custom-plan.hnmo";
        var resolvedPath = string.Join('\\', ["D" + ":", parentSegment, fileName]);
        var configuredPath = useDefaultPath ? string.Empty : resolvedPath;

        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings { LicenseFilePath = configuredPath });
        settings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(10, "No license: up to 10 players at once.", "1234567890abcdef", resolvedPath, false));
        settings.Setup(s => s.CheckLicense(It.IsAny<byte[]>()))
            .Returns(new LicenseStatusInfo(50, "Valid", "1234567890abcdef", resolvedPath, true, true, "Host"));
        settings.Setup(s => s.SaveLicenseFileAsync(It.IsAny<string?>(), It.IsAny<byte[]>(), It.IsAny<System.Threading.CancellationToken>()))
            .ThrowsAsync(new IOException($"Access to the path '{resolvedPath}' is denied."));

        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        http.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        http.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 8095);
        http.Request.Headers["X-Forwarded-For"] = "203.0.113.10";

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddToasts();
        ctx.Services.AddSingleton(settings.Object);
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = http });
        ctx.AddAdministratorAuthorization();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var page = ctx.Render<Licence>();
        page.Find("#license-text").Change("""{"payload":"abc","signature":"def"}""");
        page.Find("#license-paste-save").Click();
        page.WaitForState(() => page.FindAll("#licence-message").Count > 0);

        Assert.Multiple(() =>
        {
            Assert.That(page.Find("#licence-message").TextContent, Does.Contain(fileName));
            Assert.That(page.Markup, Does.Not.Contain(parentSegment));
            Assert.That(page.Markup, Does.Not.Contain(resolvedPath));
            Assert.That(page.FindAll("#licence-message-details"), Is.Empty);
        });
    }

    /// <summary>i326: on the host computer, <c>SaveLicensePathAsync</c> errors show scrubbed text by default and place the raw message inside <c>&lt;details&gt;</c>.</summary>
    [Test]
    public void HostSaveLicensePathErrorShowsRawDetailBehindDetails()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
        var resolvedPath = string.Join('\\', ["D" + ":", "SecretPlans", "custom-plan.hnmo"]);
        var rawError = $"Access to '{resolvedPath}' denied.";
        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings { LicenseFilePath = resolvedPath });
        settings.Setup(s => s.GetLicenseStatus(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(10, "No license: up to 10 players at once.", "1234567890abcdef", resolvedPath, false));
        settings.Setup(s => s.SaveAsync(It.IsAny<HostSettings>(), It.IsAny<string?>(), It.IsAny<System.Threading.CancellationToken>()))
            .ThrowsAsync(new IOException(rawError));

        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        http.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        http.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 8095);

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddToasts();
        ctx.Services.AddSingleton(settings.Object);
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = http });
        ctx.AddAdministratorAuthorization();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var page = ctx.Render<Licence>();
        page.Find("#license-path-save").Click();
        page.WaitForState(() => page.FindAll("#licence-message").Count > 0);
        var msg = page.Find("#licence-message");
        var details = page.Find("#licence-message-details");
        var withoutDetails = msg.TextContent.Replace(details.TextContent, string.Empty, StringComparison.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(withoutDetails, Does.Contain("custom-plan.hnmo").And.Not.Contain("SecretPlans"));
            Assert.That(details.QuerySelector("code")!.TextContent, Is.EqualTo(rawError));
        });
    }
}
