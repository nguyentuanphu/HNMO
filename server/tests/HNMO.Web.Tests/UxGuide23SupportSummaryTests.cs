// <copyright file="UxGuide23SupportSummaryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.Web.AdminPanel.Components.Dashboard;
using NUnit.Framework;

/// <summary>
/// Verifies UX-GUIDE-23 read-only host support summary EN/VI parity, secret redaction, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide23SupportSummaryTests
{
    [Test]
    public void BuildPlainTextSummary_SupportsEnAndVi_AndRedactsSecretsAndEmails()
    {
        var rawSeasons = "Season 6.3, admin@example.com";
        var rawPorts = "44405; token=super_secret_token_123";
        var rawPg = "Host=localhost;Password=MyDbPass!;pwd=anotherPass;apikey=key123";
        var rawOnline = "Tunnel Bearer abcdef123456";

        var en = HostSupportSummary.BuildPlainTextSummary(false, rawSeasons, rawPorts, rawPg, rawOnline);
        var vi = HostSupportSummary.BuildPlainTextSummary(true, rawSeasons, rawPorts, rawPg, rawOnline);

        Assert.That(en, Does.Contain("Read-Only Host Support Summary"));
        Assert.That(vi, Does.Contain("Tóm tắt hỗ trợ chỉ đọc"));

        foreach (var text in new[] { en, vi })
        {
            Assert.That(text, Does.Not.Contain("admin@example.com"));
            Assert.That(text, Does.Not.Contain("super_secret_token_123"));
            Assert.That(text, Does.Not.Contain("MyDbPass!"));
            Assert.That(text, Does.Not.Contain("anotherPass"));
            Assert.That(text, Does.Not.Contain("key123"));
            Assert.That(text, Does.Not.Contain("abcdef123456"));
            Assert.That(text, Does.Contain("[redacted-email]"));
            Assert.That(text, Does.Contain("[redacted]"));
        }
    }

    [Test]
    public void SupportSummarySource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "HostSupportSummary.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("host-support-summary-text"));
        Assert.That(content, Does.Contain("d-print-block"));
    }
}
