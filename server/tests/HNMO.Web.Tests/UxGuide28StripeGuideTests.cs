// <copyright file="UxGuide28StripeGuideTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using HNMO.Web.AdminPanel.Components.Dashboard;
using NUnit.Framework;

/// <summary>
/// Verifies UX-GUIDE-28 Stripe payment-toggle and webhook safety guide card EN/VI parity, zero secret exposure, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide28StripeGuideTests
{
    [Test]
    public void GuideRules_CoverToggleEnforceFeatureGatesWebhookAndRotation_InEnAndVi()
    {
        var rules = StripeSafetyGuideCard.GuideRules;
        Assert.That(rules, Has.Count.EqualTo(4));

        foreach (var rule in rules)
        {
            Assert.That(rule.Id, Is.Not.Null.And.Not.Empty);
            Assert.That(rule.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(rule.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(rule.DetailEn, Is.Not.Null.And.Not.Empty);
            Assert.That(rule.DetailVi, Is.Not.Null.And.Not.Empty);
        }

        Assert.That(rules.Any(r => r.DetailEn.Contains("enforceFeatureGates = false") && r.DetailVi.Contains("enforceFeatureGates = false")), Is.True);
        Assert.That(rules.Any(r => r.Id == "webhook-verification"), Is.True);
        Assert.That(rules.Any(r => r.Id == "zero-downtime-rotation"), Is.True);
    }

    [Test]
    public void StripeSafetyGuideSource_HasZeroHygieneViolationsAndZeroSecrets()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "StripeSafetyGuideCard.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Not.Contain("sk_live_"));
        Assert.That(content, Does.Not.Contain("whsec_"));
        Assert.That(content, Does.Contain("stripe-safety-guide-card"));
    }
}
