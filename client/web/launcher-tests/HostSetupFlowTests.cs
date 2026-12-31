// <copyright file="HostSetupFlowTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System;
using System.IO;
using HNMO.Tray;
using NUnit.Framework;

/// <summary>Tests for the shared launcher Setup state, navigation guard, and community link reader.</summary>
[TestFixture]
public sealed class HostSetupFlowTests
{
    /// <summary>Verifies step resolution across first start, Google wait, password route, WebView fallback, and completed second start.</summary>
    [Test]
    public void ResolveStep_CoversAllStatesAndNeverReopensAfterCompletion()
    {
        Assert.That(HostSetupFlow.ShouldShowSetupByItself(hasAdminAccount: false, setupCompleted: false), Is.True);
        Assert.That(HostSetupFlow.ShouldShowSetupByItself(hasAdminAccount: true, setupCompleted: false), Is.True);
        Assert.That(HostSetupFlow.ShouldShowSetupByItself(hasAdminAccount: true, setupCompleted: true), Is.False);

        Assert.That(HostSetupFlow.ResolveStep(false, false, false, true), Is.EqualTo(SetupWizardStep.CreateAccount));
        Assert.That(HostSetupFlow.ResolveStep(false, false, true, true), Is.EqualTo(SetupWizardStep.WaitingGoogleBrowser));
        Assert.That(HostSetupFlow.ResolveStep(true, false, true, true), Is.EqualTo(SetupWizardStep.FinishSetup));
        Assert.That(HostSetupFlow.ResolveStep(true, true, false, true), Is.EqualTo(SetupWizardStep.None));
        Assert.That(HostSetupFlow.ResolveStep(false, false, false, false), Is.EqualTo(SetupWizardStep.FallbackBrowser));
    }

    /// <summary>Verifies only loopback local admin URLs on the expected port stay embedded; Google and external links open outside.</summary>
    [Test]
    public void ClassifyNavigation_AllowsOnlyLocalAdminOriginAndRoutesGoogleOutside()
    {
        Assert.That(HostSetupFlow.ClassifyNavigation(new Uri("http://127.0.0.1:8095/create-host-account"), 8095), Is.EqualTo(SetupNavigationTarget.AllowedEmbedded));
        Assert.That(HostSetupFlow.ClassifyNavigation(new Uri("http://localhost:8095/finish-setup"), 8095), Is.EqualTo(SetupNavigationTarget.AllowedEmbedded));
        Assert.That(HostSetupFlow.ClassifyNavigation(new Uri("http://127.0.0.1:8095/admin-auth/google"), 8095), Is.EqualTo(SetupNavigationTarget.GoogleOAuthExternal));
        Assert.That(HostSetupFlow.ClassifyNavigation(new Uri("https://accounts.google.com/o/oauth2/v2/auth"), 8095), Is.EqualTo(SetupNavigationTarget.GoogleOAuthExternal));
        Assert.That(HostSetupFlow.ClassifyNavigation(new Uri("http://127.0.0.1:9999/finish-setup"), 8095), Is.EqualTo(SetupNavigationTarget.ExternalBrowser));
        Assert.That(HostSetupFlow.ClassifyNavigation(new Uri("https://evil.example/"), 8095), Is.EqualTo(SetupNavigationTarget.ExternalBrowser));
    }

    /// <summary>Verifies <c>save/hub-community-links.json</c> hides disabled/invalid links and surfaces valid HTTPS Discord/Zalo links.</summary>
    [Test]
    public void ReadCommunityLinks_ReadsValidHttpsLinksAndHidesMissingOrDisabled()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-links-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            Assert.That(HostSetupFlow.ReadCommunityLinks(tempDir), Is.EqualTo(new LauncherCommunityLinks(null, null)));

            File.WriteAllText(
                Path.Combine(tempDir, "hub-community-links.json"),
                """
                {
                  "schemaVersion": 1,
                  "config": {
                    "enabled": true,
                    "links": [
                      { "kind": "discord", "enabled": true, "url": "https://discord.gg/hnmo" },
                      { "kind": "zalo", "enabled": false, "url": "https://zalo.me/g/disabled" },
                      { "kind": "zalo", "enabled": true, "url": "http://insecure.example/zalo" }
                    ]
                  }
                }
                """);

            var links = HostSetupFlow.ReadCommunityLinks(tempDir);
            Assert.That(links.DiscordUrl, Is.EqualTo("https://discord.gg/hnmo"));
            Assert.That(links.ZaloUrl, Is.Null);
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }
}
