// <copyright file="DonationStripTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Dashboard;

using System.Globalization;
using System.Net.Http;
using Bunit;
using HNMO.GameLogic;
using HNMO.Web.AdminPanel.Components.Dashboard;
using Microsoft.JSInterop;

/// <summary>
/// bUnit UI tests for <see cref="DonationStrip"/> (<c>i308</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public class DonationStripTests
{
    private CultureInfo _savedUiCulture = CultureInfo.InvariantCulture;
    private CultureInfo _savedCulture = CultureInfo.InvariantCulture;

    /// <summary>Sets deterministic English UI culture before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedUiCulture = CultureInfo.CurrentUICulture;
        this._savedCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
    }

    /// <summary>Restores thread cultures after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._savedUiCulture;
        CultureInfo.CurrentCulture = this._savedCulture;
    }

    private static HubDonateSettings SampleDonate(
        bool enabled = true,
        bool qr = true,
        bool transfer = true,
        bool other = true,
        IReadOnlyList<long>? amounts = null,
        long minCardVnd = DeveloperHub.DefaultMinimumCardDonateVnd) =>
        new(
            enabled,
            new HubDonateMethods(qr, transfer, other),
            amounts ?? [50_000, 100_000],
            new HubLocalizedText("Support HNMO", "Ủng hộ HNMO"),
            new HubLocalizedText("Help keep HNMO updated.", "Chung tay duy trì cập nhật HNMO."),
            new HubLocalizedText("Donate", "Ủng hộ"),
            new HubLocalizedText("Thank you for your support!", "Cảm ơn bạn đã ủng hộ!"),
            minCardVnd);

    /// <summary>Strip hides when Hub is unreachable, throws, is disabled (<c>enabled: false</c>), or has all methods off.</summary>
    [Test]
    public void HidesWhenUnreachableOrAllMethodsOff()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var offline = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(false, [], false, false, "offline"))));
        Assert.That(offline.FindAll("#dashboard-donation-strip"), Is.Empty);

        var disabled = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate(enabled: false)))));
        Assert.That(disabled.FindAll("#dashboard-donation-strip"), Is.Empty);

        var allOff = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], false, false, string.Empty, false, SampleDonate(true, false, false, false)))));
        Assert.That(allOff.FindAll("#dashboard-donation-strip"), Is.Empty);

        var loaderThrows = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromException<HubLicenceCatalogue>(new HttpRequestException("hub down"))));
        Assert.That(loaderThrows.FindAll("#dashboard-donation-strip"), Is.Empty);
    }

    /// <summary>Strip has no hide button and stays visible after clicking Later or after donating across QR, Transfer, and Stripe.</summary>
    [Test]
    public void StripNeverHidesAndRendersAllDonationFlows()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var calls = new List<(long Amount, string Provider)>();
        var cut = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate())))
            .Add(c => c.StartCheckoutAsync, (amount, provider, _, _) =>
            {
                calls.Add((amount, provider));
                return Task.FromResult(provider switch
                {
                    "payos" => new HubCheckout("https://pay.payos.vn/web/fixture", null, "Started", "Đã tạo", QrCode: "00020101021238570010A000000727"),
                    "bank" => new HubCheckout(null, new HubBankTransfer("970436", "Vietcombank", "0123456789", "NGUYEN VAN DONATE", amount, "HNMODN1", "don-1"), "Started", "Đã tạo"),
                    _ => new HubCheckout("https://checkout.stripe.com/c/pay/cs_test_1", null, "Started", "Đã tạo"),
                });
            }));

        var strip = cut.Find("#dashboard-donation-strip");
        Assert.That(strip.TextContent, Does.Contain("Support HNMO"));
        Assert.That(strip.TextContent, Does.Contain("Help keep HNMO updated."));
        // Strip has only the one donation button (no hide/dismiss button).
        Assert.That(strip.QuerySelectorAll("button").Length, Is.EqualTo(1));

        // Open screen -> choose Other < 10,000 shows validation error
        cut.Find("#donate-strip-open").Click();
        cut.Find("#donate-amount-other").Click();
        cut.Find("#donate-custom-amount").Change("5000");
        cut.Find("#donate-method-qr").Click();
        Assert.That(cut.Find("#donate-error").TextContent, Does.Contain("10,000"));
        Assert.That(calls, Is.Empty);

        // Over-max custom amount shows distinct maximum error instead of minimum error
        cut.Find("#donate-custom-amount").Change("600000000");
        cut.Find("#donate-method-qr").Click();
        Assert.That(cut.Find("#donate-error").TextContent, Does.Contain("at most 500,000,000 VND"));
        Assert.That(calls, Is.Empty);

        // Select 100,000 VND chip + Bank QR -> big QR, amount, "Open your bank app → Scan", thank-you text
        cut.Find("button[data-donate-amount='100000']").Click();
        cut.Find("#donate-method-qr").Click();
        Assert.That(cut.Find("#donate-qr-code svg"), Is.Not.Null);
        Assert.That(cut.Find("#donate-qr-amount").TextContent, Does.Contain("100,000"));
        Assert.That(cut.Find("#donate-qr-hint").TextContent, Does.Contain("Open your bank app → Scan"));
        Assert.That(cut.Find("#donate-thank-you").TextContent, Does.Contain("Thank you for your support!"));

        // Switch to Bank transfer -> 3 Copy rows (account, amount, reference)
        cut.Find("#donate-method-transfer").Click();
        Assert.That(cut.Find("#donate-transfer-account").TextContent, Is.EqualTo("0123456789"));
        Assert.That(cut.Find("#donate-transfer-reference").TextContent, Is.EqualTo("HNMODN1"));
        Assert.That(cut.FindAll("#donate-result-transfer button").Count, Is.EqualTo(3));

        // Click Other: Apple Pay, Google Pay, card -> fee note + window.open in new tab + thank-you text
        cut.Find("#donate-method-other").Click();
        Assert.That(cut.Find("#donate-fee-note").TextContent, Does.Contain("This method has a transaction fee"));
        Assert.That(ctx.JSInterop.Invocations.Any(i => i.Identifier == "open"), Is.True);

        // Clicking Later closes modal, strip stays visible forever
        cut.Find("#donate-screen-later").Click();
        Assert.That(cut.FindAll("#donate-screen"), Is.Empty);
        Assert.That(cut.FindAll("#dashboard-donation-strip").Count, Is.EqualTo(1));
    }

    /// <summary>Clipboard copy failure shows a separate manual-copy field instead of putting copied text inside the error alert.</summary>
    [Test]
    public void CopyFallbackShowsManualCopyBoxInsteadOfErrorAlert()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.SetupVoid("navigator.clipboard.writeText", _ => true).SetException(new JSException("clipboard denied"));

        var cut = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate())))
            .Add(c => c.StartCheckoutAsync, (amount, _, _, _) =>
                Task.FromResult(new HubCheckout(null, new HubBankTransfer("970436", "Vietcombank", "0123456789", "NGUYEN VAN DONATE", amount, "HNMODN1", "don-1"), "Started", "Đã tạo"))));

        cut.Find("#donate-strip-open").Click();
        cut.Find("#donate-method-transfer").Click();
        cut.Find("#donate-copy-account").Click();

        Assert.That(cut.FindAll("#donate-error"), Is.Empty);
        var fallback = cut.Find("#donate-copy-fallback");
        Assert.That(fallback.TextContent, Does.Contain("Could not copy automatically"));
        Assert.That(cut.Find("#donate-copy-fallback-value").GetAttribute("value"), Is.EqualTo("0123456789"));
    }

    /// <summary>Stripe card/wallet button is disabled with a note below minCardVnd (including blank and below-10k typing) while Bank QR and Bank transfer remain usable at 10,000 VND.</summary>
    [Test]
    public void StripeCardOptionDisabledBelowMinCardVndWhileBankAndQrRemainEnabled()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var calls = new List<(long Amount, string Provider)>();
        var cut = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate(amounts: [10_000, 15_000, 50_000]))))
            .Add(c => c.StartCheckoutAsync, (amount, provider, _, _) =>
            {
                calls.Add((amount, provider));
                return Task.FromResult(provider switch
                {
                    "payos" => new HubCheckout("https://pay.payos.vn/web/fixture", null, "Started", "Đã tạo", QrCode: "00020101021238570010A000000727"),
                    "bank" => new HubCheckout(null, new HubBankTransfer("970436", "Vietcombank", "0123456789", "NGUYEN VAN DONATE", amount, "HNMODN1", "don-1"), "Started", "Đã tạo"),
                    _ => new HubCheckout("https://checkout.stripe.com/c/pay/cs_test_1", null, "Started", "Đã tạo"),
                });
            }));

        cut.Find("#donate-strip-open").Click();

        // 10,000 VND preset: Stripe disabled + note shown; PayOS and Bank transfer enabled and work.
        Assert.That(cut.Find("#donate-method-other").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#donate-card-min-note").TextContent, Does.Contain("20,000 VND"));
        Assert.That(cut.Find("#donate-method-qr").HasAttribute("disabled"), Is.False);
        Assert.That(cut.Find("#donate-method-transfer").HasAttribute("disabled"), Is.False);

        cut.Find("#donate-method-qr").Click();
        cut.Find("#donate-method-transfer").Click();
        Assert.That(calls, Is.EqualTo(new[] { (10_000L, "payos"), (10_000L, "bank") }));

        // 15,000 VND preset: Stripe still disabled.
        cut.Find("button[data-donate-amount='15000']").Click();
        Assert.That(cut.Find("#donate-method-other").HasAttribute("disabled"), Is.True);

        // 50,000 VND preset: Stripe enabled and note hidden.
        cut.Find("button[data-donate-amount='50000']").Click();
        Assert.That(cut.Find("#donate-method-other").HasAttribute("disabled"), Is.False);
        Assert.That(cut.FindAll("#donate-card-min-note"), Is.Empty);
        cut.Find("#donate-method-other").Click();
        Assert.That(calls[^1], Is.EqualTo((50_000L, "stripe")));

        // Custom amount live oninput typing (19,999, 5,000, blank, then 25,000) updates Stripe disabled state without blur.
        cut.Find("#donate-amount-other").Click();
        cut.Find("#donate-custom-amount").Input("19999");
        Assert.That(cut.Find("#donate-method-other").HasAttribute("disabled"), Is.True);

        cut.Find("#donate-custom-amount").Input("5000");
        Assert.That(cut.Find("#donate-method-other").HasAttribute("disabled"), Is.True);
        Assert.That(cut.FindAll("#donate-card-min-note"), Has.Count.EqualTo(1));

        cut.Find("#donate-custom-amount").Input(string.Empty);
        Assert.That(cut.Find("#donate-method-other").HasAttribute("disabled"), Is.True);

        cut.Find("#donate-custom-amount").Input("25000");
        Assert.That(cut.Find("#donate-method-other").HasAttribute("disabled"), Is.False);

        // Custom hub minCardVnd (25,000 VND) disables Stripe at 20,000 VND.
        var customMinCut = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate(amounts: [20_000, 30_000], minCardVnd: 25_000)))));
        customMinCut.Find("#donate-strip-open").Click();
        Assert.That(customMinCut.Find("#donate-method-other").HasAttribute("disabled"), Is.True);
        Assert.That(customMinCut.Find("#donate-card-min-note").TextContent, Does.Contain("25,000 VND"));
    }

    /// <summary>Renders Vietnamese strings and consistent <c>.</c> VND grouping across chips, labels, QR, bank transfer, and validation errors.</summary>
    [Test]
    public void RendersVietnameseCultureWithDotGroupingAndDerivedMinimumLabels()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.SetupVoid("navigator.clipboard.writeText", _ => true).SetException(new JSException("denied"));

        var cut = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate(amounts: [15_000, 100_000]))))
            .Add(c => c.StartCheckoutAsync, (amount, provider, _, _) => Task.FromResult(provider switch
            {
                "payos" => new HubCheckout("https://pay.payos.vn/web/vi1", null, "Started", "Đã tạo", QrCode: "00020101021238570010A000000727"),
                "bank" => new HubCheckout(null, new HubBankTransfer("970436", "Vietcombank", "0123456789", "NGUYEN VAN DONATE", amount, "HNMODN1", "don-vi"), "Started", "Đã tạo"),
                _ => new HubCheckout("https://checkout.stripe.com/c/pay/cs_vi_1", null, "Started", "Đã tạo"),
            })));

        Assert.That(cut.Find("#donate-strip-title").TextContent, Is.EqualTo("Ủng hộ HNMO"));
        Assert.That(cut.Find("#donate-strip-message").TextContent, Is.EqualTo("Chung tay duy trì cập nhật HNMO."));
        Assert.That(cut.Find("#donate-strip-open").TextContent.Trim(), Is.EqualTo("Ủng hộ"));

        cut.Find("#donate-strip-open").Click();
        Assert.That(cut.Find("button[data-donate-amount='15000']").TextContent.Trim(), Is.EqualTo("15.000 VND"));
        Assert.That(cut.Find("button[data-donate-amount='100000']").TextContent.Trim(), Is.EqualTo("100.000 VND"));
        Assert.That(cut.Find("#donate-amount-other").GetAttribute("title"), Does.Contain("10.000 VND"));
        Assert.That(cut.Find("#donate-card-min-note").TextContent, Does.Contain("20.000 VND"));

        cut.Find("#donate-amount-other").Click();
        Assert.That(cut.Find("label[for='donate-custom-amount']").TextContent, Does.Contain("10.000 VND"));

        cut.Find("#donate-custom-amount").Input(string.Empty);
        cut.Find("#donate-method-qr").Click();
        Assert.That(cut.Find("#donate-error").TextContent, Does.Contain("từ 10.000 VND đến 500.000.000 VND"));

        cut.Find("#donate-custom-amount").Input("600000000");
        cut.Find("#donate-method-qr").Click();
        Assert.That(cut.Find("#donate-error").TextContent, Does.Contain("tối đa 500.000.000 VND"));

        cut.Find("button[data-donate-amount='100000']").Click();
        cut.Find("#donate-method-qr").Click();
        Assert.That(cut.Find("#donate-qr-amount").TextContent, Is.EqualTo("100.000 VND"));
        Assert.That(cut.Find("#donate-qr-hint").TextContent, Is.EqualTo("Mở app ngân hàng → Quét"));
        Assert.That(cut.Find("#donate-thank-you").TextContent, Does.Contain("Cảm ơn bạn đã ủng hộ!"));

        cut.Find("#donate-method-transfer").Click();
        Assert.That(cut.Find("#donate-transfer-amount").TextContent, Is.EqualTo("100.000 VND"));
        cut.Find("#donate-copy-reference").Click();
        Assert.That(cut.Find("#donate-copy-fallback").TextContent, Does.Contain("Không thể copy tự động"));

        cut.Find("#donate-method-other").Click();
        Assert.That(cut.Find("#donate-fee-note").TextContent, Does.Contain("Phương thức này có phí giao dịch"));
    }

    /// <summary>Changing preset chip, selecting Other, or typing a custom amount clears stale QR/bank/Stripe instructions, copy fallback, and thank-you banner; empty preset list defaults to custom.</summary>
    [Test]
    public void ClearsStaleCheckoutStateOnAmountChangeAndSupportsEmptyAmountsList()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.SetupVoid("navigator.clipboard.writeText", _ => true).SetException(new JSException("denied"));

        var emptyAmountsCut = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate(amounts: [])))));
        emptyAmountsCut.Find("#donate-strip-open").Click();
        Assert.That(emptyAmountsCut.Find("#donate-custom-amount").GetAttribute("value"), Is.EqualTo("50000"));

        var cut = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate(amounts: [50_000, 100_000]))))
            .Add(c => c.StartCheckoutAsync, (amount, provider, _, _) => Task.FromResult(provider switch
            {
                "payos" => new HubCheckout("https://pay.payos.vn/web/fixture", null, "Started", "Đã tạo", QrCode: "00020101021238570010A000000727"),
                "bank" => new HubCheckout(null, new HubBankTransfer("970436", "Vietcombank", "0123456789", "NGUYEN VAN DONATE", amount, "HNMODN1", "don-1"), "Started", "Đã tạo"),
                _ => new HubCheckout("https://checkout.stripe.com/c/pay/cs_test_1", null, "Started", "Đã tạo"),
            })));

        cut.Find("#donate-strip-open").Click();

        // Start QR for 50,000 -> switch chip to 100,000 clears QR and thank-you immediately.
        cut.Find("#donate-method-qr").Click();
        Assert.That(cut.FindAll("#donate-result-qr"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#donate-thank-you"), Has.Count.EqualTo(1));
        cut.Find("button[data-donate-amount='100000']").Click();
        Assert.That(cut.FindAll("#donate-result-qr"), Is.Empty);
        Assert.That(cut.FindAll("#donate-thank-you"), Is.Empty);

        // Start Bank transfer + trigger copy fallback -> clicking Other clears transfer details, fallback, and thank-you.
        cut.Find("#donate-method-transfer").Click();
        cut.Find("#donate-copy-account").Click();
        Assert.That(cut.FindAll("#donate-result-transfer"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#donate-copy-fallback"), Has.Count.EqualTo(1));
        cut.Find("#donate-amount-other").Click();
        Assert.That(cut.FindAll("#donate-result-transfer"), Is.Empty);
        Assert.That(cut.FindAll("#donate-copy-fallback"), Is.Empty);
        Assert.That(cut.FindAll("#donate-thank-you"), Is.Empty);

        // Start Stripe on custom 50,000 -> typing a new custom value clears Stripe link, fee note, and thank-you.
        cut.Find("#donate-method-other").Click();
        Assert.That(cut.FindAll("#donate-result-other"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#donate-fee-note"), Has.Count.EqualTo(1));
        cut.Find("#donate-custom-amount").Input("75000");
        Assert.That(cut.FindAll("#donate-result-other"), Is.Empty);
        Assert.That(cut.FindAll("#donate-fee-note"), Is.Empty);
        Assert.That(cut.FindAll("#donate-thank-you"), Is.Empty);
    }

    /// <summary>Re-verifies URLs, QR payloads, and bank amounts inside <see cref="DonationStrip"/> so unsafe links, URL-as-QR, oversized QR payloads, and bank fallthroughs never render or crash.</summary>
    [Test]
    public void EnforcesComponentLevelUrlQrAndBankSafety()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        HubCheckout nextResult = new(null, null, "Fail", "Lỗi");
        var cut = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate())))
            .Add(c => c.StartCheckoutAsync, (_, _, _, _) => Task.FromResult(nextResult)));

        cut.Find("#donate-strip-open").Click();

        // 1. Unsafe Stripe URLs (non-HTTPS, UserInfo, custom port, evil host) never call window.open or render href.
        foreach (var unsafeUrl in new[]
        {
            "http://checkout.stripe.com/c/pay/1",
            "https://user:pass\u0040checkout.stripe.com/c/pay/1",
            "https://checkout.stripe.com:8443/c/pay/1",
            "https://evil.example/phish",
        })
        {
            nextResult = new HubCheckout(unsafeUrl, null, "Started", "Đã tạo");
            cut.Find("#donate-method-other").Click();
            Assert.That(ctx.JSInterop.Invocations.Any(i => i.Identifier == "open"), Is.False);
            Assert.That(cut.FindAll("#donate-stripe-link"), Is.Empty);
            Assert.That(cut.FindAll("#donate-thank-you"), Is.Empty);
            Assert.That(cut.Find("#donate-error").TextContent, Does.Contain("no valid payment page"));
        }

        // 2. PayOS with URL only (no QrCode) renders web link instead of encoding URL as a bank-scan QR.
        nextResult = new HubCheckout("https://pay.payos.vn/web/url-only", null, "Started", "Đã tạo", QrCode: null);
        cut.Find("#donate-method-qr").Click();
        Assert.That(cut.FindAll("#donate-qr-code"), Is.Empty, "Must never encode web URL as bank-scan QR.");
        Assert.That(cut.Find("#donate-payos-link").GetAttribute("href"), Is.EqualTo("https://pay.payos.vn/web/url-only"));
        Assert.That(cut.FindAll("#donate-thank-you"), Has.Count.EqualTo(1));

        // 3. PayOS with valid EMVCo QrCode only (Url: null) renders inline QR without link.
        nextResult = new HubCheckout(null, null, "Started", "Đã tạo", QrCode: "00020101021238570010A000000727");
        cut.Find("#donate-method-qr").Click();
        Assert.That(cut.Find("#donate-qr-code svg"), Is.Not.Null);
        Assert.That(cut.FindAll("#donate-payos-link"), Is.Empty);
        Assert.That(cut.FindAll("#donate-thank-you"), Has.Count.EqualTo(1));

        // 4. Oversized QrCode (> 5,000 chars) does not crash Blazor circuit with DataTooLongException.
        var hugeQr = "000201" + new string('0', 5000);
        nextResult = new HubCheckout(null, null, "Started", "Đã tạo", QrCode: hugeQr);
        Assert.DoesNotThrow(() => cut.Find("#donate-method-qr").Click());
        Assert.That(cut.FindAll("#donate-qr-code"), Is.Empty);
        Assert.That(cut.FindAll("#donate-thank-you"), Is.Empty);
        Assert.That(cut.Find("#donate-error").TextContent, Does.Contain("no valid payment page"));

        // 5. Bank checkout with mismatched amount or malformed bank + stray URL shows error and no thank-you.
        nextResult = new HubCheckout(null, new HubBankTransfer("970436", "VCB", "0123456789", "DONATE", 999_000, "HNMODN1", "don-1"), "Started", "Đã tạo");
        cut.Find("#donate-method-transfer").Click();
        Assert.That(cut.FindAll("#donate-result-transfer"), Is.Empty);
        Assert.That(cut.FindAll("#donate-thank-you"), Is.Empty);
        Assert.That(cut.Find("#donate-error").TextContent, Does.Contain("invalid bank transfer"));

        nextResult = new HubCheckout("https://checkout.stripe.com/c/pay/stray", null, "Started", "Đã tạo");
        cut.Find("#donate-method-transfer").Click();
        Assert.That(cut.FindAll("#donate-result-transfer"), Is.Empty);
        Assert.That(cut.FindAll("#donate-thank-you"), Is.Empty);
        Assert.That(cut.Find("#donate-error").TextContent, Does.Contain("invalid bank transfer"));
    }

    /// <summary>Handles thrown checkout exceptions, blocked Stripe pop-ups (<see cref="JSException"/>), and mid-flight <see cref="DonationStrip.Dispose"/> without leaking or stuck busy state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HandlesCheckoutExceptionsBlockedPopupsAndMidFlightDisposeAsync()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.SetupVoid("open", _ => true).SetException(new JSException("popup blocked"));

        var shouldThrow = true;
        var cut = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate())))
            .Add(c => c.StartCheckoutAsync, (_, _, _, _) => shouldThrow
                ? Task.FromException<HubCheckout>(new HttpRequestException("network failure"))
                : Task.FromResult(new HubCheckout("https://checkout.stripe.com/c/pay/cs_popup_1", null, "Started", "Đã tạo"))));

        cut.Find("#donate-strip-open").Click();

        // 1. Thrown checkout exception clears _busy and shows localized error.
        cut.Find("#donate-method-qr").Click();
        Assert.That(cut.Find("#donate-error").TextContent, Does.Contain("Could not start the donation"));
        Assert.That(cut.Find("#donate-method-qr").HasAttribute("disabled"), Is.False);

        // 2. Blocked pop-up (JSException on window.open) keeps fallback Stripe link and thank-you banner visible.
        shouldThrow = false;
        cut.Find("#donate-method-other").Click();
        Assert.That(cut.Find("#donate-stripe-link").GetAttribute("href"), Is.EqualTo("https://checkout.stripe.com/c/pay/cs_popup_1"));
        Assert.That(cut.FindAll("#donate-thank-you"), Has.Count.EqualTo(1));

        // 3. Mid-flight Dispose cancels pending checkout and skips window.open after completion.
        using var disposeCtx = new BunitContext();
        disposeCtx.JSInterop.Mode = JSRuntimeMode.Loose;
        var pendingCheckout = new TaskCompletionSource<HubCheckout>(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposableCut = disposeCtx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate())))
            .Add(c => c.StartCheckoutAsync, (_, _, _, _) => pendingCheckout.Task));

        disposableCut.Find("#donate-strip-open").Click();
        var clickTask = disposableCut.Find("#donate-method-other").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        disposableCut.Instance.Dispose();
        disposableCut.Instance.Dispose(); // idempotent second Dispose
        pendingCheckout.SetResult(new HubCheckout("https://checkout.stripe.com/c/pay/cs_after_dispose", null, "Started", "Đã tạo"));
        await clickTask.ConfigureAwait(false);

        Assert.That(disposeCtx.JSInterop.Invocations.Any(i => i.Identifier == "open"), Is.False, "Must never call window.open after Dispose.");
    }

    /// <summary>
    /// Renders immediately without blocking when the hub hangs (e.g., firewall drops traffic),
    /// shows the strip once the post-render fetch completes, and ignores late completion after Dispose.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RendersImmediatelyWhileHubPendingAndHandlesLateOrDisposedCompletionAsync()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var pending = new TaskCompletionSource<HubLicenceCatalogue>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loadCalls = 0;
        var cut = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () =>
            {
                loadCalls++;
                return pending.Task;
            }));

        // First render completes immediately without waiting for the hub.
        Assert.That(loadCalls, Is.EqualTo(1));
        Assert.That(cut.FindAll("#dashboard-donation-strip"), Is.Empty);

        // Once the post-render fetch succeeds, the strip appears.
        pending.SetResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate()));
        await cut.WaitForAssertionAsync(() =>
        {
            Assert.That(cut.FindAll("#dashboard-donation-strip"), Has.Count.EqualTo(1));
        }).ConfigureAwait(false);

        // If the component is disposed while a hung hub request is still in flight, late completion or timeout does not throw.
        using var disposeCtx = new BunitContext();
        disposeCtx.JSInterop.Mode = JSRuntimeMode.Loose;
        var hung = new TaskCompletionSource<HubLicenceCatalogue>(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposedCut = disposeCtx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => hung.Task));

        Assert.That(disposedCut.FindAll("#dashboard-donation-strip"), Is.Empty);
        disposedCut.Instance.Dispose();
        hung.SetException(new TaskCanceledException("hub timed out"));
        await Task.Yield();
        Assert.That(disposedCut.FindAll("#dashboard-donation-strip"), Is.Empty);
    }
}
