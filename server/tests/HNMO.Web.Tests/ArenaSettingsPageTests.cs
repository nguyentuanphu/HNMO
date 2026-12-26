// <copyright file="ArenaSettingsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Tests.Pages;

/// <summary>The admin page "Arena characters &amp; battles": its route, the gear text and the checks before saving.</summary>
[TestFixture]
[NonParallelizable]
public class ArenaSettingsPageTests
{
    /// <summary>The page answers at /arena.</summary>
    [Test]
    public void RegistersRoute()
    {
        var route = typeof(ArenaSettings).GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>().FirstOrDefault();
        Assert.That(route?.Template, Is.EqualTo("/arena"));
    }

    /// <summary>The default gear goes to text and back unchanged.</summary>
    [Test]
    public void GearTextRoundTrips()
    {
        foreach (var template in ArenaConfiguration.DefaultTemplates())
        {
            var text = ArenaSettings.ItemsText(template.Items);
            Assert.That(ArenaSettings.TryParseItems(text, out var items, out var error), Is.True, error);
            Assert.That(ArenaSettings.ItemsText(items), Is.EqualTo(text), template.Name);
        }
    }

    /// <summary>Short lines take defaults; wrong lines and values out of range are refused with the line.</summary>
    [Test]
    public void GearTextIsChecked()
    {
        Assert.That(ArenaSettings.TryParseItems("0, 0, 16\n# a comment\n\n12 14 3 0 0 0 0 0 100", out var items, out _), Is.True);
        Assert.That(items, Has.Count.EqualTo(2));
        Assert.That(items[1].Durability, Is.EqualTo(100));
        Assert.That(ArenaSettings.TryParseItems("0, 0", out _, out var error), Is.False);
        Assert.That(error, Does.Contain("line 1"));
        Assert.That(ArenaSettings.TryParseItems("0, 16, 1", out _, out error), Is.False, "group 16 doesn't exist");
    }

    /// <summary>Valid edits are taken over; wrong ones are refused and leave the templates as they were.</summary>
    [Test]
    public void ApplyChecksEverything()
    {
        var configuration = new ArenaConfiguration();
        var templates = ArenaConfiguration.DefaultTemplates();
        templates[1].DamagePercent = 90;
        var rows = templates.Select(t => (t, ArenaSettings.ItemsText(t.Items))).ToList();
        Assert.That(ArenaSettings.Apply(configuration, rows), Is.Empty);
        Assert.That(configuration.Templates[1].DamagePercent, Is.EqualTo(90));

        var bad = new ArenaConfiguration { RoyaleTimes = "25:99" };
        var wrong = ArenaConfiguration.DefaultTemplates();
        wrong[0].DefensePercent = 5;
        var errors = ArenaSettings.Apply(bad, wrong.Select(t => (t, "0, 0")).ToList());
        Assert.That(errors, Has.Count.GreaterThanOrEqualTo(3));
        Assert.That(bad.Templates[0].DefensePercent, Is.EqualTo(100), "nothing taken over");
    }

    /// <summary>A host without the community pages reads that the website doesn't show the ladders; the settings stay open.</summary>
    [Test]
    public void SaysWhenTheWebsiteDoesNotShowTheLadders()
    {
        HostFeatureSource.Use(now => new HNMO.Integrity.HostFeatureRules(false, null, now));
        try
        {
            using var page = CreatePage();
            var cut = page.Render<ArenaSettings>(".arena-class");
            Assert.That(cut.Find("#host-function-community-pages a").GetAttribute("href"), Is.EqualTo("host-profile"));
            Assert.That(cut.FindAll("#arena-save"), Is.Not.Empty);
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
    }

    /// <summary>The page of the Arena says why there is no Lord's Mix, because the castle siege page isn't in its menu.</summary>
    [Test]
    public void SaysWhyThereIsNoLordsMix()
    {
        using var page = CreatePage();
        var cut = page.Render<ArenaSettings>(".arena-class");

        Assert.That(cut.Find("#castle-siege-lords-mix-arena p").TextContent, Is.EqualTo(Resources.CastleSiegeLordsMixNotInArena));
    }

    /// <summary>What this season doesn't have stays as it is when another value is changed.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        using var page = CreatePage();
        var cut = page.Render<ArenaSettings>(".arena-class");
        cut.Find("#arena-team-kills").Change("44");
        page.SaveAndCompare(cut, "#arena-save", c => c.TeamKillsToWin = 44);
    }

    /// <summary>Gear is chosen by name and its options are named; everything goes into the settings.</summary>
    [Test]
    public void GearIsChosenByName()
    {
        using var page = CreatePage();
        var cut = page.Render<ArenaSettings>(".arena-class");
        page.Choose(cut, "arena-0-0-item", "Kris");
        cut.Find("#arena-0-0-level").Change("13");
        cut.Find("#arena-0-0-luck").Change(true);
        Assert.That(cut.Find(".arena-gear").TextContent, Does.Contain("Left hand: Kris +13").And.Contain("luck"));
        page.SaveAndCompare(cut, "#arena-save", c =>
        {
            var item = c.Templates[0].Items[0];
            (item.Group, item.Number, item.Level, item.Luck) = (0, 0, 13, true);
        });
    }

    /// <summary>The times and days are written in the form which the game reads.</summary>
    [Test]
    public void TimesAndDaysKeepTheirForm()
    {
        using var page = CreatePage();
        var cut = page.Render<ArenaSettings>(".arena-class");
        cut.Find("#arena-royale input[type=time]").Change("13:30");
        cut.FindAll("#arena-war .days-field__day")[0].Click();
        page.SaveAndCompare(cut, "#arena-save", c =>
        {
            c.RoyaleTimes = "13:30, 21:15";
            c.GuildWarDays = "Mon,Wed";
        });
    }

    private static EasyPageHarness<IFeaturePlugIn, ArenaPlugIn, ArenaConfiguration> CreatePage() => new(
        file => new ArenaConfiguration
        {
            FileName = file,
            MapNumber = 999,
            HealingPotions = 7,
            RoyaleTimes = "09:15;21:15",
            RoyaleShrinkMinutes = 9,
            GuildWarDays = "Wed",
            Templates =
            [
                new()
                {
                    ClassFamily = 0, Name = "Mine", Level = 321, Strength = 1, Agility = 2, Vitality = 3, Energy = 4, Leadership = 5, DamagePercent = 90, DefensePercent = 110,
                    Items = [new() { Slot = 1, Group = 15, Number = 499, Level = 3, Skill = true, OptionLevel = 7, ExcellentOptions = 42, Durability = 9 }, new() { Slot = 40, Group = 14, Number = 498 }],
                },
                new() { ClassFamily = 99, Name = "Unknown" },
            ],
        });
}
