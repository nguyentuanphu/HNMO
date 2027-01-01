// <copyright file="SettingsToolsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using Bunit;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.Qol;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

/// <summary>"Undo the last save" and "Back to default" of the admin pages.</summary>
[TestFixture]
public sealed class SettingsToolsTests
{
    /// <summary>A save can be undone: first it is shown, then exactly the settings from before are there again.</summary>
    [Test]
    public void TheLastSaveCanBeUndone()
    {
        using var page = CreatePage();
        var before = (page.PlugIn.IsActive, page.PlugIn.CustomConfiguration);
        var cut = page.Render<QolSettings>("#qol-wait");
        Assert.That(cut.FindAll("#settings-undo"), Is.Empty, "nothing was saved yet");
        cut.Find("#qol-wait").Change("45");
        page.Save(cut, "#qol-save");
        cut.WaitForElement("#settings-undo", TimeSpan.FromSeconds(10)).Click();

        var preview = cut.WaitForElement("#settings-tools-preview", TimeSpan.FromSeconds(10)).TextContent;
        Assert.That(preview, Does.Contain("from 45 to 20"));
        Assert.That(page.Saved.MiningCooldownSeconds, Is.EqualTo(45), "looking changes nothing");

        cut.Find("#settings-tools-yes").Click();
        cut.WaitForState(() => page.PlugIn.CustomConfiguration == before.CustomConfiguration, TimeSpan.FromSeconds(10));
        Assert.That(page.PlugIn.IsActive, Is.EqualTo(before.IsActive));
        cut.WaitForState(() => cut.FindAll("#settings-undo").Count == 0, TimeSpan.FromSeconds(10));
    }

    /// <summary>Auction page renders shared undo via SaveBar and restores the previous settings.</summary>
    [Test]
    public void AuctionPageCanUndoLastSave()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, ItemAuctionPlugIn, AuctionConfiguration>(_ => new AuctionConfiguration { MaxAuctionsPerAccount = 5 });
        var before = page.PlugIn.CustomConfiguration;
        var cut = page.Render<Auction>("#auction-max");
        Assert.That(cut.FindAll("#settings-undo"), Is.Empty);
        cut.Find("#auction-max").Change("12");
        page.Save(cut, ".event-save button");
        Assert.That(page.Saved.MaxAuctionsPerAccount, Is.EqualTo(12));
        cut.WaitForElement("#settings-undo", TimeSpan.FromSeconds(10)).Click();
        cut.WaitForElement("#settings-tools-yes", TimeSpan.FromSeconds(10)).Click();
        cut.WaitForState(() => page.PlugIn.CustomConfiguration == before, TimeSpan.FromSeconds(10));
        Assert.That(page.Saved.MaxAuctionsPerAccount, Is.EqualTo(5));
    }

    /// <summary>GameplayRules page records saves via PageSave and restores the previous settings via shared SettingsTools.</summary>
    [Test]
    public void GameplayRulesPageCanUndoLastSave()
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, CombatLimitsPlugIn, CombatLimitsConfiguration>(_ => new CombatLimitsConfiguration { Enabled = true, MaxDamagePerHit = 1000 });
        var before = page.PlugIn.CustomConfiguration;
        var cut = page.Render<GameplayRules>("#gr-max-dmg");
        Assert.That(cut.FindAll("#settings-undo"), Is.Empty);
        cut.Find("#gr-max-dmg").Change("2500");
        page.Save(cut, "#gr-combat-save");
        Assert.That(page.Saved.MaxDamagePerHit, Is.EqualTo(2500));
        cut.WaitForElement("#settings-undo", TimeSpan.FromSeconds(10)).Click();
        cut.WaitForElement("#settings-tools-yes", TimeSpan.FromSeconds(10)).Click();
        cut.WaitForState(() => page.PlugIn.CustomConfiguration == before, TimeSpan.FromSeconds(10));
        Assert.That(page.Saved.MaxDamagePerHit, Is.EqualTo(1000));
    }

    /// <summary>The switch of a feature and its settings are saved in two steps and undone as one.</summary>
    [Test]
    public void TheSwitchIsUndoneToo()
    {
        using var page = CreatePage();
        page.PlugIn.IsActive = false;
        var before = page.PlugIn.CustomConfiguration;
        var cut = page.Render<QolSettings>("#qol-on");
        cut.Find("#qol-on").Change(true);
        page.Save(cut, "#qol-save");
        Assert.That(page.PlugIn.IsActive, Is.True);
        cut.WaitForElement("#settings-undo", TimeSpan.FromSeconds(10)).Click();
        cut.WaitForElement("#settings-tools-yes", TimeSpan.FromSeconds(10)).Click();
        cut.WaitForState(() => !page.PlugIn.IsActive, TimeSpan.FromSeconds(10));
        Assert.That(page.PlugIn.CustomConfiguration, Is.EqualTo(before));
    }

    /// <summary>What somebody saved afterwards isn't overwritten.</summary>
    [Test]
    public void ALaterChangeIsNotOverwritten()
    {
        using var page = CreatePage();
        var cut = page.Render<QolSettings>("#qol-wait");
        cut.Find("#qol-wait").Change("45");
        page.Save(cut, "#qol-save");
        cut.WaitForElement("#settings-undo", TimeSpan.FromSeconds(10)).Click();
        cut.WaitForElement("#settings-tools-yes", TimeSpan.FromSeconds(10));
        page.PlugIn.SetConfiguration(new QolConfiguration { MiningCooldownSeconds = 99 }, null);
        var other = page.PlugIn.CustomConfiguration;
        cut.Find("#settings-tools-yes").Click();
        Assert.That(cut.WaitForElement("#settings-tools-message", TimeSpan.FromSeconds(10)).TextContent, Does.Contain("changed after that"));
        Assert.That(page.PlugIn.CustomConfiguration, Is.EqualTo(other));
    }

    /// <summary>"No" changes nothing.</summary>
    [Test]
    public void NoChangesNothing()
    {
        using var page = CreatePage();
        var before = page.PlugIn.CustomConfiguration;
        var cut = page.Render<QolSettings>("#settings-defaults");
        cut.Find("#settings-defaults").Click();
        cut.WaitForElement("#settings-tools-no", TimeSpan.FromSeconds(10)).Click();
        Assert.That(cut.FindAll("#settings-tools-preview"), Is.Empty);
        Assert.That(page.PlugIn.CustomConfiguration, Is.EqualTo(before));
    }

    /// <summary>The settings of a new installation come back; the file with the state of the players stays, and it can be undone.</summary>
    [Test]
    public void DefaultsComeBackAndCanBeUndone()
    {
        using var page = CreatePage();
        var before = page.PlugIn.CustomConfiguration;
        var cut = page.Render<QolSettings>("#settings-defaults");
        cut.Find("#settings-defaults").Click();
        Assert.That(cut.WaitForElement("#settings-tools-preview", TimeSpan.FromSeconds(10)).TextContent, Does.Contain("from 20 to 15"));
        cut.Find("#settings-tools-yes").Click();
        cut.WaitForState(() => page.PlugIn.CustomConfiguration != before, TimeSpan.FromSeconds(10));
        Assert.That(page.Saved.MiningCooldownSeconds, Is.EqualTo(15));
        Assert.That(page.Saved.MiningRewards, Has.Count.EqualTo(6));
        Assert.That(page.Saved.FileName, Is.EqualTo(page.File));
        Assert.That(page.PlugIn.IsActive, Is.True, "the switch of the feature stays");
        Assert.That(page.History.LastOf(page.Context.Services.GetRequiredService<NavigationManager>().ToBaseRelativePath(page.Context.Services.GetRequiredService<NavigationManager>().Uri))?.Changes.Single().Before.Settings, Is.EqualTo(before));
    }

    /// <summary>Every page which offers the defaults has them, for a plug-in which belongs to the page.</summary>
    /// <param name="plugInType">The plug-in.</param>
    [TestCaseSource(nameof(PlugInsWithDefaults))]
    public void EveryPlugInHasDefaults(Type plugInType)
    {
        Assert.That(PlugInPages.For(plugInType.GUID), Is.Not.Null);
        Assert.That(PlugInDefaults.Create(plugInType, new HNMO.Persistence.BasicModel.GameConfiguration(), null, null), Is.Not.Null.And.Not.Empty);
    }

    /// <summary>The differences are said in words, in both languages; a secret is never shown.</summary>
    /// <param name="language">The language.</param>
    /// <param name="expected">The lines.</param>
    [TestCase("en", "Feature: from on to off|Api Token: changes (secret, not shown)|Count: from 1,000 to 5|Names: number of entries from 2 to 1")]
    [TestCase("vi", "Tính năng: từ bật thành tắt|Api Token: thay đổi (bí mật, không hiện)|Count: từ 1.000 thành 5|Names: số mục từ 2 thành 1")]
    public void DifferencesAreSaidInWords(string language, string expected)
    {
        var previous = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (CultureInfo.GetCultureInfo(language), CultureInfo.GetCultureInfo(language));
        try
        {
            var change = new PanelPlugInChange(
                Guid.Empty,
                new PanelPlugInState(true, """{"$id":"1","ApiToken":"first-value","Count":1000,"Names":{"$id":"2","$values":["a","b"]}}"""),
                new PanelPlugInState(false, """{"$id":"7","ApiToken":"other-value","Names":["a"]}"""));
            var lines = SettingsChangeText.Lines(typeof(Example), change);
            Assert.That(string.Join('|', lines), Is.EqualTo(expected));
            Assert.That(change.ToString(), Does.Not.Contain("first-value").And.Not.Contain("other-value"));
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = previous;
        }
    }

    /// <summary>
    /// Settings go from one season to another through the shared save folder: entries with something the other season
    /// doesn't have are left out by name, single settings keep the other season's value, and so do the file and the switch.
    /// </summary>
    [Test]
    public void SettingsAreTakenOverByAnotherSeason()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-settings-copy-{Guid.NewGuid():N}.json");
        var copies = new SettingsCopyFile(path);
        try
        {
            using (var first = CreatePage(c =>
            {
                (c.MiningCooldownSeconds, c.MiningRequiredItemGroup, c.MiningRequiredItemNumber) = (77, 13, 200);
                c.MiningAllowedMapNumbers = [0, 57, 999];
                c.MiningRewards =
                [
                    new MiningRewardEntry { Weight = 3, ItemGroup = 14, ItemNumber = 13, NameEn = "Jewel of Bless", NameVi = "Jewel of Bless" },
                    new MiningRewardEntry { Weight = 2, ItemGroup = 14, ItemNumber = 200, NameEn = "Only here", NameVi = "Only here" },
                ];
            }))
            {
                first.AddMap(0, "Lorencia");
                first.AddMap(57, "Raklion");
                using (var context = first.Persistence.CreateNewContext(first.Game))
                {
                    first.AddItem(context, 14, 200, "Season Stone");
                    first.AddItem(context, 13, 200, "Season Pick");
                }

                first.Context.Services.AddSingleton(copies);
                var before = first.PlugIn.CustomConfiguration;
                var cut = first.Render<QolSettings>("#settings-copy");
                cut.Find("#settings-copy").Click();
                cut.WaitForElement("#settings-copy-targets", TimeSpan.FromSeconds(10));
                Assert.That(first.PlugIn.CustomConfiguration, Is.EqualTo(before), "copying changes nothing here");
                Assert.That(copies.Read("other-page", "s9"), Is.Null);
                Assert.That(File.ReadAllText(path), Does.Not.Contain(Path.GetFileName(first.File)));
            }

            // As if it came from another program.
            var copy = JsonSerializer.Deserialize<SettingsCopy>(File.ReadAllText(path))!;
            copies.Write(copy with { Page = string.Empty, Season = "s9" });
            using var second = CreatePage(c => (c.MiningRequiredItemGroup, c.MiningRequiredItemNumber) = (0, 0));
            second.AddMap(0, "Lorencia");
            second.PlugIn.IsActive = false;
            second.Context.Services.AddSingleton(copies);
            var page = second.Render<QolSettings>("#settings-take");
            page.Find("#settings-take").Click();
            var missing = page.WaitForElement("#settings-missing", TimeSpan.FromSeconds(10)).TextContent;
            Assert.That(missing, Does.Contain("Raklion").And.Contain("Season Stone").And.Contain("Season Pick").And.Not.Contain("Lorencia"));
            page.Find("#settings-tools-yes").Click();
            page.WaitForState(() => second.Saved.MiningCooldownSeconds == 77, TimeSpan.FromSeconds(10));
            Assert.That(second.Saved.MiningAllowedMapNumbers, Is.EqualTo(new short[] { 0, 999 }), "what the first season didn't know either stays as it was written");
            Assert.That(second.Saved.MiningRewards.Select(r => r.ItemNumber), Is.EqualTo(new short[] { 13 }));
            Assert.That((second.Saved.MiningRequiredItemGroup, second.Saved.MiningRequiredItemNumber), Is.EqualTo((0, (short)0)));
            Assert.That(second.Saved.FileName, Is.EqualTo(second.File));
            Assert.That(second.PlugIn.IsActive, Is.False);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Copied settings are offered for an hour, on the same page of another season only.</summary>
    [Test]
    public void OldOrOwnCopiesAreNotOffered()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-settings-copy-{Guid.NewGuid():N}.json");
        try
        {
            var copies = new SettingsCopyFile(path);
            Assert.That(copies.Read("market", "s6"), Is.Null, "nothing copied");
            copies.Write(new SettingsCopy("market", "s9", DateTime.UtcNow, new Dictionary<Guid, string>(), []));
            Assert.That(copies.Read("market", "s6"), Is.Not.Null);
            Assert.That(copies.Read("market", "s9"), Is.Null);
            Assert.That(copies.Read("qol-settings", "s6"), Is.Null);
            copies.Write(new SettingsCopy("market", "s9", DateTime.UtcNow - TimeSpan.FromMinutes(61), new Dictionary<Guid, string>(), []));
            Assert.That(copies.Read("market", "s6"), Is.Null);
            File.WriteAllText(path, "{ not whole");
            Assert.That(copies.Read("market", "s6"), Is.Null);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static IEnumerable<Type> PlugInsWithDefaults() =>
        PlugInPages.All.Keys
            .Select(id => typeof(QolPlugIn).Assembly.GetTypes().FirstOrDefault(type => type.IsClass && type.GUID == id))
            .OfType<Type>()
            .Where(type => type.IsAssignableTo(typeof(ISupportDefaultCustomConfiguration)));

    private static EasyPageHarness<IPlayerStateChangedPlugIn, QolPlugIn, QolConfiguration> CreatePage(Action<QolConfiguration>? change = null) =>
        new(file =>
        {
            var settings = new QolConfiguration { FileName = file, MiningCooldownSeconds = 20, MiningRewards = [] };
            change?.Invoke(settings);
            return settings;
        });

    private sealed class Example
    {
        public string ApiToken { get; set; } = string.Empty;

        public int Count { get; set; } = 5;

        public List<string> Names { get; set; } = [];
    }
}
