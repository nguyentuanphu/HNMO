// <copyright file="UxGuide04Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.RegularExpressions;

/// <summary>Verifies UX-GUIDE-04 InfoTip + impact badge wiring on the remaining 5 top AdminPanel pages.</summary>
[TestFixture]
public sealed class UxGuide04Tests
{
    private static readonly string[] TargetPages =
    {
        "VaultChaosRewards.razor",
        "CashShopCatalog.razor",
        "AccountSafety.razor",
        "AntiCheat.razor",
        "DbLogRetention.razor",
    };

    /// <summary>Verifies InfoTip component and all 5 target pages have EN/VI parity, impact badges, and 0 GitHub links.</summary>
    [Test]
    public void InfoTipAndImpactBadgesAreWiredOntoRemainingFivePages()
    {
        var webRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel"));
        var infoTipPath = Path.Combine(webRoot, "Components", "Shared", "InfoTip.razor");
        Assert.That(File.Exists(infoTipPath), Is.True);

        var infoTipContent = File.ReadAllText(infoTipPath);
        Assert.That(infoTipContent, Does.Contain("Applies immediately").And.Contain("Áp dụng ngay"));
        Assert.That(infoTipContent, Does.Contain("Requires restart").And.Contain("Cần khởi động lại"));

        foreach (var page in TargetPages)
        {
            var content = File.ReadAllText(Path.Combine(webRoot, "Pages", page));
            Assert.That(content, Does.Contain("<InfoTip"), $"Expected <InfoTip> on {page}");
            Assert.That(content, Does.Contain("WhatItChangesEn="), $"Expected WhatItChangesEn on {page}");
            Assert.That(content, Does.Contain("WhatItChangesVi="), $"Expected WhatItChangesVi on {page}");
            Assert.That(content, Does.Contain("ImpactEn="), $"Expected ImpactEn on {page}");
            Assert.That(content, Does.Contain("ImpactVi="), $"Expected ImpactVi on {page}");
            Assert.That(content, Does.Contain("RequiresRestart="), $"Expected RequiresRestart on {page}");
            Assert.That(Regex.IsMatch(content, @"github\.com|githubusercontent\.com", RegexOptions.IgnoreCase), Is.False, $"Unexpected GitHub link on {page}");
        }
    }
}
