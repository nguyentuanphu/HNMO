// <copyright file="UxGuide29RemoteAdminCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using HNMO.Web.AdminPanel.Components.Dashboard;
using NUnit.Framework;

/// <summary>
/// Verifies UX-GUIDE-29 HVR and Hub Remote Admin (i514) security explainer card EN/VI parity and hygiene.
/// </summary>
[TestFixture]
public class UxGuide29RemoteAdminCardTests
{
    [Test]
    public void SafetyItems_CoverHvrI514StepUpTokenAndKillSwitch_InEnAndVi()
    {
        var items = RemoteAdminSafetyCard.SafetyItems;
        Assert.That(items, Has.Count.EqualTo(3));

        foreach (var item in items)
        {
            Assert.That(item.Id, Is.Not.Null.And.Not.Empty);
            Assert.That(item.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(item.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(item.DetailEn, Is.Not.Null.And.Not.Empty);
            Assert.That(item.DetailVi, Is.Not.Null.And.Not.Empty);
        }

        Assert.That(items.Any(i => i.DetailEn.Contains("HVR") && i.DetailVi.Contains("HVR")), Is.True);
        Assert.That(items.Any(i => i.DetailEn.Contains("Hub Remote Admin") && i.DetailVi.Contains("Quản trị từ xa Hub")), Is.True);
        Assert.That(items.Any(i =>
            i.TitleEn.Contains("dktx", StringComparison.OrdinalIgnoreCase)
            || i.TitleVi.Contains("dktx", StringComparison.OrdinalIgnoreCase)
            || i.DetailEn.Contains("dktx", StringComparison.OrdinalIgnoreCase)
            || i.DetailVi.Contains("dktx", StringComparison.OrdinalIgnoreCase)
            || i.TitleEn.Contains("i514", StringComparison.OrdinalIgnoreCase)
            || i.TitleVi.Contains("i514", StringComparison.OrdinalIgnoreCase)
            || i.DetailEn.Contains("i514", StringComparison.OrdinalIgnoreCase)
            || i.DetailVi.Contains("i514", StringComparison.OrdinalIgnoreCase)), Is.False);
        Assert.That(items.Any(i => i.DetailEn.Contains("stepUpToken") && i.DetailVi.Contains("stepUpToken")), Is.True);
    }

    [Test]
    public void RemoteAdminSafetySource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "RemoteAdminSafetyCard.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("remote-admin-safety-card"));
    }
}
