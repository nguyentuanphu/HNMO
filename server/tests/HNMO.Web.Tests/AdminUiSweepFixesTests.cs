// <copyright file="AdminUiSweepFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using HNMO.Web.AdminPanel.Components.Layout;

/// <summary>Verifies the 5 AS (#5) AdminPanel EN/VI UI fixes on fix/109-web-ui-sweep.</summary>
[TestFixture]
public sealed class AdminUiSweepFixesTests
{
    /// <summary>ConfigNavMenu raw-data entries follow CultureInfo.CurrentUICulture without stale static caching.</summary>
    [Test]
    public void ConfigNavMenuFollowsActiveUiCultureBetweenViAndEn()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var viCaptions = ConfigNavMenu.SkillAndClassEntries.Select(e => e.Caption).ToArray();

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var enCaptions = ConfigNavMenu.SkillAndClassEntries.Select(e => e.Caption).ToArray();

            Assert.That(enCaptions, Is.Not.EqualTo(viCaptions));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Verifies HolidayGifts table width, GiftCodes header nowrap, SeasonsPage S9 deduplication, and theme.css form-select.</summary>
    [Test]
    public void RazorAndCssContainExpectedLayoutFixes()
    {
        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web"));

        var holiday = File.ReadAllText(Path.Combine(root, "AdminPanel", "Pages", "HolidayGifts.razor"));
        Assert.That(holiday, Does.Contain("id=\"holiday-gifts-table\" style=\"min-width: 860px;\""));

        var giftCodes = File.ReadAllText(Path.Combine(root, "AdminPanel", "Pages", "GiftCodes.razor"));
        Assert.That(giftCodes, Does.Contain("<thead class=\"text-nowrap\">"));

        var seasons = File.ReadAllText(Path.Combine(root, "AdminPanel", "Pages", "SeasonsPage.razor"));
        var s9HintCount = seasons.Split("@Resources.SeasonNineButtonHint").Length - 1;
        Assert.That(s9HintCount, Is.EqualTo(1));

        var theme = File.ReadAllText(Path.Combine(root, "Shared", "wwwroot", "css", "theme.css"));
        Assert.That(theme, Does.Contain("appearance: none;"));
    }
}
