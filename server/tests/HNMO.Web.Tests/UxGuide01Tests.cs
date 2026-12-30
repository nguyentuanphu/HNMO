// <copyright file="UxGuide01Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using HNMO.Web.AdminPanel.Services;

/// <summary>Verifies UX-GUIDE-01 HostFaqCatalog, Vietnamese diacritic-insensitive search, 3-way online guide, and InfoTip wiring.</summary>
[TestFixture]
public sealed class UxGuide01Tests
{
    /// <summary>Contains at least 25 EN/VI FAQ entries with 0 GitHub links and covers the 3-way online guide.</summary>
    [Test]
    public void HostFaqCatalogHasAtLeast25EntriesAndCovers3WayOnlineGuide()
    {
        Assert.That(HostFaqCatalog.All.Count, Is.GreaterThanOrEqualTo(25));

        foreach (var entry in HostFaqCatalog.All)
        {
            Assert.That(entry.QuestionEn, Is.Not.Empty);
            Assert.That(entry.QuestionVi, Is.Not.Empty);
            Assert.That(entry.AnswerEn, Is.Not.Empty);
            Assert.That(entry.AnswerVi, Is.Not.Empty);
            Assert.That(Regex.IsMatch($"{entry.QuestionEn} {entry.QuestionVi} {entry.AnswerEn} {entry.AnswerVi}", @"github\.com|githubusercontent\.com", RegexOptions.IgnoreCase), Is.False);
        }

        var online = HostFaqCatalog.All.Single(e => e.Id == "online-3way-guide");
        Assert.That(online.AnswerEn, Does.Contain("Cloudflare Tunnel").And.Contain("8080").And.Contain("Tailscale").And.Contain("44406"));
        Assert.That(online.AnswerVi, Does.Contain("Cloudflare Tunnel").And.Contain("8080").And.Contain("Tailscale").And.Contain("44406"));
    }

    /// <summary>Supports Vietnamese diacritic-insensitive queries and EN/VI synonyms.</summary>
    [Test]
    public void SearchSupportsDiacriticInsensitiveAndSynonymQueries()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            Assert.That(HostFaqCatalog.NormalizeText("Cửa hàng đồng hồ Đổi tên"), Is.EqualTo("cua hang dong ho doi ten"));

            Assert.That(HostFaqCatalog.Search("mo cong").Select(e => e.Id), Does.Contain("online-3way-guide"));
            Assert.That(HostFaqCatalog.Search("cua hang").Select(e => e.Id), Does.Contain("npc-shop-plus0"));
            Assert.That(HostFaqCatalog.Search("dong ho").Select(e => e.Id), Does.Contain("google-clock-skew"));
            Assert.That(HostFaqCatalog.Search("doi ten server").Select(e => e.Id), Does.Contain("brand-rename"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Verifies InfoTip component is wired onto all 5 target AdminPanel pages.</summary>
    [Test]
    public void InfoTipIsWiredOntoAllFiveTargetPages()
    {
        var webRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel"));
        Assert.That(File.Exists(Path.Combine(webRoot, "Components", "Shared", "InfoTip.razor")), Is.True);

        foreach (var page in new[] { "MerchantShops.razor", "Servers.razor", "RateTuning.razor", "HostSettingsPage.razor", "Brand.razor" })
        {
            var content = File.ReadAllText(Path.Combine(webRoot, "Pages", page));
            Assert.That(content, Does.Contain("InfoTip"), $"Expected InfoTip on {page}");
        }
    }
}
