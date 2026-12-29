// <copyright file="UxGuide25SeasonMatrixTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using HNMO.Web.AdminPanel.Components.Dashboard;
using NUnit.Framework;

/// <summary>
/// Verifies UX-GUIDE-25 season comparison matrix EN/VI parity across Classic 0.97d, S6.3, S9, and Arena, plus hygiene.
/// </summary>
[TestFixture]
public class UxGuide25SeasonMatrixTests
{
    [Test]
    public void SeasonMatrixRows_CoverAllCategoriesAndRealms_WithBilingualParity()
    {
        var rows = SeasonFeatureMatrixCard.Rows;
        Assert.That(rows, Has.Count.EqualTo(6));

        foreach (var row in rows)
        {
            Assert.That(row.Id, Is.Not.Null.And.Not.Empty);
            Assert.That(row.FeatureEn, Is.Not.Null.And.Not.Empty);
            Assert.That(row.FeatureVi, Is.Not.Null.And.Not.Empty);
            Assert.That(row.ClassicEn, Is.Not.Null.And.Not.Empty);
            Assert.That(row.ClassicVi, Is.Not.Null.And.Not.Empty);
            Assert.That(row.Season6En, Is.Not.Null.And.Not.Empty);
            Assert.That(row.Season6Vi, Is.Not.Null.And.Not.Empty);
            Assert.That(row.Season9En, Is.Not.Null.And.Not.Empty);
            Assert.That(row.Season9Vi, Is.Not.Null.And.Not.Empty);
            Assert.That(row.ArenaEn, Is.Not.Null.And.Not.Empty);
            Assert.That(row.ArenaVi, Is.Not.Null.And.Not.Empty);
        }

        Assert.That(rows.Select(r => r.Id), Is.EquivalentTo(new[]
        {
            "classes",
            "wings",
            "events",
            "master-tree",
            "muun-pentagram",
            "endgame-toggles",
        }));
    }

    [Test]
    public void SeasonMatrixSource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "SeasonFeatureMatrixCard.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("season-feature-matrix-card"));
    }
}
