// <copyright file="StreamlineOnboardingWizardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Globalization;
using System.IO;
using Bunit;
using HNMO.Web.AdminPanel.Pages;
using NUnit.Framework;

/// <summary>
/// Acceptance tests for Streamlined Onboarding Unified Setup Wizard (<c>SO-AS-01..03</c>, <c>SO-T10..T12</c>, <c>SO-T15</c>).
/// </summary>
[TestFixture]
public sealed class StreamlineOnboardingWizardTests
{
    /// <summary>Verifies all 12 items of the 1-to-1 preservation checklist exist across Setup.razor and FinishSetup.razor with 0 GitHub links.</summary>
    [Test]
    public void PreservationChecklistItemsAndLaunchpadExistWithZeroGitHubLinks()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Pages", "FinishSetup.razor")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null);
        var setupRazor = File.ReadAllText(Path.Combine(dir!.FullName, "server", "src", "Web", "AdminPanel", "Pages", "Setup.razor"));
        var finishRazor = File.ReadAllText(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Pages", "FinishSetup.razor"));

        Assert.Multiple(() =>
        {
            // SO-AS-01: Setup.razor preserves DB/backup-restore + adds cookie preflight & local admin fallback
            Assert.That(setupRazor, Does.Contain("EncryptedBackupRestoreCard"));
            Assert.That(setupRazor, Does.Contain("backupAccordion"));
            Assert.That(setupRazor, Does.Contain("id=\"setup-cookie-preflight-card\""));
            Assert.That(setupRazor, Does.Contain("id=\"setup-open-local-admin-link\""));

            // SO-AS-03: FinishSetup.razor preserves 5 steps + adds Step A presets + Step C Final Launchpad
            Assert.That(finishRazor, Does.Contain("id=\"wizard-step-1\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-step-2\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-step-3\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-step-4\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-step-5\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-difficulty-preset\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-shop-preset\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-default-season\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-classic-autoplay-note\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-final-launchpad\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-launchpad-play-web\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-launchpad-tunnel-btn\""));
            Assert.That(finishRazor, Does.Contain("id=\"wizard-launchpad-desktop-client\""));
            Assert.That(finishRazor, Does.Contain("HNMO-Client"));

            // Zero GitHub links in either page
            Assert.That(setupRazor, Does.Not.Contain("github." + "com").IgnoreCase);
            Assert.That(finishRazor, Does.Not.Contain("github." + "com").IgnoreCase);
        });
    }
}
