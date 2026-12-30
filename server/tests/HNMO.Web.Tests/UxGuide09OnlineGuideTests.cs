// <copyright file="UxGuide09OnlineGuideTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HNMO.Web.AdminPanel.Services;

/// <summary>Verifies UX-GUIDE-09 /online-guide EN/VI parity, 3 online options, port checklist, and zero hygiene hits.</summary>
[TestFixture]
public sealed class UxGuide09OnlineGuideTests
{
    /// <summary>Verifies OnlineGuide.razor covers all 3 options, port checklist, copyable commands, troubleshooting, and 0 GitHub links.</summary>
    [Test]
    public void OnlineGuidePageHasEnViParityAndAllThreeDeploymentOptions()
    {
        var webRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel"));
        var pagePath = Path.Combine(webRoot, "Pages", "OnlineGuide.razor");
        Assert.That(File.Exists(pagePath), Is.True);

        var content = File.ReadAllText(pagePath);
        Assert.That(content, Does.Contain("@page \"/online-guide\""));
        Assert.That(content, Does.Contain("Tailscale"));
        Assert.That(content, Does.Contain("Cloudflare Tunnel").And.Contain("cloudflared"));
        Assert.That(content, Does.Contain("Public IP / VPS").And.Contain("IP Công khai / VPS"));
        Assert.That(content, Does.Contain("11080").And.Contain("44405").And.Contain("55901"));
        Assert.That(content, Does.Contain("X-Forwarded-Proto").And.Contain("300s").And.Contain("Port conflict"));
        Assert.That(content, Does.Contain("<InfoTip"));
        Assert.That(Regex.IsMatch(content, @"github\.com|githubusercontent\.com", RegexOptions.IgnoreCase), Is.False);

        // Registered in AdminNavCatalog and linked from HostFaqCatalog
        Assert.That(AdminNavCatalog.FindByRoute("online-guide"), Is.Not.Null);
        var faq = HostFaqCatalog.All.Single(e => e.Id == "online-3way-guide");
        Assert.That(faq.TargetRoute, Is.EqualTo("online-guide"));
    }
}
