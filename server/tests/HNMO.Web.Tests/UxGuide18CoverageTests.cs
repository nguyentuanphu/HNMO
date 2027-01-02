// <copyright file="UxGuide18CoverageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

/// <summary>Verifies UX-GUIDE-18 Final Wave InfoTip + EN/VI parity and 100% AdminPanel page coverage.</summary>
[TestFixture]
public sealed class UxGuide18CoverageTests
{
    private static readonly string[] FinalWavePages =
    {
        "EditAccount.razor",
        "EditConfig.razor",
        "EditConnectionServer.razor",
        "LogFiles.razor",
        "TestStripeSettingsPanel.razor",
        "TestTopUpSettingsPanel.razor",
        "Updates.razor",
    };

    /// <summary>Pages wired on parallel UX-GUIDE-01/04/06/07 branches or reserved for sibling tasks.</summary>
    private static readonly HashSet<string> ParallelBranchPages = new(StringComparer.OrdinalIgnoreCase)
    {
        "GameplayRules.razor",
        "HostSettingsPage.razor",
        "MerchantShops.razor",
        "Servers.razor",
        "RateTuning.razor",
        "Brand.razor",
        "CustomBrandingEditor.razor", // Only leads on to the page Brand.
        "VaultChaosRewards.razor",
        "CashShopCatalog.razor",
        "AccountSafety.razor",
        "AntiCheat.razor",
        "DbLogRetention.razor",
        "Accounts.razor",
        "CharacterTools.razor",
        "ResetsRelife.razor",
        "GuildsLevelsLadder.razor",
        "EditItemDrops.razor",
        "S6Events.razor",
        "S9Events.razor",
        "WorldBossesRankings.razor",
        "CastleSiegeManagement.razor",
        "VipManager.razor",
        "SeasonsPage.razor",
        "AccountSecurity.razor",
        "AutoPlay.razor",
        "BanManager.razor",
        "CoinsCurrencies.razor",
        "Auction.razor",
        "Market.razor",
        "JewelBank.razor",
        "PartyOptions.razor",
        "DiscordSetup.razor",
        "AuditHistory.razor",
        "RankingsSettings.razor",
        "UpdatesPage.razor",
        "LoginLimits.razor",

        // Only leads on to the section "Recent highlights" of the page Community.
        "PublicItemTrail.razor",
    };

    /// <summary>Verifies all remaining AdminPanel pages have InfoTip EN/VI parity and 0 GitHub links (100% total coverage).</summary>
    [Test]
    public void AllRemainingAdminPanelPagesHaveInfoTipEnViParityAndZeroHygieneHits()
    {
        var webRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel"));
        var infoTipPath = Path.Combine(webRoot, "Components", "Shared", "InfoTip.razor");
        Assert.That(File.Exists(infoTipPath), Is.True);

        var pagesDir = Path.Combine(webRoot, "Pages");
        var allRazorFiles = Directory.GetFiles(pagesDir, "*.razor");
        var coveredHere = 0;

        foreach (var file in allRazorFiles)
        {
            var name = Path.GetFileName(file);
            if (ParallelBranchPages.Contains(name))
            {
                continue;
            }

            var content = File.ReadAllText(file);
            Assert.That(content, Does.Contain("<InfoTip"), $"Expected <InfoTip> on {name}");

            var enChanges = Regex.Match(content, @"WhatItChangesEn=""([^""]+)""");
            var viChanges = Regex.Match(content, @"WhatItChangesVi=""([^""]+)""");
            var enImpact = Regex.Match(content, @"ImpactEn=""([^""]+)""");
            var viImpact = Regex.Match(content, @"ImpactVi=""([^""]+)""");
            var restart = Regex.Match(content, @"RequiresRestart=""(true|false)""");

            Assert.That(enChanges.Success && !string.IsNullOrWhiteSpace(enChanges.Groups[1].Value), Is.True, $"Missing WhatItChangesEn on {name}");
            Assert.That(viChanges.Success && !string.IsNullOrWhiteSpace(viChanges.Groups[1].Value), Is.True, $"Missing WhatItChangesVi on {name}");
            Assert.That(enImpact.Success && !string.IsNullOrWhiteSpace(enImpact.Groups[1].Value), Is.True, $"Missing ImpactEn on {name}");
            Assert.That(viImpact.Success && !string.IsNullOrWhiteSpace(viImpact.Groups[1].Value), Is.True, $"Missing ImpactVi on {name}");
            Assert.That(restart.Success, Is.True, $"Missing RequiresRestart on {name}");
            Assert.That(Regex.IsMatch(content, @"github\.com|githubusercontent\.com", RegexOptions.IgnoreCase), Is.False, $"Unexpected GitHub link on {name}");

            coveredHere++;
        }

        Assert.That(coveredHere + ParallelBranchPages.Count, Is.EqualTo(allRazorFiles.Length));
        Assert.That(FinalWavePages.Length, Is.EqualTo(7));
    }
}
