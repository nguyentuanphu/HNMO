// <copyright file="DonationStripTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Dashboard;

using Bunit;
using HNMO.GameLogic;
using HNMO.Web.AdminPanel.Components.Dashboard;
using Microsoft.JSInterop;

/// <summary>
/// bUnit UI tests for <see cref="DonationStrip"/> (<c>i308</c>).
/// </summary>
[TestFixture]
public class DonationStripTests
{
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

    /// <summary>Strip hides when Hub is unreachable or disabled or when all methods are off.</summary>
    [Test]
    public void HidesWhenUnreachableOrAllMethodsOff()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var offline = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(false, [], false, false, "offline"))));
        Assert.That(offline.FindAll("#dashboard-donation-strip"), Is.Empty);

        var allOff = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], false, false, string.Empty, false, SampleDonate(true, false, false, false)))));
        Assert.That(allOff.FindAll("#dashboard-donation-strip"), Is.Empty);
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

    /// <summary>Stripe card/wallet button is disabled with a note below minCardVnd while Bank QR and Bank transfer remain usable at 10,000 VND.</summary>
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

        // Custom amount 19,999 VND disables Stripe again.
        cut.Find("#donate-amount-other").Click();
        cut.Find("#donate-custom-amount").Change("19999");
        Assert.That(cut.Find("#donate-method-other").HasAttribute("disabled"), Is.True);

        // Custom hub minCardVnd (25,000 VND) disables Stripe at 20,000 VND.
        var customMinCut = ctx.Render<DonationStrip>(p => p
            .Add(c => c.LoadCatalogueAsync, () => Task.FromResult(new HubLicenceCatalogue(true, [], true, true, string.Empty, true, SampleDonate(amounts: [20_000, 30_000], minCardVnd: 25_000)))));
        customMinCut.Find("#donate-strip-open").Click();
        Assert.That(customMinCut.Find("#donate-method-other").HasAttribute("disabled"), Is.True);
        Assert.That(customMinCut.Find("#donate-card-min-note").TextContent, Does.Contain("25,000 VND"));
    }
}
