// <copyright file="UxGuide20CommandPaletteTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HNMO.Web.AdminPanel.Components.Layout;

/// <summary>Verifies UX-GUIDE-20 Ctrl+K Quick-Command &amp; FAQ Palette component and search behavior.</summary>
[TestFixture]
public sealed class UxGuide20CommandPaletteTests
{
    /// <summary>Verifies Ctrl+K palette searches both HostFaqCatalog symptoms and AdminNavCatalog pages in EN and VI.</summary>
    [Test]
    public void CommandPaletteSearchesSymptomsAndPagesInEnAndVi()
    {
        var defaults = CommandPalette.Search(null);
        Assert.That(defaults.Count, Is.GreaterThanOrEqualTo(4));

        var faqVi = CommandPalette.Search("đồ nguyên bản +0");
        Assert.That(faqVi.Any(h => h.IsFaq && h.Route == "merchants"), Is.True);

        var faqOnline = CommandPalette.Search("cloudflare tunnel");
        Assert.That(faqOnline.Any(h => h.IsFaq && h.Route == "online-guide"), Is.True);

        var faqStripe = CommandPalette.Search("stripe toggle");
        Assert.That(faqStripe.Any(h => h.IsFaq && h.Route == "stripe"), Is.True);

        var pageHit = CommandPalette.Search("castle siege");
        Assert.That(pageHit.Any(h => !h.IsFaq && h.Route == "castle-siege"), Is.True);
    }

    /// <summary>Verifies CommandPalette.razor keyboard shortcuts, MainLayout wiring, and 0 GitHub links.</summary>
    [Test]
    public void CommandPaletteComponentIsWiredIntoMainLayoutWithZeroHygieneHits()
    {
        var layoutRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel", "Components", "Layout"));
        var paletteRazor = File.ReadAllText(Path.Combine(layoutRoot, "CommandPalette.razor"));
        var mainLayoutRazor = File.ReadAllText(Path.Combine(layoutRoot, "MainLayout.razor"));

        Assert.That(mainLayoutRazor, Does.Contain("<CommandPalette"));
        Assert.That(paletteRazor, Does.Contain("ToggleFromShortcut"));
        Assert.That(paletteRazor, Does.Contain("Escape").And.Contain("ArrowDown").And.Contain("ArrowUp").And.Contain("Enter"));
        Assert.That(Regex.IsMatch(paletteRazor, @"github\.com|githubusercontent\.com", RegexOptions.IgnoreCase), Is.False);
    }
}
