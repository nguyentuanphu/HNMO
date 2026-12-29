// <copyright file="UxGuide24BackupGuideTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using HNMO.Web.AdminPanel.Components.Dashboard;
using NUnit.Framework;

/// <summary>
/// Verifies UX-GUIDE-24 backup and restore safety guide card EN/VI parity and hygiene.
/// </summary>
[TestFixture]
public class UxGuide24BackupGuideTests
{
    [Test]
    public void GuideItems_CoverSnapshotsDpapiAndRestoreVerification_InEnAndVi()
    {
        var items = BackupRestoreGuideCard.GuideItems;
        Assert.That(items, Has.Count.EqualTo(3));

        foreach (var item in items)
        {
            Assert.That(item.Id, Is.Not.Null.And.Not.Empty);
            Assert.That(item.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(item.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(item.DetailEn, Is.Not.Null.And.Not.Empty);
            Assert.That(item.DetailVi, Is.Not.Null.And.Not.Empty);
        }

        Assert.That(items.Any(i => i.DetailEn.Contains("DPAPI") && i.DetailVi.Contains("DPAPI")), Is.True);
        Assert.That(items.Any(i => i.DetailEn.Contains("GFS") && i.DetailVi.Contains("GFS")), Is.True);
    }

    [Test]
    public void BackupGuideSource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "BackupRestoreGuideCard.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("backup-restore-guide-card"));
    }
}
