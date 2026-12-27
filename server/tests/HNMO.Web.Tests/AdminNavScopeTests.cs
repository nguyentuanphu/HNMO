// <copyright file="AdminNavScopeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Services;

/// <summary>
/// Tests for the scope badges, the season-only pages and the link check of the header search (#506 Phase 2, i043).
/// </summary>
[TestFixture]
public class AdminNavScopeTests
{
    private CultureInfo? _previousCulture;

    /// <summary>Runs every test in English unless it says otherwise.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture!;
    }

    /// <summary>The pages of the shared groups are shared, except those which save in this season's database.</summary>
    [Test]
    public void SharedGroupsAreSharedExceptPagesSavedPerSeason()
    {
        foreach (var group in AdminNavCatalog.Groups.Where(g => g.Id is "profile" or "shared" or "help"))
        {
            foreach (var entry in group.Entries.Where(e => e.Route is not ("topup-milestones" or "stripe" or "vip" or "coins-currencies" or "updates" or "db-log-retention" or "bug-reports")))
            {
                Assert.That(entry.Scope, Is.EqualTo(AdminNavScope.Shared), entry.Route);
            }
        }

        foreach (var route in new[] { "banned-words", "event-alerts", "topup-milestones", "stripe", "vip", "updates", "db-log-retention", "bug-reports", "guilds", "servers", "plugins", "setup" })
        {
            Assert.That(AdminNavCatalog.FindByRoute(route)!.Scope, Is.EqualTo(AdminNavScope.ThisSeason), route);
        }
    }

    /// <summary>
    /// The plug-in pages saved per season sit in season groups (banned words in Players, event alerts in Events &amp; rewards);
    /// top-up milestones and VIP stay in Money, Top-ups &amp; VIP of Host Profile with their "This season" badge.
    /// </summary>
    [Test]
    public void PagesSavedPerSeasonSitInTheirGroups()
    {
        Assert.That(AdminNavCatalog.FindGroupOf("banned-words")!.Id, Is.EqualTo("players"));
        Assert.That(AdminNavCatalog.FindGroupOf("event-alerts")!.Id, Is.EqualTo("events"));
        Assert.That(AdminNavCatalog.FindGroupOf("topup-milestones")!.Id, Is.EqualTo("profile"));
        Assert.That(AdminNavCatalog.FindGroupOf("vip")!.Id, Is.EqualTo("profile"));
        Assert.That(AdminNavCatalog.Groups.Single(g => g.Id == "shared").Entries.Select(e => e.Route), Does.Not.Contain("banned-words").And.Not.Contain("event-alerts"));

        var profile = AdminNavCatalog.Groups.Single(g => g.Id == "profile").Entries.ToList();
        var money = profile.FindIndex(e => e.SectionEn == "Money, Top-ups & VIP");
        var milestones = profile.FindIndex(e => e.Route == "topup-milestones");
        var vip = profile.FindIndex(e => e.Route == "vip");
        var nextSection = profile.FindIndex(money + 1, e => e.SectionEn is not null);
        Assert.That(milestones, Is.GreaterThan(money).And.LessThan(nextSection), "in the Money, Top-ups & VIP section");
        Assert.That(vip, Is.GreaterThan(money).And.LessThan(nextSection), "in the Money, Top-ups & VIP section");

        foreach (var route in new[] { "banned-words", "event-alerts", "topup-milestones", "vip" })
        {
            var entry = AdminNavCatalog.FindByRoute(route)!;
            Assert.That(entry.Scope, Is.EqualTo(AdminNavScope.ThisSeason), route);
            Assert.That(AdminNavScopeBadge.For(entry).Kind, Is.EqualTo("season"), route);
        }
    }

    /// <summary>The host computer's own pages (settings file, launcher, log folder) are shared by every season.</summary>
    /// <param name="route">The page.</param>
    [TestCase("server-control")]
    [TestCase("seasons")]
    [TestCase("host-settings")]
    [TestCase("domain-https")]
    [TestCase("crash-watch")]
    [TestCase("logging-configuration")]
    public void HostPagesAreShared(string route)
    {
        Assert.That(AdminNavCatalog.FindByRoute(route)!.Scope, Is.EqualTo(AdminNavScope.Shared));
    }

    /// <summary>The season-only pages and where the menu shows them.</summary>
    [Test]
    public void SeasonOnlyPagesFollowTheGameCode()
    {
        var arena = AdminNavCatalog.FindByRoute("arena")!;
        Assert.That(arena.IsShownIn(HnmoSeasonInstance.Arena), Is.True);
        Assert.That(arena.IsShownIn(HnmoSeasonInstance.SeasonSix), Is.False);
        Assert.That(arena.IsShownIn(HnmoSeasonInstance.SeasonNine), Is.False);
        Assert.That(AdminNavScopeBadge.For(arena).Kind, Is.EqualTo("arena"));

        var systems = AdminNavCatalog.FindByRoute("s9-systems")!;
        Assert.That(systems.IsShownIn(HnmoSeasonInstance.SeasonNine), Is.True);
        Assert.That(systems.IsShownIn(HnmoSeasonInstance.SeasonSix), Is.False);
        Assert.That(AdminNavScopeBadge.For(systems).Kind, Is.EqualTo("s9"));

        var mounts = AdminNavCatalog.FindByRoute("mounts")!;
        Assert.That(mounts.IsShownIn(HnmoSeasonInstance.Arena), Is.False);
        Assert.That(mounts.IsShownIn(HnmoSeasonInstance.Classic), Is.False);
        Assert.That(mounts.IsShownIn(HnmoSeasonInstance.SeasonSix), Is.True);
        Assert.That(AdminNavScopeBadge.For(mounts).Kind, Is.EqualTo("season"), "two seasons: 'this season only'");

        foreach (var route in new[] { "gremory-case", "season-plan", "leftovers", "talismans" })
        {
            var hiddenOnClassic = AdminNavCatalog.FindByRoute(route)!;
            Assert.That(hiddenOnClassic.IsShownIn(HnmoSeasonInstance.Classic), Is.False, route);
            Assert.That(hiddenOnClassic.IsShownIn(HnmoSeasonInstance.SeasonSix), Is.True, route);
            Assert.That(hiddenOnClassic.IsShownIn(HnmoSeasonInstance.SeasonNine), Is.True, route);
        }

        foreach (var route in new[] { "cash-shop-catalog", "castle-siege" })
        {
            var shownOnClassic = AdminNavCatalog.FindByRoute(route)!;
            Assert.That(shownOnClassic.IsShownIn(HnmoSeasonInstance.Classic), Is.True, route);
            Assert.That(shownOnClassic.IsShownIn(HnmoSeasonInstance.SeasonSix), Is.True, route);
            Assert.That(shownOnClassic.IsShownIn(HnmoSeasonInstance.SeasonNine), Is.True, route);
            Assert.That(shownOnClassic.IsShownIn(HnmoSeasonInstance.Arena), Is.False, route);
        }

        Assert.That(AdminNavCatalog.FindByRoute("content-activation")!.IsShownIn(HnmoSeasonInstance.Arena), Is.True, "skills and quests are switched there");

        var events = AdminNavCatalog.FindByRoute("s9-events")!;
        Assert.That(events.IsShownIn(HnmoSeasonInstance.SeasonSix), Is.True, "a switch can let it run elsewhere: marked, not hidden");
        Assert.That(AdminNavScopeBadge.For(events).Kind, Is.EqualTo("s9"));

        Assert.That(
            AdminNavCatalog.Entries.Where(e => e.OnlySeasons is not null).Select(e => e.Route),
            Is.EquivalentTo(new[]
            {
                "arena",
                "s9-systems",
                "mounts",
                "cash-shop-catalog",
                "gremory-case",
                "castle-siege",
                "season-plan",
                "leftovers",
                "talismans",
                "jewel-bank",
                "market",
                "escrow-contracts",
                "s9-events",
            }));
    }

    /// <summary>The badges in both languages.</summary>
    [Test]
    public void BadgesHaveEnglishAndVietnameseText()
    {
        Assert.That(AdminNavScopeBadge.Shared.LocalizedText, Is.EqualTo("Shared · all seasons"));
        Assert.That(AdminNavScopeBadge.ThisSeason.LocalizedText, Is.EqualTo("This season only"));
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        Assert.That(AdminNavScopeBadge.Shared.LocalizedText, Is.EqualTo("Dùng chung · mọi season"));
        Assert.That(AdminNavScopeBadge.ThisSeason.LocalizedText, Is.EqualTo("Chỉ season đang chọn"));
        Assert.That(AdminNavScopeBadge.ForSeason(HnmoSeasonInstance.SeasonNine).LocalizedText, Is.EqualTo("Chỉ Season 9"));
        Assert.That(AdminNavScopeBadge.ForSeason(HnmoSeasonInstance.Arena).LocalizedText, Is.EqualTo("Chỉ Đấu trường"));
    }

    /// <summary>The page badge renders its kind and text.</summary>
    [Test]
    public void ScopeBadgeRenders()
    {
        using var context = new BunitContext();
        var badge = context.Render<ScopeBadge>(p => p
            .Add(b => b.Badge, AdminNavScopeBadge.For(AdminNavCatalog.FindByRoute("accounts")!))
            .Add(b => b.Id, "page-scope-badge"));
        var span = badge.Find("#page-scope-badge");
        Assert.That(span.ClassList, Does.Contain("hn-scope-badge--shared"));
        Assert.That(span.TextContent, Is.EqualTo("Shared · all seasons"));
        Assert.That(span.GetAttribute("title"), Does.Contain("every season"));
    }

    /// <summary>Every menu icon exists in the bundled Open Iconic font (Logging Levels had none: oi-sliders).</summary>
    [Test]
    public void EveryMenuIconExistsInTheIconFont()
    {
        var css = File.ReadAllText(FindRepositoryFile("server/src/Web/Shared/wwwroot/css/open-iconic/font/css/open-iconic-bootstrap.min.css"));
        var known = Regex.Matches(css, @"\.(oi-[a-z0-9-]+):before").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var icons = AdminNavCatalog.Groups.Select(g => g.Icon)
            .Concat(AdminNavCatalog.Entries.Select(e => e.Icon))
            .Concat(ConfigNavMenu.SkillAndClassEntries.Select(e => e.Icon))
            .Distinct();
        foreach (var icon in icons)
        {
            Assert.That(known, Does.Contain(icon), icon);
        }

        Assert.That(AdminNavCatalog.FindByRoute("logging-configuration")!.Icon, Is.EqualTo("oi-signal"));
    }

    /// <summary>The header search's link check follows the pages' policies, also for links with parameters.</summary>
    [Test]
    public void LinksAreCheckedAgainstThePagePolicies()
    {
        var viewer = new HashSet<string> { AdminPolicies.Viewer };
        var admin = new HashSet<string> { AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.Viewer };
        var editConfig = $"/edit-config/HNMO.DataModel.Configuration.GameConfiguration/{Guid.NewGuid()}?search=Experience";

        Assert.That(AdminNavAccess.CanOpenUrl(editConfig, viewer), Is.False);
        Assert.That(AdminNavAccess.CanOpenUrl(editConfig, admin), Is.True);
        Assert.That(AdminNavAccess.CanOpenUrl($"/plugins?id={Guid.NewGuid()}", viewer), Is.False);
        Assert.That(AdminNavAccess.CanOpenUrl("admin-guide?q=reset", viewer), Is.False);
        Assert.That(AdminNavAccess.CanOpenUrl("item-definitions", admin), Is.True);
        Assert.That(AdminNavAccess.CanOpenUrl("chat-log", viewer), Is.True, "a page without a policy");
        Assert.That(AdminNavAccess.CanOpenUrl("/", viewer), Is.True, "the dashboard");
        Assert.That(AdminNavAccess.CanOpenUrl("no-such-page", admin), Is.False, "no page answers it");
    }

    private static string FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relativePath);
    }

    /// <summary>Classic 0.97d hides post-0.97d pages (gremory case, jewel bank, market, escrow contracts) while keeping consolidated Autoplay (MU Helper).</summary>
    [Test]
    public void AdminNavCatalog_HidesPost097dPagesOnClassic()
    {
        foreach (var route in new[] { "gremory-case", "jewel-bank", "market", "escrow-contracts" })
        {
            var entry = AdminNavCatalog.FindByRoute(route)!;
            Assert.That(entry.IsShownIn(HnmoSeasonInstance.Classic), Is.False, $"{route} should be hidden on Classic 0.97d");
            Assert.That(entry.IsShownIn(HnmoSeasonInstance.SeasonSix), Is.True, route);
            Assert.That(entry.IsShownIn(HnmoSeasonInstance.SeasonNine), Is.True, route);
        }

        Assert.That(AdminNavCatalog.FindByRoute("autoplay")!.IsShownIn(HnmoSeasonInstance.Classic), Is.True);
    }
}
