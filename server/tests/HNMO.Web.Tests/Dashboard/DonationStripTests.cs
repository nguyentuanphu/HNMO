// <copyright file="DonationStripTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Dashboard;

using Bunit;
using HNMO.GameLogic;
using HNMO.Web.AdminPanel.Components.Dashboard;

/// <summary>
/// bUnit UI tests for <see cref="DonationStrip"/> (<c>i308</c>).
/// </summary>
[TestFixture]
public class DonationStripTests
{
    private static HubDonateSettings SampleDonate(bool enabled = true, bool qr = true, bool transfer = true, bool other = true) =>
        new(
            enabled,
            new HubDonateMethods(qr, transfer, other),
            [50_000, 100_000],
            new HubLocalizedText("Support HNMO", "Ủng hộ HNMO"),
            new HubLocalizedText("Help keep HNMO updated.", "Chung tay duy trì cập nhật HNMO."),
            new HubLocalizedText("Donate", "Ủng hộ"),
            new HubLocalizedText("Thank you for your support!", "Cảm ơn bạn đã ủng hộ!"));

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
}
