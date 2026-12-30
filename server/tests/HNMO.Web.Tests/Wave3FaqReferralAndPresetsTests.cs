// <copyright file="Wave3FaqReferralAndPresetsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Bunit;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Components.Shared;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Verifies Wave 3 deliverables:
/// 1) Real-Host Troubleshooting FAQ entries (EN + VI) in <see cref="AdminGuideCatalog"/>.
/// 2) Fail-closed <see cref="HostReferralInviteCard"/> &amp; <see cref="HostReferralService"/>.
/// 3) EN + VI <c>(i)</c> InfoTip catalog (<see cref="AdminPresetHelpCatalog"/>) &amp; <see cref="PresetInfoTip"/>.
/// </summary>
[TestFixture]
public class Wave3FaqReferralAndPresetsTests
{
    [Test]
    public void RealHostTroubleshootingFaqs_ExistInEnAndVi_AndAreSearchable()
    {
        var ids = new[]
        {
            "faq-xshop-cashshop",
            "faq-elf-skill-orbs",
            "faq-google-signin-cookies",
            "faq-separate-client-server-folders",
        };

        foreach (var id in ids)
        {
            var article = AdminGuideCatalog.Articles.FirstOrDefault(a => a.Id == id);
            Assert.That(article, Is.Not.Null, $"Missing FAQ article {id}");
            Assert.That(article!.TitleEn, Is.Not.Empty);
            Assert.That(article.TitleVi, Is.Not.Empty);
            Assert.That(article.BodyEn, Is.Not.Empty);
            Assert.That(article.BodyVi, Is.Not.Empty);
        }

        Assert.That(AdminGuideCatalog.Search("safezone").Any(a => a.Id == "faq-xshop-cashshop"), Is.True);
        Assert.That(AdminGuideCatalog.Search("Triple Shot").Any(a => a.Id == "faq-elf-skill-orbs"), Is.True);
        Assert.That(AdminGuideCatalog.Search("Group 12").Any(a => a.Id == "faq-elf-skill-orbs"), Is.True);
        Assert.That(AdminGuideCatalog.Search("Cookies disabled").Any(a => a.Id == "faq-google-signin-cookies"), Is.True);
        Assert.That(AdminGuideCatalog.Search("HNMO.exe").Any(a => a.Id == "faq-separate-client-server-folders"), Is.True);
    }

    [Test]
    public void HostReferralService_FailsClosedWhenOffOrInvalid_AndPersistsValidState()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-w3-ref-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var statePath = Path.Combine(tempDir, "host-referral-state.json");
            var service = new HostReferralService(statePath);

            // Missing file -> fail-closed null.
            Assert.That(service.GetCardState(), Is.Null);

            // Master switch OFF -> rejected & fail-closed.
            var disabled = CreateReferralState(enabled: false, qualifiedCount: 3);
            Assert.That(service.TryAcceptState(JsonSerializer.Serialize(disabled)), Is.False);
            Assert.That(service.GetCardState(), Is.Null);

            // Valid enabled state -> accepted & readable.
            var enabled = CreateReferralState(enabled: true, qualifiedCount: 3);
            Assert.That(service.TryAcceptState(JsonSerializer.Serialize(enabled)), Is.True);
            var loaded = service.GetCardState();
            Assert.That(loaded, Is.Not.Null);
            Assert.That(HostReferralValidator.BuildInviteUrl(loaded!.ReferralCode), Is.EqualTo("https://hnmo.au/?ref=HOST1234"));
            Assert.That(HostReferralValidator.ComputeProgressPercent(loaded.QualifiedHostsCount), Is.EqualTo(30));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void HostReferralInviteCard_HiddenWhenDisabled_AndRendersEnViInviteAndMilestones()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            using var ctx = new Bunit.BunitContext();

            // Hidden when unconfigured or disabled.
            var emptyCut = ctx.Render<HostReferralInviteCard>();
            Assert.That(emptyCut.Markup.Trim(), Is.Empty);

            var offCut = ctx.Render<HostReferralInviteCard>(p => p.Add(x => x.StateOverride, CreateReferralState(enabled: false, qualifiedCount: 2)));
            Assert.That(offCut.Markup.Trim(), Is.Empty);

            var state = CreateReferralState(enabled: true, qualifiedCount: 3);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var enCut = ctx.Render<HostReferralInviteCard>(p => p.Add(x => x.StateOverride, state));
            Assert.That(enCut.Markup, Does.Contain("https://hnmo.au/?ref=HOST1234"));
            Assert.That(enCut.Markup, Does.Contain("3 / 10 qualified"));
            Assert.That(enCut.Markup, Does.Contain("width: 30%"));
            Assert.That(enCut.FindAll("[data-milestone-tier]").Count, Is.EqualTo(4));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            var viCut = ctx.Render<HostReferralInviteCard>(p => p.Add(x => x.StateOverride, state));
            Assert.That(viCut.Markup, Does.Contain("3 / 10 host đạt chuẩn"));
            Assert.That(viCut.Markup, Does.Contain("https://hnmo.au/?ref=HOST1234"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    [Test]
    public void AdminPresetHelpCatalog_AndPresetInfoTip_CoverAllSixPresetsInEnAndVi()
    {
        var expectedIds = new[]
        {
            "preset-easy-medium-hard",
            "preset-shop-original-plus0",
            "preset-bot-gear-tier",
            "preset-autoplay-host-policy",
            "preset-engagement-suite",
            "preset-cross-host-equalized-fair-play",
        };

        Assert.That(AdminPresetHelpCatalog.All.Count, Is.EqualTo(6));
        foreach (var id in expectedIds)
        {
            var entry = AdminPresetHelpCatalog.FindById(id);
            Assert.That(entry, Is.Not.Null, $"Missing preset help {id}");
            Assert.That(entry!.InfoTipEn, Is.Not.Empty);
            Assert.That(entry.InfoTipVi, Is.Not.Empty);
        }

        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            using var ctx = new Bunit.BunitContext();
            var sample = AdminPresetHelpCatalog.FindById("preset-shop-original-plus0")!;

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var enTip = ctx.Render<PresetInfoTip>(p => p
                .Add(x => x.TextEn, sample.InfoTipEn)
                .Add(x => x.TextVi, sample.InfoTipVi));
            Assert.That(enTip.Markup, Does.Contain(sample.InfoTipEn));
            enTip.Find("button.hn-preset-infotip__btn").Click();
            Assert.That(enTip.Find(".hn-preset-infotip__body").TextContent, Is.EqualTo(sample.InfoTipEn));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            var viTip = ctx.Render<PresetInfoTip>(p => p
                .Add(x => x.TextEn, sample.InfoTipEn)
                .Add(x => x.TextVi, sample.InfoTipVi));
            Assert.That(viTip.Markup, Does.Contain(sample.InfoTipVi));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    private static HostReferralCardState CreateReferralState(bool enabled, int qualifiedCount)
    {
        return new HostReferralCardState(
            SchemaVersion: 1,
            MasterSwitch: new ReferralMasterSwitch(
                FeatureId: HostReferralValidator.FeatureId,
                PolicyDomain: "HNMO-FEATURE-POLICY-V1\n",
                DefaultEnabled: false,
                Enabled: enabled,
                FailClosedWhenPolicyInvalid: true,
                Revision: 1),
            ReferralCode: "HOST1234",
            QualifiedHostsCount: qualifiedCount,
            MonthlyQualificationsRemaining: 5,
            Milestones:
            [
                new("tier_1_brand_and_hd", 1, "brand_hd", new("Custom Brand + HD Pack", "Thương hiệu + Gói HD"), ["custom-branding"]),
                new("tier_3_engagement_early_access", 3, "engage_ea", new("Engagement Suite", "Bộ Giữ chân"), ["engagement:daily-quests-pass"]),
                new("tier_5_ai_transmog_scale", 5, "ai_scale", new("25 Players / 2 Seasons", "25 Người / 2 Season"), ["free-cap-25-players-2-seasons"], 25, 2),
                new("tier_10_founding_partner", 10, "founding_10", new("Founding Partner", "Đối tác Sáng lập"), ["priority-1on1-support"]),
            ],
            Invariants: new ReferralProgramInvariants(
                NoCashPayouts: true,
                NoPricingInContract: true,
                EnforceFeatureGates: false,
                NoRegularPolling: true,
                ClassicAutoPlayRemainsLockedOff: true,
                ZeroGitHubLinksInUi: true));
    }
}
