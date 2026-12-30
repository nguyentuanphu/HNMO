// <copyright file="UxGuide13Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.RegularExpressions;

/// <summary>Verifies UX-GUIDE-13 Wave 6 InfoTip + EN/VI impact notes across 12 distinct AdminPanel pages.</summary>
[TestFixture]
public sealed class UxGuide13Tests
{
    private static readonly string[] TargetPages =
    {
        "Community.razor",
        "EmailSettings.razor",
        "NewsManager.razor",
        "ServerAnnouncements.razor",
        "ServerControl.razor",
        "MaintenanceTools.razor",
        "WebsiteAppearance.razor",
        "TopRaces.razor",
        "PaymentsOverview.razor",
        "ItemTrace.razor",
        "DuplicateItems.razor",
        "GremoryCase.razor",
    };

    /// <summary>Verifies InfoTip EN/VI parity, non-empty attributes, restart badges, and 0 GitHub links across all 12 Wave 6 pages.</summary>
    [Test]
    public void Wave6InfoTipAndImpactNotesResolveInEnAndViWithZeroHygieneHits()
    {
        var webRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel"));
        var infoTipPath = Path.Combine(webRoot, "Components", "Shared", "InfoTip.razor");
        Assert.That(File.Exists(infoTipPath), Is.True);

        foreach (var page in TargetPages)
        {
            var content = File.ReadAllText(Path.Combine(webRoot, "Pages", page));
            Assert.That(content, Does.Contain("<InfoTip"), $"Expected <InfoTip> on {page}");

            var enChanges = Regex.Match(content, @"WhatItChangesEn=""([^""]+)""");
            var viChanges = Regex.Match(content, @"WhatItChangesVi=""([^""]+)""");
            var enImpact = Regex.Match(content, @"ImpactEn=""([^""]+)""");
            var viImpact = Regex.Match(content, @"ImpactVi=""([^""]+)""");
            var restart = Regex.Match(content, @"RequiresRestart=""(true|false)""");

            Assert.That(enChanges.Success && !string.IsNullOrWhiteSpace(enChanges.Groups[1].Value), Is.True, $"Missing WhatItChangesEn on {page}");
            Assert.That(viChanges.Success && !string.IsNullOrWhiteSpace(viChanges.Groups[1].Value), Is.True, $"Missing WhatItChangesVi on {page}");
            Assert.That(enImpact.Success && !string.IsNullOrWhiteSpace(enImpact.Groups[1].Value), Is.True, $"Missing ImpactEn on {page}");
            Assert.That(viImpact.Success && !string.IsNullOrWhiteSpace(viImpact.Groups[1].Value), Is.True, $"Missing ImpactVi on {page}");
            Assert.That(restart.Success, Is.True, $"Missing RequiresRestart on {page}");

            Assert.That(Regex.IsMatch(content, @"github\.com|githubusercontent\.com", RegexOptions.IgnoreCase), Is.False, $"Unexpected GitHub link on {page}");
        }
    }
}
