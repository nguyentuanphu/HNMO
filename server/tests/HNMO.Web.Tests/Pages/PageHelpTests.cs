// <copyright file="PageHelpTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Collections;
using System.Globalization;
using Bunit;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Localized disclosure behavior and resource coverage for every scoped admin-page explanation.</summary>
[TestFixture]
[NonParallelizable]
public class PageHelpTests
{
    /// <summary>Gets every page explanation in both supported interface languages.</summary>
    public static IEnumerable<TestCaseData> HelpCases => HelpKeys.SelectMany(key => new[] { "en", "vi" }
        .Select(language => new TestCaseData(key, language).SetName($"PageHelp_{key}_{language}")));

    private static IEnumerable<string> HelpKeys => Resources.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo("en"), true, true)!
        .Cast<DictionaryEntry>().Select(entry => (string)entry.Key).Where(key => key.StartsWith("PageHelpText", StringComparison.Ordinal));

    /// <summary>
    /// Every scoped page's explanation is one collapsible section (i051): closed by default, the label and the first
    /// sentence visible, the whole text inside; no "?" button.
    /// </summary>
    /// <param name="key">The resource key for this page.</param>
    /// <param name="language">The interface language.</param>
    [TestCaseSource(nameof(HelpCases))]
    public void EveryExplanationIsOneClosedSection(string key, string language)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            using var context = new BunitContext();
            var text = Resources.ResourceManager.GetString(key, CultureInfo.CurrentUICulture)!;
            var cut = context.Render<PageHelp>(parameters => parameters.Add(component => component.Text, text));
            var details = cut.Find("details.page-help");
            var summary = details.QuerySelector("summary")!;
            Assert.That(details.HasAttribute("open"), Is.False);
            Assert.That(summary.GetAttribute("title"), Is.EqualTo(Resources.PageHelpToggleHint));
            Assert.That(summary.QuerySelector(".page-help__label")!.TextContent, Is.EqualTo(language == "vi" ? "Trợ giúp" : "Help"));
            Assert.That(summary.QuerySelector(".page-help__line")!.TextContent, Is.EqualTo(PageHelp.FirstSentence(text)));
            Assert.That(text, Does.StartWith(PageHelp.FirstSentence(text)!));
            Assert.That(cut.Find(".page-help__text").TextContent, Is.EqualTo(text));
            Assert.That(cut.FindAll("button"), Is.Empty);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>The summary line is the first sentence, or the given summary; further help goes below the text.</summary>
    [Test]
    public void SummaryAndFurtherHelp()
    {
        Assert.That(PageHelp.FirstSentence("Find accounts. Then edit them."), Is.EqualTo("Find accounts."));
        Assert.That(PageHelp.FirstSentence("Only one sentence"), Is.EqualTo("Only one sentence"));
        Assert.That(PageHelp.FirstSentence("  "), Is.Null);

        using var context = new BunitContext();
        var cut = context.Render<PageHelp>(parameters => parameters
            .Add(component => component.Summary, "Short line")
            .AddChildContent("<ul><li>More</li></ul>"));
        Assert.That(cut.Find(".page-help__line").TextContent, Is.EqualTo("Short line"));
        Assert.That(cut.Find(".page-help__more li").TextContent, Is.EqualTo("More"));
        Assert.That(cut.FindAll(".page-help__text"), Is.Empty);
    }

    /// <summary>The help of a page in the menu ends with the intro of its menu group, in both languages.</summary>
    /// <param name="language">The interface language.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void HelpEndsWithTheIntroOfTheMenuGroup(string language)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            using var context = new BunitContext();
            context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("logged-in");
            var cut = context.Render<PageHelp>(parameters => parameters.Add(component => component.Text, "Text."));
            Assert.That(cut.Find(".page-help__intro").TextContent, Is.EqualTo(AdminNavGroupIntros.For("start-here")));
            Assert.That(cut.Find(".page-help__intro").TextContent, Does.StartWith(language == "vi" ? "Bắt đầu:" : "Start here:"));

            context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("server-control");
            cut = context.Render<PageHelp>(parameters => parameters.Add(component => component.Text, "Text."));
            Assert.That(cut.Find(".page-help__intro").TextContent, Is.EqualTo(AdminNavGroupIntros.For("connection-server")));
            Assert.That(cut.Find(".page-help__intro").TextContent, Does.StartWith(language == "vi" ? "Kết nối & Server:" : "Connection & Server:"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Every menu group has an intro in English and Vietnamese.</summary>
    [Test]
    public void EveryMenuGroupHasAnIntro()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var group in AdminNavCatalog.Groups)
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
                var en = AdminNavGroupIntros.For(group.Id);
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
                var vi = AdminNavGroupIntros.For(group.Id);
                Assert.That(en, Is.Not.Null.And.Not.Empty, group.Id);
                Assert.That(vi, Is.Not.Null.And.Not.Empty.And.Not.EqualTo(en), group.Id);
            }

            Assert.That(AdminNavGroupIntros.GroupIds, Is.EquivalentTo(AdminNavCatalog.Groups.Select(g => g.Id)));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Help and hover hints have explicit English and Vietnamese entries rather than silent fallback.</summary>
    [Test]
    public void EveryHelpAndHintHasBothLanguages()
    {
        foreach (var manager in new[] { Resources.ResourceManager, HNMO.Web.Shared.Properties.Resources.ResourceManager })
        {
            var english = manager.GetResourceSet(CultureInfo.GetCultureInfo("en"), true, true)!;
            var vietnamese = manager.GetResourceSet(CultureInfo.GetCultureInfo("vi"), true, false)!;
            var enHelpKeys = english.Cast<DictionaryEntry>().Select(entry => (string)entry.Key).Where(key => key.StartsWith("PageHelp", StringComparison.Ordinal)).ToList();
            var viHelpKeys = vietnamese.Cast<DictionaryEntry>().Select(entry => (string)entry.Key).Where(key => key.StartsWith("PageHelp", StringComparison.Ordinal)).ToList();

            foreach (var key in enHelpKeys)
            {
                Assert.That(english.GetString(key), Is.Not.Null.And.Not.Empty, $"Missing EN string for {key}");
                Assert.That(vietnamese.GetString(key), Is.Not.Null.And.Not.Empty, $"Missing VI string for {key}");
            }

            foreach (var key in viHelpKeys)
            {
                Assert.That(english.GetString(key), Is.Not.Null.And.Not.Empty, $"Orphaned VI key {key} missing EN string");
            }
        }
    }

    /// <summary>The error and access pages render the reusable help in their actual page markup.</summary>
    [Test]
    public void StatusPagesRenderHelp()
    {
        using var context = new BunitContext();
        Assert.That(context.Render<Error>().FindComponents<PageHelp>(), Has.Count.EqualTo(1));
        Assert.That(context.Render<AccessDenied>().FindComponents<PageHelp>(), Has.Count.EqualTo(1));
        Assert.That(context.Render<NotFound>().FindComponents<PageHelp>(), Has.Count.EqualTo(1));
    }
}
